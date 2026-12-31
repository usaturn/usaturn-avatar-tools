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
2. Windows で [袖の重力補正ツールのビルド環境](../tools/ResoniteSleevePackageTool/README.md) を用意します。PowerShell で次の変数を実際のインストール先に合わせます。

   ```powershell
   $resonite = 'C:\Program Files (x86)\Steam\steamapps\common\Resonite'
   ```

3. **初回だけ**次のコマンドを実行します。

   ```powershell
   uv run tools/build_vpm.py --initial --resonite-directory "$resonite"
   ```

   **2 回目以降**は、直前の正式リリースの `index.json` を取得し、過去のバージョンを引き継ぎます。取得に失敗した場合は作業を中断してください。

   ```powershell
   $url = 'https://github.com/usaturn/usaturn-avatar-tools/releases/latest/download/index.json'
   $previous = Join-Path $env:TEMP ([guid]::NewGuid().ToString() + '.json')
   Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $previous -ErrorAction Stop
   uv run tools/build_vpm.py --previous "$previous" --resonite-directory "$resonite"
   ```

4. 成功すると `dist/` に ZIP と `index.json` が生成されます。ZIP の直下に `package.json` があり、`Editor/Resonite/` に再ビルドした `.bytes` と対応する `.meta` があります。ZIP の SHA-256 は一覧の `zipSHA256` に入ります。ビルド処理はファイルを公開しません。

## 公開前後の確認

- ZIP を空のフォルダーへ展開し、VCC の **Settings → Packages → User Packages** でローカルパッケージを登録します。Unity 2022.3 の検証用プロジェクトで、Resonite 連携なしでの一括インポートと相性チェック、連携ありでの発色と袖の補正を確認します。袖の補正はオン・オフ両方でビルドし、出力の違いを確認してください。
- GitHub Releases で対象のタグの下書きを作り、今回の ZIP と `index.json` を添付します。ファイル名と配布 URL を照合し、正式版として最新リリースに設定して公開します。過去の ZIP は残します。
- ローカルの登録を外してから、[VCC の登録手順](../README.md#インストール)で一覧を取得し、新規導入と旧バージョンからの更新を確認します。

[VRChat のパッケージ仕様](https://vcc.docs.vrchat.com/vpm/packages/) · [VPM 一覧の形式](https://vcc.docs.vrchat.com/vpm/repos/) · [一覧の公開](https://vcc.docs.vrchat.com/guides/create-listing/) · [GitHub Releases のダウンロード URL](https://docs.github.com/en/repositories/releasing-projects-on-github/linking-to-releases)
