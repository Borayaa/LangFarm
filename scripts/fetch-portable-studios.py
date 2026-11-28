#!/usr/bin/env python3
"""
Cross-platform (Linux / macOS / Windows) portable Windows studio bundler for JavaFarmer.
Downloads and unpacks ALL real desktop studios directly into <target>/studios/ so
scripts/build-exe.sh packs EVERYTHING into ONE single offline Windows .exe:
  1. Portable Visual Studio Code (Windows x64)
  2. ALL 13 official VS Code language extensions (.vsix unpacked + extensions.json)
  3. Portable RStudio Desktop (Windows x64 zip from Posit)
  4. Portable R for Windows + full CRAN Windows binary tree for tidyverse, DBI, RSQLite, jsonlite
  5. Portable Beekeeper Studio (Windows x64 portable .exe from GitHub releases)
"""

import argparse
import gzip
import io
import json
import os
import re
import shutil
import subprocess
import sys
import urllib.error
import urllib.request
import zipfile
from pathlib import Path

UA = "JavaFarmer-Offline-Bundler/1.0"

VSCODE_EXTENSIONS = [
    ("ms-python", "python"),
    ("ms-python", "vscode-pylance"),
    ("vscjava", "vscode-java-pack"),
    ("redhat", "java"),
    ("REditorSupport", "r"),
    ("alexcvzz", "vscode-sqlite"),
    ("mtxr", "sqltools"),
    ("mtxr", "sqltools-driver-sqlite"),
    ("ms-vscode", "cpptools"),
    ("ms-dotnettools", "csharp"),
    ("rust-lang", "rust-analyzer"),
    ("ziglang", "vscode-zig"),
    ("dbaeumer", "vscode-eslint"),
]

R_ROOT_PACKAGES = ["tidyverse", "DBI", "RSQLite", "jsonlite"]
BASE_R_PACKAGES = {
    "R", "base", "compiler", "datasets", "graphics", "grDevices", "grid",
    "methods", "parallel", "splines", "stats", "stats4", "tcltk", "tools",
    "translations", "utils",
}


def emit_progress(pct: float, step: str) -> None:
    pct = max(0.0, min(100.0, pct))
    print(f"@@PROGRESS|{pct:.0f}|{step}", flush=True)


def http_get_bytes(url: str, headers: dict | None = None, timeout: int = 120) -> bytes:
    req_headers = {"User-Agent": UA}
    if headers:
        req_headers.update(headers)
    req = urllib.request.Request(url, headers=req_headers)
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        return resp.read()


def download_file(url: str, dst: Path, label: str, pct_start: float, pct_end: float) -> None:
    dst.parent.mkdir(parents=True, exist_ok=True)
    req = urllib.request.Request(url, headers={"User-Agent": UA})
    with urllib.request.urlopen(req, timeout=300) as resp:
        total = int(resp.headers.get("Content-Length") or 0)
        done = 0
        last_pct = -1
        with open(dst, "wb") as out:
            while True:
                chunk = resp.read(1024 * 256)
                if not chunk:
                    break
                out.write(chunk)
                done += len(chunk)
                if total > 0:
                    frac = done / total
                    cur = pct_start + frac * (pct_end - pct_start)
                    if int(cur) != last_pct:
                        last_pct = int(cur)
                        emit_progress(cur, f"{label} ({done / 1e6:.1f}/{total / 1e6:.1f} MB)")


def extract_zip(zip_path: Path, dest_dir: Path) -> None:
    dest_dir.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(zip_path, "r") as zf:
        zf.extractall(dest_dir)


def fetch_vscode(studios: Path) -> None:
    vscode_dir = studios / "vscode"
    code_exe = vscode_dir / "Code.exe"
    if code_exe.exists():
        emit_progress(18, "Portable VS Code already present")
        return
    emit_progress(2, "Downloading portable Visual Studio Code (Windows x64)...")
    tmp = studios / ".tmp-vscode.zip"
    try:
        download_file(
            "https://code.visualstudio.com/sha/download?build=stable&os=win32-x64-archive",
            tmp,
            "Downloading VS Code",
            2,
            15,
        )
        emit_progress(16, "Extracting portable Visual Studio Code...")
        extract_zip(tmp, vscode_dir)
    finally:
        if tmp.exists():
            tmp.unlink()
    if not code_exe.exists():
        raise RuntimeError(f"VS Code extraction did not produce {code_exe}")


def query_marketplace_vsix(publisher: str, name: str) -> tuple[str, str]:
    api_url = "https://marketplace.visualstudio.com/_apis/public/gallery/extensionquery"
    payload = json.dumps({
        "filters": [{
            "criteria": [{"filterType": 7, "value": f"{publisher}.{name}"}],
            "pageNumber": 1,
            "pageSize": 1,
        }],
        "assetTypes": [],
        "flags": 0x1 | 0x2 | 0x10 | 0x200,
    }).encode("utf-8")
    req = urllib.request.Request(
        api_url,
        data=payload,
        headers={
            "User-Agent": UA,
            "Content-Type": "application/json",
            "Accept": "application/json;api-version=3.0-preview.1",
        },
        method="POST",
    )
    with urllib.request.urlopen(req, timeout=60) as resp:
        data = json.loads(resp.read().decode("utf-8"))
    exts = data.get("results", [{}])[0].get("extensions", [])
    if not exts:
        raise RuntimeError(f"Extension {publisher}.{name} not found in VS Code Marketplace")
    versions = exts[0].get("versions", [])
    # Prefer win32-x64 target build if available, else universal build
    chosen = None
    for v in versions:
        tp = v.get("targetPlatform")
        if tp == "win32-x64":
            chosen = v
            break
    if chosen is None:
        for v in versions:
            if not v.get("targetPlatform"):
                chosen = v
                break
    if chosen is None:
        chosen = versions[0]
    ver = chosen["version"]
    vsix_url = None
    for f in chosen.get("files", []):
        if f.get("assetType") == "Microsoft.VisualStudio.Services.VSIXPackage":
            vsix_url = f.get("source")
            break
    if not vsix_url:
        vsix_url = (
            f"https://marketplace.visualstudio.com/_apis/public/gallery/publishers/"
            f"{publisher}/vsextensions/{name}/{ver}/vspackage"
        )
    return ver, vsix_url


def fetch_vscode_extensions(studios: Path) -> None:
    ext_dir = studios / "vscode-extensions"
    ext_dir.mkdir(parents=True, exist_ok=True)
    manifest_entries = []
    total = len(VSCODE_EXTENSIONS)

    for idx, (pub, name) in enumerate(VSCODE_EXTENSIONS):
        pct = 19 + (idx / total) * 23
        ext_id = f"{pub}.{name}"
        existing = list(ext_dir.glob(f"{pub.lower()}.{name.lower()}-*")) + list(ext_dir.glob(f"{pub}.{name}-*"))
        if existing and (existing[0] / "package.json").exists():
            folder = existing[0]
            ver = folder.name.split("-", 1)[-1] if "-" in folder.name else "latest"
            emit_progress(pct, f"Extension {idx + 1}/{total} ready: {ext_id}")
        else:
            emit_progress(pct, f"Downloading VS Code extension {idx + 1}/{total}: {ext_id}")
            try:
                ver, url = query_marketplace_vsix(pub, name)
                raw = http_get_bytes(url, timeout=180)
                if raw[:2] == b"\x1f\x8b":
                    raw = gzip.decompress(raw)
                folder = ext_dir / f"{pub.lower()}.{name.lower()}-{ver}"
                if folder.exists():
                    shutil.rmtree(folder)
                folder.mkdir(parents=True, exist_ok=True)
                with zipfile.ZipFile(io.BytesIO(raw)) as zf:
                    for member in zf.infolist():
                        if not member.filename.startswith("extension/") or member.is_dir():
                            continue
                        rel = member.filename[len("extension/"):]
                        if not rel or ".." in Path(rel).parts:
                            continue
                        out_path = folder / rel
                        out_path.parent.mkdir(parents=True, exist_ok=True)
                        with zf.open(member) as src_f, open(out_path, "wb") as dst_f:
                            shutil.copyfileobj(src_f, dst_f)
            except Exception as exc:
                print(f"warning: failed to fetch {ext_id}: {exc}", file=sys.stderr)
                continue

        manifest_entries.append({
            "identifier": {"id": f"{pub.lower()}.{name.lower()}"},
            "version": ver,
            "location": {
                "$mid": 1,
                "path": str(folder.name),
                "scheme": "file",
            },
            "relativeLocation": folder.name,
        })

    (ext_dir / "extensions.json").write_text(json.dumps(manifest_entries, indent=2), encoding="utf-8")
    emit_progress(43, f"Bundled {len(manifest_entries)}/{total} VS Code language extensions")


def fetch_rstudio(studios: Path) -> None:
    rs_dir = studios / "rstudio"
    if (rs_dir / "rstudio.exe").exists() or (rs_dir / "bin" / "rstudio.exe").exists():
        emit_progress(62, "Portable RStudio Desktop already present")
        return
    emit_progress(45, "Resolving portable RStudio Desktop (Windows x64)...")
    html = http_get_bytes("https://posit.co/download/rstudio-desktop/").decode("utf-8", errors="ignore")
    m = re.search(r"https://download1\.rstudio\.org/electron/windows/RStudio-[0-9.\-]+\.zip", html)
    if not m:
        raise RuntimeError("Could not locate Posit RStudio Desktop portable Windows zip URL")
    tmp = studios / ".tmp-rstudio.zip"
    try:
        download_file(m.group(0), tmp, "Downloading RStudio Desktop", 46, 59)
        emit_progress(60, "Extracting portable RStudio Desktop...")
        extract_zip(tmp, rs_dir)
        # Flatten nested single folder if present
        subdirs = [d for d in rs_dir.iterdir() if d.is_dir()]
        if len(subdirs) == 1 and ((subdirs[0] / "rstudio.exe").exists() or (subdirs[0] / "bin" / "rstudio.exe").exists()):
            nested = subdirs[0]
            for child in list(nested.iterdir()):
                shutil.move(str(child), str(rs_dir / child.name))
            nested.rmdir()
    finally:
        if tmp.exists():
            tmp.unlink()


def parse_cran_packages_index(text: str) -> dict[str, dict]:
    pkgs = {}
    for block in text.strip().split("\n\n"):
        entry = {}
        cur_key = None
        for line in block.splitlines():
            if not line.strip():
                continue
            if line[0].isspace() and cur_key:
                entry[cur_key] += " " + line.strip()
            elif ":" in line:
                k, v = line.split(":", 1)
                cur_key = k.strip()
                entry[cur_key] = v.strip()
        if "Package" in entry:
            pkgs[entry["Package"]] = entry
    return pkgs


def parse_dep_names(field: str) -> list[str]:
    out = []
    for item in field.split(","):
        name = re.sub(r"\(.*?\)", "", item).strip()
        if name and name not in BASE_R_PACKAGES:
            out.append(name)
    return out


def fetch_portable_r_and_tidyverse(studios: Path) -> None:
    r_dir = studios / "r"
    r_lib = studios / "r-library"
    r_lib.mkdir(parents=True, exist_ok=True)

    # 1. Resolve latest R version on CRAN Windows
    cran_base = "https://cran.r-project.org/bin/windows/base/"
    cran_html = http_get_bytes(cran_base).decode("utf-8", errors="ignore")
    rm = re.search(r"R-([0-9]+)\.([0-9]+)\.([0-9]+)-win\.exe", cran_html)
    r_major_minor = f"{rm.group(1)}.{rm.group(2)}" if rm else "4.4"

    has_r_exe = (r_dir / "bin" / "x64" / "R.exe").exists() or (r_dir / "bin" / "R.exe").exists()
    if not has_r_exe and rm:
        r_installer = studios / f".tmp-{rm.group(0)}"
        try:
            download_file(cran_base + rm.group(0), r_installer, f"Downloading R {rm.group(1)}.{rm.group(2)}.{rm.group(3)}", 63, 72)
            emit_progress(73, "Unpacking portable R runtime...")
            if os.name == "nt":
                subprocess.run(
                    [str(r_installer), "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CURRENTUSER",
                     "/NOICONS", f"/DIR={r_dir}", '/TASKS=""'],
                    check=True,
                )
            elif shutil.which("innoextract"):
                extract_tmp = studios / ".tmp-r-extract"
                if extract_tmp.exists():
                    shutil.rmtree(extract_tmp)
                extract_tmp.mkdir(parents=True, exist_ok=True)
                subprocess.run(["innoextract", "-s", "-d", str(extract_tmp), str(r_installer)], check=True)
                app_dir = extract_tmp / "app"
                if app_dir.exists():
                    if r_dir.exists():
                        shutil.rmtree(r_dir)
                    shutil.move(str(app_dir), str(r_dir))
                shutil.rmtree(extract_tmp, ignore_errors=True)
            else:
                print(
                    "warning: on Linux/macOS install 'innoextract' (or run scripts/build-offline-exe.ps1 on Windows) "
                    "to unpack the CRAN R-win.exe installer into studios/r/.",
                    file=sys.stderr,
                )
        finally:
            if r_installer.exists():
                r_installer.unlink()

    # 2. Download & unpack Windows binary CRAN packages for tidyverse + DBI + RSQLite + jsonlite + full dependencies
    if (r_lib / "tidyverse").exists() and (r_lib / "RSQLite").exists():
        emit_progress(86, "Offline R tidyverse + DBI + RSQLite + jsonlite library already present")
        return

    contrib_base = f"https://cloud.r-project.org/bin/windows/contrib/{r_major_minor}"
    emit_progress(75, f"Fetching CRAN Windows binary index (R {r_major_minor}) for tidyverse...")
    idx_text = http_get_bytes(f"{contrib_base}/PACKAGES").decode("utf-8", errors="ignore")
    index = parse_cran_packages_index(idx_text)

    needed = []
    seen = set()
    queue = list(R_ROOT_PACKAGES)
    while queue:
        pkg = queue.pop(0)
        if pkg in seen or pkg in BASE_R_PACKAGES or pkg not in index:
            continue
        seen.add(pkg)
        needed.append(pkg)
        meta = index[pkg]
        for field in ("Depends", "Imports", "LinkingTo"):
            for dep in parse_dep_names(meta.get(field, "")):
                if dep not in seen:
                    queue.append(dep)

    for i, pkg in enumerate(needed):
        if (r_lib / pkg).exists():
            continue
        ver = index[pkg]["Version"]
        pct = 76 + (i / max(1, len(needed))) * 11
        emit_progress(pct, f"Bundling R package {i + 1}/{len(needed)}: {pkg} {ver}")
        pkg_url = f"{contrib_base}/{pkg}_{ver}.zip"
        try:
            raw = http_get_bytes(pkg_url, timeout=120)
            with zipfile.ZipFile(io.BytesIO(raw)) as zf:
                zf.extractall(r_lib)
        except Exception as exc:
            print(f"warning: failed to download R package {pkg}: {exc}", file=sys.stderr)


def fetch_beekeeper(studios: Path) -> None:
    bk_dir = studios / "beekeeper"
    bk_dir.mkdir(parents=True, exist_ok=True)
    if any(bk_dir.glob("*.exe")):
        emit_progress(98, "Portable Beekeeper Studio already present")
        return
    emit_progress(88, "Resolving latest Beekeeper Studio portable Windows release...")
    rel = json.loads(
        http_get_bytes("https://api.github.com/repos/beekeeper-studio/beekeeper-studio/releases/latest").decode("utf-8")
    )
    assets = rel.get("assets", [])
    chosen = next((a for a in assets if re.search(r"portable.*\.exe$", a["name"], re.I)), None)
    if chosen is None:
        chosen = next((a for a in assets if a["name"].lower().endswith(".exe")), None)
    if chosen is None:
        raise RuntimeError("Could not find portable Windows .exe in latest Beekeeper Studio release")
    target = bk_dir / "Beekeeper Studio.exe"
    download_file(chosen["browser_download_url"], target, "Downloading Beekeeper Studio", 89, 98)


def main() -> int:
    ap = argparse.ArgumentParser(description="Fetch all portable Windows studios for JavaFarmer single-.exe packaging.")
    ap.add_argument("--target", default="studios", help="Output studios/ directory")
    args = ap.parse_args()

    studios = Path(args.target).resolve()
    for sub in ("vscode", "vscode-data", "vscode-extensions", "rstudio", "rstudio-data", "r", "r-library", "beekeeper", "beekeeper-data"):
        (studios / sub).mkdir(parents=True, exist_ok=True)

    fetch_vscode(studios)
    fetch_vscode_extensions(studios)
    fetch_rstudio(studios)
    fetch_portable_r_and_tidyverse(studios)
    fetch_beekeeper(studios)

    emit_progress(100, "All portable studios (VS Code + 13 ext, RStudio + R + tidyverse, Beekeeper) are ready!")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
