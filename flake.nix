{
  description = "Easy connector to Claude Console API";

  inputs = {
    nixpkgs.url = "github:NixOS/nixpkgs/nixos-26.11";
    flake-parts.url = "github:hercules-ci/flake-parts";
    treefmt-nix = {
      url = "github:numtide/treefmt-nix";
      inputs.nixpkgs.follows = "nixpkgs";
    };
  };

  outputs =
    inputs@{
      flake-parts,
      treefmt-nix,
      ...
    }:
    flake-parts.lib.mkFlake { inherit inputs; } {
      imports = [
        treefmt-nix.flakeModule
      ];

      systems = [
        "x86_64-linux"
      ];

      perSystem =
        {
          pkgs,
          lib,
          ...
        }:
        let
          dotnet-sdk = pkgs.dotnet-sdk_10;
          dotnet-runtime = pkgs.dotnetCorePackages.runtime_10_0;

          # fsprojの`<Version>`をパッケージのバージョンとして尊重します。
          # こうすることでバージョンの管理がfsprojに一元化されます。
          version =
            let
              m = builtins.match ".*<Version>([^<]+)</Version>.*" (
                builtins.readFile ./src/ClaudeGakugeiin/ClaudeGakugeiin.fsproj
              );
            in
            if m == null then throw "ClaudeGakugeiin.fsprojに<Version>が見つかりません" else builtins.head m;

          # F#アナライザーのCLIツール。
          # nixpkgsに存在しないためNuGetから直接パッケージ化します。
          # MSBuildからの起動方法は後のfsharpAnalyzersEnvで指定します。
          #
          # 版はRenovateが追従できる`.config/dotnet-tools.json`で管理します。
          # Nixを使わない環境でも`dotnet tool restore`で同じ版を導入できます。
          # ツールのパッケージはfetch-depsの対象にならないので、
          # hashはupdate-depsがfsharp-analyzers.jsonへ書き出したものを使います。
          # 版だけが上がってhashが古いまま残った時は、
          # 分かりにくいhashの不一致ではなく評価時にここで止めます。
          fsharp-analyzers =
            let
              tool = (lib.importJSON ./.config/dotnet-tools.json).tools.fsharp-analyzers;
              cli = lib.importJSON ./fsharp-analyzers.json;
            in
            assert lib.assertMsg (cli.version == tool.version) ''
              fsharp-analyzers.jsonの版が.config/dotnet-tools.jsonの版と一致しません。
              `nix run .#update-deps`で再生成してください。
              fsharp-analyzers.json: ${cli.version}
              .config/dotnet-tools.json: ${tool.version}'';
            pkgs.buildDotnetGlobalTool {
              pname = "fsharp-analyzers";
              inherit (cli) version;
              nugetHash = cli.hash;
              inherit dotnet-sdk;
              dotnet-runtime = dotnet-sdk;
              # CLIのdllの置き場所は版やTargetFrameworkを含む深いパスになるため、
              # 評価時に組み立てられる固定のパスへディレクトリのリンクを張ります。
              postFixup = ''
                dll=$(find $out/lib -name FSharp.Analyzers.Cli.dll -print -quit)
                ln -s "$(dirname "$dll")" $out/lib/fsharp-analyzers-cli
              '';
            };

          # MSBuildのAnalyzeFSharpProjectターゲットは既定で`dotnet fsharp-analyzers`を起動しますが、
          # `.config/dotnet-tools.json`があるとdotnet CLIはローカルツールを優先して、
          # `dotnet tool restore`をしていない限りPATH上のコマンドへフォールバックせずに失敗します。
          # MSBuildは環境変数をプロパティとして読むため、
          # Nixの環境では起動するCLIをNixで用意したdllへ差し替えます。
          fsharpAnalyzersEnv = {
            FSharpAnalyzersExe = "${fsharp-analyzers}/lib/fsharp-analyzers-cli/FSharp.Analyzers.Cli.dll";
          };

          claudeGakugeiin = pkgs.buildDotnetModule {
            pname = "claude-gakugeiin";
            inherit version;
            # F#のビルドに関係しないファイルの変更で再ビルドが走らないようにソースを限定します。
            src = lib.fileset.toSource {
              root = ./.;
              fileset = lib.fileset.unions [
                ./Directory.Build.props
                ./Directory.Build.targets
                ./ClaudeGakugeiin.slnx
                ./src
                ./test
              ];
            };
            projectFile = "src/ClaudeGakugeiin/ClaudeGakugeiin.fsproj";
            testProjectFile = "test/ClaudeGakugeiin.Test/ClaudeGakugeiin.Test.fsproj";
            nugetDeps = ./deps.json;
            inherit dotnet-sdk dotnet-runtime;
            doCheck = true;
            env = fsharpAnalyzersEnv;
            # F#アナライザーによるリントもテストに続けて実行します。
            # nix-fast-buildの統合チェックにリンターを含めるためです。
            # アナライザーの違反はDirectory.Build.targetsが渡す`--treat-as-error "*"`が重大度を問わず失敗にします。
            # Configurationにはビルドと同じ構成(既定はRelease)を指定し、
            # 解析対象を実際に配布・テストされる構成へ揃えます。
            # 並列数はnixpkgsのdotnetフック群と同じくNixが割り当てたコア数へ揃えます。
            # 復元はconfigurePhaseが済ませているため、ここでは復元しません。
            postCheck = ''
              dotnet msbuild ClaudeGakugeiin.slnx /t:AnalyzeFSharpProject -warnaserror \
                -maxcpucount:"$NIX_BUILD_CORES" -p:Configuration="$dotnetBuildType"
            '';
            executables = [ "ClaudeGakugeiin" ];
            # .NETのapphostとそのラッパーはアセンブリ名で作られます。
            # アセンブリ名は.NETの規約に従ってPascalCaseに保ち、
            # コマンド名だけをUnixの慣習に合わせたkebab-caseにします。
            # dotnetFixupPhaseが作ったラッパーをfixupPhaseでリネームします。
            postFixup = ''
              mv $out/bin/ClaudeGakugeiin $out/bin/claude-gakugeiin
            '';
            meta = {
              description = "Easy connector to Claude Console API";
              homepage = "https://github.com/ncaq/claude-gakugeiin";
              license = lib.licenses.asl20;
              mainProgram = "claude-gakugeiin";
            };
          };

          # NuGet依存のロックファイルの再生成と整形を一回の実行で済ませます。
          # F#アナライザーのCLIのhashのように、
          # `.config/dotnet-tools.json`の版から決まるのにRenovateが追従しないものもここで揃えます。
          # fetch-depsはネットワークを使うためNixサンドボックス外で実行する必要があり、
          # nix runで起動するスクリプトとして提供します。
          update-deps = pkgs.writeShellApplication {
            name = "update-deps";
            runtimeInputs = with pkgs; [
              jq
              nix
            ];
            text = ''
              # flake.nixのあるディレクトリへ移動します。
              # Gitのトップレベルを使わないのは、
              # テンプレートのようにflakeがリポジトリのサブディレクトリにある場合もあるためです。
              while [ ! -f flake.nix ]; do
                if [ "$PWD" = / ]; then
                  echo 'flake.nixが見つかりません。' >&2
                  exit 1
                fi
                cd ..
              done
              # CLIツールのパッケージはfetch-depsの対象にならないため、
              # dotnet-tools.jsonの版のhashを別に取得してflake.nixが読むファイルへ書き出します。
              # fetch-depsの評価はCLIの版とhashの一致をassertで確かめるため、
              # 版だけが上がった状態から復旧できるようにfetch-depsより先に書き出します。
              # flakeは作業ツリーを読むので、後のfetch-depsは書き出したhashで評価されます。
              version=$(jq --raw-output '.tools."fsharp-analyzers".version' .config/dotnet-tools.json)
              hash=$(
                nix store prefetch-file --json --hash-type sha256 \
                  "https://www.nuget.org/api/v2/package/fsharp-analyzers/$version" |
                  jq --raw-output .hash
              )
              jq --null-input --arg version "$version" --arg hash "$hash" \
                '{ version: $version, hash: $hash }' >fsharp-analyzers.json
              "$(nix build --no-link --print-out-paths .#default.fetch-deps)" deps.json
              # 生成されたJSONをリポジトリのフォーマット規約(prettier)に揃えます。
              nix fmt deps.json fsharp-analyzers.json
            '';
          };
        in
        {
          treefmt.config = {
            projectRootFile = "flake.nix";
            programs = {
              actionlint.enable = true;
              deadnix.enable = true;
              fantomas = {
                enable = true;
                # デフォルトはpkgs.dotnet-sdkなのでプロジェクトと同じSDKに揃えます。
                inherit dotnet-sdk;
              };
              nixf-diagnose.enable = true;
              nixfmt.enable = true;
              prettier.enable = true;
              shellcheck.enable = true;
              shfmt.enable = true;
              statix.enable = true;
              typos = {
                enable = true;
                # 綴りの誤りは報告するだけにして、書き換えさせない。
                # 固有名詞や識別子が別の語へ黙って書き換わると、
                # コーディングエージェントなどが変更に気付かず混乱する。
                # 報告を見て、本当の誤りなら手で直し、正しい表記なら_typos.tomlへ登録する。
                autoFix = false;
              };
              zizmor.enable = true;
            };
            settings.formatter = {
              editorconfig-checker = {
                command = pkgs.editorconfig-checker;
                includes = [ "*" ];
              };
              zizmor.options = [ "--pedantic" ];
            };
          };

          checks = {
            claude-gakugeiin = claudeGakugeiin;

            # F#アナライザーが違反を実際に失敗にできることを確かめます。
            # パッケージの更新でアナライザーの読み込み先が変わって1件も読み込まれなくなっても、
            # 違反の無いソースのリントは成功し続けるため、それだけでは無効になったことに気付けません。
            # G-Research.FSharp.Analyzersが指摘する、
            # 単一の引数の`String.EndsWith`を追記したソースのビルドが、
            # その診断で失敗することを確かめます。
            lint-detects-violation =
              let
                failed = pkgs.testers.testBuildFailure (
                  claudeGakugeiin.overrideAttrs (old: {
                    # 要るのはpostCheckのリントだけなので、
                    # テストの実行は飛ばしてフックだけを走らせます。
                    checkPhase = ''
                      runHook preCheck
                      runHook postCheck
                    '';
                    postPatch = (old.postPatch or "") + ''
                      printf '\nlet violation (s: string) = s.EndsWith "x"\n' >>src/ClaudeGakugeiin/Paths.fs
                    '';
                  })
                );
              in
              pkgs.runCommand "lint-detects-violation" { } ''
                grep --quiet GRA-STRING-001 ${failed}/testBuildFailure.log
                touch $out
              '';
          };

          packages = {
            default = claudeGakugeiin;
            # flake.lockの管理バージョンをre-exportすることで安定した利用を促進。
            inherit (pkgs)
              nix-fast-build
              ;
            inherit update-deps;
          };

          devShells.default = pkgs.mkShell {
            buildInputs = with pkgs; [
              # treefmtで指定したプログラムの単体版。
              actionlint
              deadnix
              editorconfig-checker
              fantomas
              nixf-diagnose
              nixfmt
              prettier
              shellcheck
              shfmt
              statix
              typos
              zizmor

              # nixの関連ツール。
              nix-fast-build

              # GitHub関連ツール。
              gh

              # F#開発ツール。
              dotnet-sdk
              fsautocomplete
              fsharp-analyzers
            ];
            env = fsharpAnalyzersEnv // {
              DOTNET_ROOT = "${dotnet-sdk}/share/dotnet";
              # 初回実行時のウェルカムバナーやロゴ出力を抑止してコマンド出力を綺麗に保ちます。
              DOTNET_NOLOGO = "1";
              DOTNET_CLI_TELEMETRY_OPTOUT = "1";
            };
          };
        };
    };

  nixConfig = {
    extra-substituters = [
      "https://cache.nixos.org/"
      "https://niks3-public.ncaq.net/"
      "https://ncaq.cachix.org/"
      "https://nix-community.cachix.org/"
    ];
    extra-trusted-public-keys = [
      "cache.nixos.org-1:6NCHdD59X431o0gWypbMrAURkbJ16ZPMQFGspcDShjY="
      "niks3-public.ncaq.net-1:e/B9GomqDchMBmx3IW/TMQDF8sjUCQzEofKhpehXl04="
      "ncaq.cachix.org-1:XF346GXI2n77SB5Yzqwhdfo7r0nFcZBaHsiiMOEljiE="
      "nix-community.cachix.org-1:mB9FSh9qf2dCimDSUo8Zy7bkq5CX+/rkCWyvRCYg3Fs="
    ];
  };
}
