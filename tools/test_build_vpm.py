import hashlib
import json
import shutil
from pathlib import Path
from zipfile import ZipFile

import build_vpm
import pytest


def test_release_bundles_fresh_helper_and_preserves_previous_versions(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    # 実行ファイルを実行せず、ビルド直後の出力だけが ZIP に入ることを確認する。
    built = []

    def compile_helper(engine: Path, output: Path, patcher: Path) -> None:
        assert not output.exists()
        built.append(f"build {len(built)}".encode())
        output.write_bytes(built[-1])
        assert not patcher.exists()
        patcher.write_bytes(b"patch " + built[-1])

    monkeypatch.setattr(build_vpm, "compile_helper", compile_helper)
    package = tmp_path / build_vpm.PACKAGE.name
    shutil.copytree(build_vpm.PACKAGE, package)
    manifest_path = package / "package.json"
    first = build_vpm.build(package, tmp_path, None, tmp_path / "first")
    previous = json.loads(first.read_bytes())
    manifest = json.loads(manifest_path.read_bytes())
    versions = previous["packages"][manifest["name"]]["versions"]
    # 共有する一覧には、別の配布元や異なるバージョン体系のツールも追加できる。
    other = {"versions": {"0.1.0-beta.1": {"name": "example.other", "version": "0.1.0-beta.1"}}}
    previous["packages"]["example.other"] = other
    first.write_text(json.dumps(previous), encoding="utf-8")

    old = manifest["version"]
    major, minor, patch = map(int, old.split("."))
    manifest["version"] = f"{major}.{minor}.{patch + 1}"
    manifest["url"] = manifest["url"].replace(old, manifest["version"])
    manifest_path.write_text(json.dumps(manifest), encoding="utf-8")
    second = build_vpm.build(package, tmp_path, first, tmp_path / "second")
    packages = json.loads(second.read_bytes())["packages"]
    assert packages["example.other"] == other
    updated = packages[manifest["name"]]["versions"]
    latest = updated.pop(manifest["version"])
    assert updated == versions
    archive = second.parent / latest["url"].split("/")[-1]
    assert latest.pop("zipSHA256") == hashlib.sha256(archive.read_bytes()).hexdigest()
    with ZipFile(archive) as package_zip:
        assert json.loads(package_zip.read("package.json")) == latest == manifest
        assert package_zip.read(build_vpm.HELPER) == built[1]
        assert package_zip.read(build_vpm.HELPER + ".meta") == build_vpm.HELPER_META.read_bytes()
        patcher = "Editor/Resonite/ResonitePuppeteerPatcher.bytes"
        assert package_zip.read(patcher) == b"patch " + built[1]
        assert package_zip.read(patcher + ".meta") == build_vpm.PATCHER_META.read_bytes()
        assert set(package_zip.namelist()) == {
            path.relative_to(package).as_posix() for path in package.rglob("*") if path.is_file()
        } | {build_vpm.HELPER, build_vpm.HELPER + ".meta", patcher, patcher + ".meta"}


def test_rejects_local_files_before_packaging(tmp_path: Path) -> None:
    package = tmp_path / build_vpm.PACKAGE.name
    shutil.copytree(build_vpm.PACKAGE, package)
    (package / "Editor" / ".env").write_text("private", encoding="utf-8")
    with pytest.raises(ValueError):
        build_vpm.package_files(package)
