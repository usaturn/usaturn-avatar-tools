# 旧版からの移行と VPM 配布手順

## 旧版からの移行

`Assets/usaturn` 版と `Packages/com.usaturn.avatar-tools` 版は同じスクリプト GUID を使います。[package.json](../Packages/com.usaturn.avatar-tools/package.json) には旧ファイルを自動削除する設定を入れていません。まずプロジェクトのコピーで移行してください。

1. Unity を閉じ、旧版のファイルと対応する `.meta` を確認します。独自に追加・変更したファイルは別途保管します。
2. 旧版のツールとその `.meta` だけをプロジェクト外に退避します。統合前の個別配布版がある場合は、`PasteUnityPackageImporter.cs` と相性チェッカーの重複も調べます。共有の `Assets/Editor` フォルダーは残してください。
3. Unity を開く前に[新しいパッケージを導入](../README.md#インストール)します。Unity を開き、コンパイル、既存の発色設定の参照、ツールのメニュー、Windows で `Ctrl+Shift+U` が一度だけ反応することを確認します。

## 配布元の検査

リポジトリのルートで [uv](https://docs.astral.sh/uv/) を使います。検査には Unity と Resonite は不要です。

```sh
uv run tools/build_vpm.py --check
uv run --no-project --python 3.14 --with pytest --with "pydantic>=2.12,<3" python -m pytest -q tools/test_build_vpm.py
```

パッケージ ID、バージョンと配布 URL の対応、アセットと `.meta` の組み合わせ、GUID の重複、配布対象外のファイルを検査します。テストではビルド結果を代用し、ZIP の内容と VPM 一覧の更新を確認します。

## 配布ファイルを作る

1. [package.json](../Packages/com.usaturn.avatar-tools/package.json) の `version` と `url`、[変更履歴](../Packages/com.usaturn.avatar-tools/CHANGELOG.md) を更新します。タグは `v<version>`、ZIP 名は `com.usaturn.avatar-tools-<version>.zip` です。画面のバージョン表示には Unity のパッケージ情報を使います。
2. Windows で [袖の重力補正ツールのビルド環境](../tools/ResoniteSleevePackageTool/README.md) を用意し、[Puppeteer 互換修正ツール](../tools/ResonitePuppeteerPatcher/README.md) のビルドに使う Resonite 2026.12.24.1224 と .NET 11 ランタイムを確認します。PowerShell で次の変数を実際のインストール先に合わせます。

   ```powershell
   $resonite = 'C:\Program Files (x86)\Steam\steamapps\common\Resonite'
   ```

3. [Usaturn VPM](https://github.com/usaturn/vpm) の最新の `main` にある `docs/index.json` を使います。最初のリリースでも空の一覧を読み込みます。指定したファイルが最新かを確認し、他のツールと公開済みのバージョンを残します。

   ```powershell
   $previous = Join-Path $env:TEMP ([guid]::NewGuid().ToString() + '.json')
   $url = 'https://raw.githubusercontent.com/usaturn/vpm/main/docs/index.json'
   Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $previous -ErrorAction Stop
   uv run tools/build_vpm.py --previous "$previous" --resonite-directory "$resonite"
   if ($LASTEXITCODE) { throw 'VPM build failed' }
   ```

   一覧の取得に失敗した場合は作業を中断します。`--initial` は空の一覧からのローカル検証用です。公開済みの一覧を置き換える用途には使わないでください。

4. 成功すると `dist/` に ZIP と `index.json` が生成されます。ZIP の直下に `package.json` があり、`Editor/Resonite/` に再ビルドした袖の補正用と Puppeteer 互換修正用の 2 つの `.bytes` と対応する `.meta` があります。ZIP の SHA-256 は一覧の `zipSHA256` に入ります。ビルド処理はファイルを公開しません。

## 公開前後の確認

1. ZIP を空のフォルダーへ展開し、VCC の **Settings → Packages → User Packages** でローカルパッケージを登録します。[実機での確認と画面の撮影](#実機での確認と画面の撮影)を行います。
2. GitHub Releases で対象のタグの下書きを作り、確認した ZIP を添付します。正式版の公開後、`package.json` の URL からその ZIP をダウンロードして、配布ファイルとハッシュを照合します。過去の ZIP は残します。
3. `usaturn/vpm` の最新の `docs/index.json` と手順 3 の入力を比較し、差があれば最新の一覧に今回のバージョンだけを追加します。差がなければ `dist/index.json` をそのまま使えます。リリースした ZIP を再ビルドせずに一覧を検証し、PR で反映します。
4. GitHub Pages で `https://usaturn.github.io/vpm/index.json` に反映されたことを確認します。ローカルの登録を外してから、[VCC の登録手順](../README.md#インストール)で新規導入と、旧版がある場合は更新を確認します。

## 実機での確認と画面の撮影

Windows で Unity 2022.3 の検証用プロジェクトを使い、Unity と各パッケージのバージョンを記録します。撮影には公開できるアセットを使い、ユーザー名とローカルのパスを隠してください。

| 機能 | 操作と期待する結果 | 紹介画像のファイル名 |
| --- | --- | --- |
| 一括インポート | Resonite 連携なしで安全なテスト用ファイルを 2 件ドロップし、処理後に追加されたアセットを結果画面と照合 | `import-result.png` |
| 相性チェック | 2 体の素体を登録して比較し、計測値と総当たり表を確認 | `body-comparison.png` |
| 発色 | 連携パッケージを入れ、登録の有無で同じモデルをビルド。Resonite の同じ照明と視点で比較し、Unity の元マテリアルも確認 | `color-before.png` と `color-after.png` |
| 袖の補正 | 長い袖でオフ・オンの順にビルドし、適用ログと同じ腕の姿勢での袖の落ち方を比較。対象外の衣装も確認 | `sleeve-before.png` と `sleeve-after.png` |

[VRChat のパッケージ仕様](https://vcc.docs.vrchat.com/vpm/packages/) · [VPM 一覧の形式](https://vcc.docs.vrchat.com/vpm/repos/) · [一覧の公開](https://vcc.docs.vrchat.com/guides/create-listing/) · [GitHub Releases のダウンロード URL](https://docs.github.com/en/repositories/releasing-projects-on-github/linking-to-releases)
