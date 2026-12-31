# Usaturn Avatar Tools

Unity 2022.3 向けのアバター制作ツール集です。複数の `.unitypackage` をまとめて取り込んだり、衣装を変換する前にアバターの体型差を比較したりできます。Resonite 向けのビルドでは、マテリアルの発色や長い袖の揺れも調整できます。

| 機能 | Unity のメニュー |
| --- | --- |
| UnityPackage の一括インポート | Tools → usaturn → UnityPackage → パス貼り付け一括インポート |
| 衣装の変換元と変換先の比較 | Tools → usaturn → もちふぃった～相性チェッカー |
| lilToon マテリアルの検出と変換 | Tools → Resonite → 発色の自動設定 |
| Puppeteer の非公式互換修正（Windows 版 Unity、配布版のみ） | Tools → Usaturn Avatar Tools → Resonite → 互換性をチェック |
| 長い袖の重力補正（Windows 版 Unity、配布版のみ） | Tools → Resonite → 長い袖に重力を適用 |

[機能ごとの使い方と必要なパッケージ](Packages/com.usaturn.avatar-tools/README.md) · [変更履歴](Packages/com.usaturn.avatar-tools/CHANGELOG.md)

## インストール

**旧 `usaturn-EditorTools` を使っている方は、先に[移行手順](docs/vpm.md#旧版からの移行)を確認してください。** 同じアセット GUID とアセンブリ名を使うため、両方を同時に入れると競合します。

### VRChat Creator Companion（VCC）から導入する

初回リリースの公開後は、[Usaturn VPM](https://usaturn.github.io/vpm/) の **VCC に追加** を押すか、次の URL を手動で登録します。

```text
https://usaturn.github.io/vpm/index.json
```

1. VCC の **Settings → Packages → Add Repository** で URL を貼り付け、**Add** を押します。
2. 一覧の名前とパッケージを確認し、**I Understand, Add Repository** を押します。
3. 対象プロジェクトの **Manage Project** で **Usaturn Avatar Tools**（`com.usaturn.avatar-tools`）を追加します。
4. Unity を開き、**Tools → usaturn** にメニューが表示されることを確認します。

Resonite 連携用のパッケージは別途導入してください。袖の重力補正は初期状態でオンです。対応する Windows 環境では Resonite 向けビルドの完了時に同梱の .NET ツールを起動し、出力ファイルを更新します。補正しない場合はビルド前に **Tools → Resonite → 長い袖に重力を適用** のチェックを外してください。

Puppeteer の互換修正は起動時に診断だけを行います。対象の環境で `MeshX.AddBlendShape` のエラーが出る場合は、[適用と復元の手順](Packages/com.usaturn.avatar-tools/README.md#puppeteer-の互換修正)を確認してください。

### ソースから試す

Unity を閉じた状態で、[Packages/com.usaturn.avatar-tools](Packages/com.usaturn.avatar-tools) を検証用プロジェクトの `Packages` 直下へフォルダーごとコピーします。VCC の User Packages からローカルのパッケージを登録することもできます。ソースには実行ファイルが含まれないため、袖の重力補正と Puppeteer の互換修正は無効です。VCC の配布版に切り替えるときは、先に手動で配置したフォルダーを退避してください。

## 開発と配布

- [旧版の移行と VPM 配布手順](docs/vpm.md)
- [発色の自動設定の仕様](docs/resonite-color-settings.md)
- [Puppeteer の互換修正とテスト](tools/ResonitePuppeteerPatcher/README.md)
- [袖の補正処理とビルド方法](tools/ResoniteSleevePackageTool/README.md)

不具合は [GitHub Issues](https://github.com/usaturn/usaturn-avatar-tools/issues) に、Unity とパッケージのバージョン、再現手順を添えてお知らせください。ログを載せる際は、ユーザー名やローカルのパスを伏せてください。購入したアバターや衣装のデータは添付しないでください。

## ライセンス

Usaturn Avatar Tools は [MIT ライセンス](LICENSE) で配布します。別途導入するツールやアセットには、それぞれの利用条件が適用されます。
