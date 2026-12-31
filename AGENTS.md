# AGENTS.md

- 開発は [usaturn/agent-workspace](https://github.com/usaturn/agent-workspace) から行う。Git・Issue・PR の手順はワークスペースのスキルに従う。
- 検証入口: `uv run tools/build_vpm.py --check`
- **Spec・Plan は agent-workspace の `docs_draft/superpowers/` に保存し、このリポジトリに commit しない。**
- GitHub Actions は無効。検証はローカルで行う。
- ファイル名には英数字を使い、日本語を含めない。
- 袖の補正ツールは配布時にソースからビルドし、実行ファイルを Git に含めない。
