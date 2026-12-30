"""Register a local Windows build. No remote service or prior handoff is needed."""
import argparse
import hashlib
import json
import os
import re
import shutil
import sys
import tempfile
from pathlib import Path
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parent
sys.path.insert(0, str(ROOT / "sync"))
import bridge as b


def extract_summary(root, explicit=""):
    if not explicit:
        return b._extract_changes_summary(root)
    if not b.shareable_brief(explicit):
        raise ValueError("摘要含有不宜共享的内容。")
    note = b._sanitize_brief(explicit)
    if not note or not b.shareable_brief(note):
        raise ValueError("请提供可共享的简短摘要。")
    return note


def required_files():
    for suffix in (".exe", ".dll", ".runtimeconfig.json", ".deps.json"):
        yield "记忆之桥" + suffix
        yield "runtime/MemoryBridge.Cabinet" + suffix
    for name in ("Microsoft.Data.Sqlite", "SQLitePCLRaw.batteries_v2",
                 "SQLitePCLRaw.core", "SQLitePCLRaw.provider.e_sqlite3"):
        yield "runtime/" + name + ".dll"
    yield "runtime/runtimes/win-x64/native/e_sqlite3.dll"
    for name in ("bridge.py", "rules.py", "mcp_server.py", "deploy.py", "migrate.py",
                 "entry_client.py", "entry_room.py", "core/__init__.py",
                 "core/secret_patterns.py", "core/language_resources.py",
                 "prompts/credentials.json", "LICENSE-ScopeRecall"):
        yield "sync/" + name
    yield from ("desktop/MemoryBridge.csproj", "CHANGES.md", "LICENSE",
                "notices/ThirdParty.txt", "notices/Apache-2.0.txt")


def digest(path):
    b.valid_file(path)
    if not path.is_file() or path.stat().st_size > 64 * 1024 * 1024:
        raise ValueError("缺少必要组件或文件过大，请重新构建：" + path.name)
    return hashlib.sha256(path.read_bytes()).hexdigest()


def describe(root, summary=""):
    files = {name: digest(root / name) for name in required_files()}
    version = ElementTree.parse(root / "desktop/MemoryBridge.csproj").findtext(".//Version")
    if version != b.ENGINE_VERSION or not re.fullmatch(r"\d{1,3}\.\d{1,3}\.\d{1,3}", version or ""):
        raise ValueError("桌面版和共享引擎版本不匹配。")
    data = dict(version=version, files=files)
    note = extract_summary(root, summary)
    if note:
        data["summary"] = note
    return data


def stage(root, target, files):
    b.valid_file(target)
    if not target.exists():
        # A sibling staging folder makes the final rename atomic on Windows.
        with tempfile.TemporaryDirectory(dir=target.parent, prefix=".mb-build-") as scratch:
            folder = Path(scratch) / "build"
            for name, expected in files.items():
                dest = folder / name
                dest.parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(root / name, dest)
                if digest(dest) != expected:
                    raise ValueError("构建文件已变化，请重试。")
            folder.rename(target)
    if any(digest(target / name) != expected for name, expected in files.items()):
        raise ValueError("相同版本的发布目录已有不同文件，已保留原目录。请更新版本或选择空的工作区。")


def register(summary="", auto_sync=True):
    manifest = describe(ROOT, summary)
    workspace = b.pilot_root()
    if not workspace.is_absolute():
        raise ValueError("MB_PROJECT_ROOT 必须是本机绝对路径。")
    index = workspace / "work/MemoryBridge-release.json"
    b.valid_file(index)
    index.parent.mkdir(parents=True, exist_ok=True)
    version = manifest["version"]
    if index.exists():
        if index.stat().st_size > 65536:
            raise ValueError("现有登记文件过大。")
        previous = json.loads(index.read_text("utf-8-sig"))
        old = previous.get("version", "") if isinstance(previous, dict) else ""
        if not isinstance(old, str) or not re.fullmatch(r"\d{1,3}\.\d{1,3}\.\d{1,3}", old):
            raise ValueError("现有登记格式异常，未覆盖。")
        if b._ver_tuple(old) > b._ver_tuple(version):
            raise ValueError("已有更高版本，保留原登记。")
        if old == version and previous.get("files") != manifest["files"]:
            raise ValueError("同版本清单不同，请核对原登记或提升版本。")
    target = workspace / ("MemoryBridge-" + version)
    stage(ROOT, target, manifest["files"])
    with tempfile.TemporaryDirectory(dir=index.parent, prefix=".mb-index-") as scratch:
        temp = Path(scratch) / index.name
        temp.write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf8")
        os.replace(temp, index)
    print(version, len(manifest["files"]), "files verified")
    if auto_sync and not b.LAB:
        st = b.admin(dict(op="status"))
        state = st.get("auto_sync_state", {}).get("记忆之桥", {})
        status = ("paused" if st["paused"] else "disabled" if not st["auto_sync"]
                  else "synced" if state.get("version") == version else "pending")
        print("auto sync:", status)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--register", required=True, action="store_true")
    cli.add_argument("--summary", default="")
    cli.add_argument("--no-sync", action="store_true", help="Skip immediate shared-store access")
    args = cli.parse_args()
    try:
        register(args.summary, not args.no_sync)
    except (OSError, ValueError, ElementTree.ParseError) as exc:
        raise SystemExit(str(exc))
