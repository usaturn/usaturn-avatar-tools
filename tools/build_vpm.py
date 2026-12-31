# /// script
# requires-python = ">=3.14"
# dependencies = ["pydantic>=2.12,<3"]
# ///
"""Unity パッケージを検査し、GitHub Releases 用の ZIP と VPM 一覧を作る。"""

import argparse
import hashlib
import json
import os
import re
import subprocess
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

from pydantic import BaseModel, ConfigDict, Field

TOOLS = Path(__file__).resolve().parent
PACKAGE = TOOLS.parent / "Packages" / "com.usaturn.avatar-tools"
SLEEVE = TOOLS / "ResoniteSleevePackageTool"
HELPER = "Editor/Resonite/ResoniteSleevePackageTool.bytes"
HELPER_META = SLEEVE / (Path(HELPER).name + ".meta")
PATCHER = "Editor/Resonite/ResonitePuppeteerPatcher.bytes"
PATCHER_META = TOOLS / "ResonitePuppeteerPatcher" / (Path(PATCHER).name + ".meta")
HELPERS = {HELPER: HELPER_META, PATCHER: PATCHER_META}
RELEASES = "https://github.com/usaturn/usaturn-avatar-tools/releases"
LISTING_URL = "https://usaturn.github.io/vpm/index.json"
LISTING_ID = "com.usaturn.vpm"


class Author(BaseModel):
    model_config = ConfigDict(extra="allow", str_min_length=1)
    name: str
    email: str = Field(pattern=r"^[^@\s]+@[^@\s]+\.[^@\s]+$")


class Manifest(BaseModel):
    model_config = ConfigDict(extra="allow", str_min_length=1)
    name: str
    displayName: str
    version: str = Field(pattern=r"^(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){2}$")
    url: str
    license: str
    author: Author
    vpmDependencies: dict[str, str]

    @property
    def filename(self) -> str:
        return f"{self.name}-{self.version}.zip"

    def validate_release(self, package: Path) -> None:
        if self.name != package.name or self.url != f"{RELEASES}/download/v{self.version}/{self.filename}":
            raise ValueError("パッケージ名、バージョン、配布 URL を確認してください。")


class ReleasedManifest(Manifest):
    zipSHA256: str = Field(pattern=r"^[0-9a-fA-F]{64}$")


def package_files(package: Path) -> dict[str, bytes]:
    """配布対象を限定し、ローカルの設定や過去のビルド成果物が混じったら止める。"""
    files: dict[str, bytes] = {}
    assets: set[str] = set()
    documents = {"package.json", "README.md", "CHANGELOG.md", "LICENSE.md"}
    for path in package.rglob("*"):
        relative = path.relative_to(package)
        name = relative.as_posix()
        if path.is_symlink() or path.is_junction() or path.name.startswith(".") or name.removesuffix(".meta") in HELPERS:
            raise ValueError(f"配布対象外のファイルです: {name}")
        if path.is_dir():
            assets.add(name)
            continue
        if path.suffix != ".meta":
            if name not in documents and not (
                relative.parts[0] in {"Editor", "Runtime"} and path.suffix in {".cs", ".asmdef", ".shader"}
            ):
                raise ValueError(f"配布対象外のファイルです: {name}")
            assets.add(name)
        files[name] = path.read_bytes()

    missing = (documents | {"Editor", "Runtime"}) - assets
    if missing:
        raise ValueError(f"配布に必要なファイルまたはフォルダーがありません: {sorted(missing)}")
    if files["LICENSE.md"] != (TOOLS.parent / "LICENSE").read_bytes():
        raise ValueError("リポジトリとパッケージのライセンスが異なります。")
    for name, meta in HELPERS.items():
        assets.add(name)
        files[name + ".meta"] = meta.read_bytes()
    metadata = {name.removesuffix(".meta") for name in files if name.endswith(".meta")}
    if assets != metadata:
        raise ValueError(f"アセットと .meta が対応していません: {sorted(assets ^ metadata)}")
    guids = set()
    for asset in sorted(assets):
        match = re.search(rb"(?m)^guid: ([0-9a-f]{32})\r?$", files[asset + ".meta"])
        if not match or match[1] in guids:
            raise ValueError(f"GUID が不正または重複しています: {asset}")
        guids.add(match[1])
    return files


def read_manifest(package: Path, files: dict[str, bytes]) -> Manifest:
    manifest = Manifest.model_validate_json(files["package.json"])
    manifest.validate_release(package)
    if "zipSHA256" in manifest.model_fields_set:
        raise ValueError("zipSHA256 は VPM 一覧にだけ記載します。")
    return manifest


def compile_helper(engine: Path, output: Path, patcher: Path) -> None:
    subprocess.run(
        [
            "powershell.exe" if os.name == "nt" else "pwsh",
            "-NoProfile",
            "-NonInteractive",
            "-File",
            str(SLEEVE / "Build.ps1"),
            "-ResoniteDirectory",
            str(engine.resolve(strict=True)),
            "-OutputPath",
            str(output),
            "-PatcherOutputPath",
            str(patcher),
        ],
        check=True,
    )


def build(package: Path, engine: Path, previous: Path | None, destination: Path) -> Path:
    files = package_files(package)
    manifest = read_manifest(package, files)
    if previous is None:
        listing = {
            "name": "Usaturn VPM",
            "author": manifest.author.name,
            "id": LISTING_ID,
            "url": LISTING_URL,
            "packages": {},
        }
    else:
        listing = json.loads(previous.read_bytes())
        if listing["id"] != LISTING_ID or listing["url"] != LISTING_URL:
            raise ValueError("別のリポジトリの一覧です。")

    packages = listing["packages"]
    if not isinstance(packages, dict):
        raise ValueError("VPM 一覧の packages はオブジェクトである必要があります。")
    versions = packages.setdefault(manifest.name, {"versions": {}})["versions"]
    if manifest.version in versions:
        raise ValueError("同じバージョンが登録済みです。")
    for version, data in versions.items():
        released = ReleasedManifest.model_validate(data)
        released.validate_release(package)
        if version != released.version:
            raise ValueError(f"一覧とマニフェストのバージョンが異なります: {version}")

    with TemporaryDirectory() as directory:
        outputs = {name: Path(directory) / Path(name).name for name in HELPERS}
        compile_helper(engine, outputs[HELPER], outputs[PATCHER])
        for name, path in outputs.items():
            files[name] = path.read_bytes()
            if not files[name]:
                raise ValueError(f"ビルドしたヘルパーが空です。{name}")

    destination.mkdir(parents=True, exist_ok=True)
    archive = destination / manifest.filename
    with ZipFile(archive, "w") as package_zip:
        for name, data in sorted(files.items()):
            package_zip.writestr(ZipInfo(name), data, compress_type=ZIP_DEFLATED)

    versions[manifest.version] = {
        **manifest.model_dump(),
        "zipSHA256": hashlib.sha256(archive.read_bytes()).hexdigest(),
    }
    index = destination / "index.json"
    index.write_text(json.dumps(listing, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    return index


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--check", action="store_true", help="ソースの構成とマニフェストを検査")
    mode.add_argument("--initial", action="store_true", help="初回の VPM 一覧を作成")
    mode.add_argument("--previous", type=Path, help="前回公開した index.json を引き継ぐ")
    parser.add_argument("--resonite-directory", type=Path, help="Windows 版 Resonite のインストール先")
    args = parser.parse_args()
    if args.check:
        manifest = read_manifest(PACKAGE, package_files(PACKAGE))
        print(f"{manifest.name} {manifest.version} OK")
        return
    if not args.resonite_directory:
        parser.error("配布用ビルドには --resonite-directory を指定してください。")
    print(build(PACKAGE, args.resonite_directory, args.previous, TOOLS.parent / "dist"))


if __name__ == "__main__":
    main()
