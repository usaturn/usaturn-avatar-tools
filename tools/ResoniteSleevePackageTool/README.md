# Resonite 向けの袖重力

VPM 配布版の Windows 版 Unity で **Tools → Resonite → 長い袖に重力を適用** をオンにして、NDMF Console から普段どおり Resonite 向けにビルドする。初期設定はオン。変換済みパッケージにある袖の `DynamicBoneChain` に、ワールドの下向きの重力を設定する。

判定にはヒューマノイドの腕、スキンメッシュからのボーン参照、ボーンの連続長を使う。腕から伸びる4本以上のボーンで、連続する枝が前腕長の1.25倍以上あり、汎用テンプレートから重力 `0` を受けるチェーンが対象。既存の揺れものとコライダーを使う。ワールドの下向きに重力 `-9.81`、弾性 `4`、硬さ `0.05` を設定する。対応する `DynamicField` の参照を解除し、Resonite の読み込み時に共有テンプレートが補正値を上書きするのを防ぐ。

Windows の Steam 版 Resonite からデータの読み書きに使うライブラリと .NET ランタイム設定を読み込む。独自の場所にインストールした場合は `USATURN_RESONITE_PATH` に Resonite のインストール先を指定できる。

## 実行時の処理

[Unity 側の処理](../../Packages/com.usaturn.avatar-tools/Editor/Resonite/ResoniteSleeveGravity.cs)はビルド完了時に、同梱の `ResoniteSleevePackageTool.bytes` を `Library/Usaturn/ResoniteSleevePackageTool.dll` にコピーし、`dotnet exec` で起動する。[Program.cs](Program.cs) は出力パッケージのコピーを編集し、対象が見つかった場合に元の出力を置き換える。Unity のシーンと元のアバターは編集しない。

## 配布用のビルド

Windows に uv、Windows PowerShell、.NET SDK、Resonite を用意する。`Build.ps1` は Resonite の `Renderite.Host.runtimeconfig.json` に記載された `Microsoft.NETCore.App` とメジャー・マイナーが一致し、指定されたパッチ版以上のランタイムを使用する。`dotnet --list-runtimes` と `dotnet --list-sdks` でインストール状況を確認できる。Linux でも `pwsh`、.NET SDK、同じ Resonite の DLL と設定ファイルを用意すれば ZIP を作成できる。Unity からの起動と補正の確認には Windows を使う。

[VPM 配布手順](../../docs/vpm.md#配布ファイルを作る)で [build_vpm.py](../build_vpm.py) を実行すると、[Build.ps1](Build.ps1) がローカルの `Elements.Core.dll` を参照して一時フォルダーにヘルパーをコンパイルする。生成したファイルと [元の GUID を持つ .meta](ResoniteSleevePackageTool.bytes.meta) を ZIP に追加する。Resonite の DLL やランタイムは同梱しない。ソースから直接導入した場合はヘルパーがないため、ビルド後の処理は登録されない。
