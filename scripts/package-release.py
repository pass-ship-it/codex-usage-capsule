"""Create source and full Windows archives using only committed files and three build outputs."""
import hashlib
import json
from pathlib import Path
import subprocess
import zipfile

ROOT = Path(__file__).resolve().parents[1]
DIST = ROOT / "dist"
BUNDLES = ("app.js", "app.css", "capsule/UsageCapsule.exe")


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ROOT)


def pack():
    if git("status", "--porcelain", "--untracked-files=no").strip():
        raise SystemExit("Commit source changes first")
    version = json.loads((ROOT / "package.json").read_text(encoding="utf-8"))["version"]
    plugin = json.loads((ROOT / ".codex-plugin/plugin.json").read_text(encoding="utf-8"))
    if version != plugin["version"]:
        raise SystemExit("Version mismatch")
    prefix = "codex-usage-capsule-" + version
    sources = {}
    for line in git("ls-tree", "-r", "-z", "HEAD").split(b"\0"):
        if not line:
            continue
        meta, raw = line.split(b"\t", 1)
        mode, kind, oid = meta.split()
        name = raw.decode("utf-8")
        parts = set(name.lower().split("/"))
        if (kind != b"blob" or mode not in (b"100644", b"100755")
                or parts.intersection({"data", ".git", "node_modules", "qa", "dist", ".."})
                or any(p.startswith((".env", ".runtime-")) for p in parts)
                or name.lower().endswith((".log", ".jsonl", ".pem", ".key", ".pfx", ".db", ".sqlite", "relay.json"))
                or name in BUNDLES):
            raise SystemExit("Review unexpected path " + name)
        sources[name] = (git("cat-file", "blob", oid.decode()), int(mode, 8))
    compiled = {}
    for name in BUNDLES:
        path = ROOT / name
        if not path.is_file() or path.is_symlink() or path.resolve() != path or not path.stat().st_size:
            raise SystemExit("Missing or invalid build output " + name)
        compiled[name] = (path.read_bytes(), 0o100755 if name.endswith(".exe") else 0o100644)
    if not compiled[BUNDLES[2]][0].startswith(b"MZ"):
        raise SystemExit("Invalid Windows binary")
    DIST.mkdir(exist_ok=True)
    sums = []
    for suffix, files in [("source", sources), ("win-x64", {**sources, **compiled})]:
        archive = DIST / (prefix + "-" + suffix + ".zip")
        with zipfile.ZipFile(archive, "w") as z:
            for name, (content, mode) in sorted(files.items()):
                info = zipfile.ZipInfo(prefix + "/" + name)
                info.create_system = 3
                info.external_attr = mode << 16
                z.writestr(info, content, compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)
        with zipfile.ZipFile(archive) as z:
            if z.testzip() is not None or len(z.namelist()) != len(files):
                raise SystemExit("Invalid output " + archive.name)
        sums.append(hashlib.sha256(archive.read_bytes()).hexdigest() + "  " + archive.name)
    (DIST / "SHA256SUMS.txt").write_bytes(("\n".join(sums) + "\n").encode("ascii"))
    print("\n".join(sums))


if __name__ == "__main__":
    pack()
