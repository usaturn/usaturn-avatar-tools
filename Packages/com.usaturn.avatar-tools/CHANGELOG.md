# 変更履歴

## 1.7.0

- Resonite support 0.0.49 と Resonite 2026.12.24.1224 の組み合わせで発生するブレンドシェイプ変換エラーの診断、手動の互換修正、元の DLL と PDB への復元を追加。
- 既存の袖の重力補正を **Tools → Usaturn Avatar Tools → Resonite** からも操作できるように変更。

## 1.6.0（初回 VPM 版）

- 公開名を Usaturn Avatar Tools とし、パッケージ ID を `com.usaturn.avatar-tools` に設定。
- Unity の拡張機能を `Editor`、アバターに保存する発色設定を `Runtime` に整理。
- 既存のスクリプトの GUID、名前空間、アセンブリ名、メニュー位置を維持。
- 画面のバージョン表示に Unity が読み込んだパッケージ情報を使用。
- Windows 用の袖の重力補正ツールを配布時にビルド。ソースだけで導入した場合は補正を無効化。

## 1.5.2

旧 `usaturn-EditorTools_v1.5.2.unitypackage` を移行元とした。
