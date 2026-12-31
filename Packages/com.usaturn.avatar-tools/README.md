# Usaturn Avatar Tools

Unity 2022.3 向けのエディター拡張です。旧 `usaturn-EditorTools` と同時に導入すると、同じ GUID のアセットが競合します。旧版のファイルは自動で削除しません。[導入・移行手順](https://github.com/usaturn/usaturn-avatar-tools#readme)を確認してください。

## UnityPackage をまとめて取り込む

**Tools → usaturn → UnityPackage → パス貼り付け一括インポート** を開きます。Windows では `Ctrl+Shift+U` も使えます。

1. 信頼できる `.unitypackage` をドロップするか、フルパスを 1 行ずつ貼り付けます。
2. ファイルの順番と件数を確認して **確認なしで全件インポート** を押します。パッケージごとの選択画面を省略するため、既存ファイルが上書きされる場合があります。実行前にプロジェクトのバックアップを取ってください。
3. **Tools → usaturn → UnityPackage → 前回のインポート結果を表示** で、今回の Unity セッションの処理結果を確認できます。

## 衣装を変換する前に体型を比較する

**Tools → usaturn → もちふぃった～相性チェッカー** を開き、衣装を着せていないアバターの FBX またはプレハブを登録します。2 体の比較や総当たり表で体型差を確認できます。結果は衣装の変換しやすさの目安です。衣装の変換処理は行いません。

登録データには体型の計測値、アセットのパス、メッシュ名などが含まれます。同じユーザーの Unity プロジェクト間で共有し、Windows では `%LOCALAPPDATA%\MochiFitCompat\avatars.json` に保存します。

## Resonite 向けに発色を調整する

lilToon、Modular Avatar、Modular Avatar の Resonite support、NDMF 1.15.1 以上の 1.x を別途導入します。

1. Hierarchy でアバターや衣装のルートを選び、**Tools → Resonite → 発色の自動設定** を開きます。
2. 検出されたマテリアルと適用箇所を確認し、**設定を登録** を押します。設定は対象のシーンオブジェクトに保存されます。
3. NDMF Console で **Resonite** を選び、ビルドします。登録した箇所のマテリアルをビルド用に複製して変換します。

## 長い袖に重力を適用する

配布版の Windows 専用機能です。Resonite support、ローカルの Resonite、Resonite に対応した .NET ランタイムが必要です。自動検出に失敗する場合は、環境変数 `USATURN_RESONITE_PATH` に Resonite のインストール先を指定します。

**Tools → Resonite → 長い袖に重力を適用** で切り替えます。初期状態はオンです。Resonite ビルドの完了時に、同梱の `ResoniteSleevePackageTool.bytes` を `Library/Usaturn` に DLL としてコピーし、`dotnet` で実行します。対象のボーンがあれば出力された `.resonitepackage` を更新します。補正が不要な場合はビルド前にオフにしてください。

[処理の詳細とソースコード](https://github.com/usaturn/usaturn-avatar-tools/tree/main/tools/ResoniteSleevePackageTool) · [変更履歴](CHANGELOG.md) · [MIT ライセンス](LICENSE.md)
