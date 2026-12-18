"""Generate latest.json from verified release artifacts in the same directory."""
import argparse
import hashlib
import json
from pathlib import Path
import runpy
import zipfile


def entry(path, version, code):
    if not version or code <= 0 or not path.stat().st_size:
        raise ValueError(f"Invalid release artifact: {path.name}")
    with path.open("rb") as stream:
        sha = hashlib.file_digest(stream, "sha256").hexdigest()
    return {"version": version, "versionCode": code, "filename": path.name, "sha256": sha, "size": path.stat().st_size}


def desktop_entry(dist):
    root = Path(__file__).resolve().parents[1]
    # Read the version of the service actually embedded by the desktop build.
    with zipfile.ZipFile(root / "desktop/internal/embedded/assets/avm-server.zip") as z:
        source = z.read("app/__init__.py")
    init = root / "services/avm/app/__init__.py"
    if source != init.read_bytes():
        raise ValueError("AVM version changed since desktop build")
    avm = runpy.run_path(str(init))
    return entry(dist / "ABPlayer-Desktop.exe", avm["__version__"], avm["__version_code__"])


def generate(dist, version, code, *, include_pico=False, skip_desktop=False):
    manifest = {"apk": entry(dist / "ABPlayer-Release.apk", version, code)}
    # Only advertise a PICO build explicitly verified for this version.
    if include_pico:
        manifest["pico"] = entry(dist / "ABPlayer-PICO.apk", version, code)
    if not skip_desktop:
        manifest["avm"] = desktop_entry(dist)
    part = dist / "latest.json.part"
    part.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    part.replace(dist / "latest.json")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--dist", type=Path, required=True)
    parser.add_argument("--version", required=True)
    parser.add_argument("--code", type=int, required=True)
    parser.add_argument("--include-pico", action="store_true", help="Include the matching PICO APK for manual updates")
    parser.add_argument("--skip-desktop", action="store_true", help="Omit the desktop entry for an APK-only release")
    args = parser.parse_args()
    generate(args.dist, args.version, args.code, include_pico=args.include_pico, skip_desktop=args.skip_desktop)
