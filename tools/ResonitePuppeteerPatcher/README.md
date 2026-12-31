# Resonite Puppeteer 互換修正

[上流の Issue #251](https://github.com/bdunderscore/modular-avatar-resonite/issues/251) で報告された `MeshX.AddBlendShape(string)` の呼び出しに対する暫定対応。Windows 版 Unity 2022.3.22f1、Resonite support 0.0.49、Steam 版 Resonite 2026.12.24.1224 の組み合わせで使う。

## 配布と動作

[配布手順](../../docs/vpm.md)に従い、Windows 版 Resonite の `Mono.Cecil.dll` を参照してビルドする。ZIP に追加するのはこのディレクトリの C# から生成した `ResonitePuppeteerPatcher.bytes` とそのメタデータ。Puppeteer、Mono.Cecil、Resonite 本体は同梱しない。実行には .NET 11 ランタイムを使う。

[Unity 側のメニュー](../../Packages/com.usaturn.avatar-tools/Editor/Resonite/Compatibility/PuppeteerCompatibility.cs)から一時ディレクトリのヘルパーを起動する。`check` は通常の診断、`check-restore` は復元前の診断を行い、どちらもファイルを変更しない。復元前の診断と復元では Steam の探索も本体の検査も行わない。`apply` と `restore` は確認ダイアログで許可した場合にだけ実行する。

- [PuppeteerInstallation.cs](../../Packages/com.usaturn.avatar-tools/Editor/Resonite/Compatibility/PuppeteerInstallation.cs) で Steam のライブラリを登録順に調べ、最初に `appmanifest_2519830.acf` から取得した `installdir` を使う。登録が見つからない場合は Launcher と同じ既定のインストール先を使う。対象外の版でも別のコピーには切り替えない。
- [Program.cs](Program.cs) でパッケージの場所、名前、バージョン、DLL と PDB の SHA-256 を照合する。適用には Steam 版のビルド番号、Elements.Assets と Mono.Cecil の SHA-256 も必要。別バージョンは書き換えず、メタデータから新しい生成 API への移行を判定する。
- [BlendShapePatch.cs](BlendShapePatch.cs) で `MeshTranslator.ToMeshX` のローカル変数 2 個とメソッド呼び出し 5 か所を変更する。頂点ごとの配列を渡すため `AddDenseBlendShape`、`DenseBlendShape.AddFrame` と `DenseBlendShapeFrame` の位置・法線・接線の設定メソッドを使う。各シグネチャを実物の API と照合する。
- 生成した両ファイルのハッシュを照合し、配布時のファイルをプロジェクト内の `UserSettings/Usaturn/Puppeteer/0.0.49` に保存する。置換はファイル単位で行う。失敗した場合は変更済みのファイルを戻す。途中で強制終了した場合は次の診断で組み合わせを確認し、認識できる状態なら復元できる。
- 復元にも元ファイルと適用済みファイルのハッシュを使う。Resonite の更新後も .NET 11 があれば利用できる。バックアップの破損や未知の変更を検出した場合は書き換えを止める。

## Windows での回帰テスト

PowerShell 7 で、ビルドした ZIP を展開したディレクトリと、未変更の 0.0.49 に入っている DLL と PDB のディレクトリを指定する。

```powershell
$engine = 'C:\Program Files (x86)\Steam\steamapps\common\Resonite'
$original = 'C:\test\nadena.dev.modular-avatar.resonite\ResoPuppet~'
$patcher = 'C:\test\com.usaturn.avatar-tools\Editor\Resonite\ResonitePuppeteerPatcher.bytes'
./tools/ResonitePuppeteerPatcher/Test.ps1 -ResoniteDirectory $engine -OriginalDirectory $original -Patcher $patcher
```

テストは一時ディレクトリに入力をコピーする。API の変更、再適用、元ファイルとの完全一致、未対応環境、ジャンクション、DLL のロック、バックアップの破損、途中で停止した状態を検査する。実際のプロジェクトや Resonite のインストール先には書き込まない。
