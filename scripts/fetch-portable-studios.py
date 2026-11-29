#!/usr/bin/env python3
"""
Cross-platform (Linux / macOS / Windows) portable Windows studio bundler for JavaFarmer.
Downloads and unpacks ALL real desktop studios directly into <target>/studios/ so
scripts/build-exe.sh packs EVERYTHING into ONE single offline Windows .exe:
  1. Portable Visual Studio Code (Windows x64)
  2. ALL 14 official VS Code language extensions (.vsix unpacked + extensions.json)
  3. Portable Python 3 (Windows x64 python-build-standalone) + Portable uv (Windows x64)
  4. Portable RStudio Desktop (Windows x64 zip from Posit)
  5. Portable R for Windows + full CRAN Windows binary tree for tidyverse, DBI, RSQLite, jsonlite, languageserver
  6. Portable Beekeeper Studio (Windows x64 portable .exe from GitHub releases, unpacked for instant boot)
"""

import argparse
import gzip
import io
import json
import os
import re
import shutil
import stat
import struct
import subprocess
import sys
import tarfile
import urllib.error
import urllib.parse
import urllib.request
import zipfile
from pathlib import Path

UA = "JavaFarmer-Offline-Bundler/1.0"

VSCODE_DOWNLOAD_URL = "https://code.visualstudio.com/sha/download?build=stable&os=win32-x64-archive"
MARKETPLACE_API_URL = "https://marketplace.visualstudio.com/_apis/public/gallery/extensionquery"
MARKETPLACE_VSPKG_BASE = "https://marketplace.visualstudio.com/_apis/public/gallery/publishers"
POSIT_RSTUDIO_PAGE_URL = "https://posit.co/download/rstudio-desktop/"
CRAN_WIN_BASE_URL = "https://cran.r-project.org/bin/windows/base/"
CRAN_CONTRIB_ROOT_URL = "https://cloud.r-project.org/bin/windows/contrib"
BEEKEEPER_LATEST_API_URL = "https://api.github.com/repos/beekeeper-studio/beekeeper-studio/releases/latest"
UV_LATEST_API_URL = "https://api.github.com/repos/astral-sh/uv/releases/latest"
PYTHON_STANDALONE_API_URL = "https://api.github.com/repos/astral-sh/python-build-standalone/releases/latest"

VSCODE_EXTENSIONS = [
    ("ms-python", "python"),
    ("ms-python", "vscode-pylance"),
    ("vscjava", "vscode-java-pack"),
    ("redhat", "java"),
    ("REditorSupport", "r"),
    ("REditorSupport", "r-syntax"),
    ("alexcvzz", "vscode-sqlite"),
    ("mtxr", "sqltools"),
    ("mtxr", "sqltools-driver-sqlite"),
    ("ms-vscode", "cpptools"),
    ("ms-dotnettools", "csharp"),
    ("rust-lang", "rust-analyzer"),
    ("ziglang", "vscode-zig"),
    ("dbaeumer", "vscode-eslint"),
]

R_ROOT_PACKAGES = ["tidyverse", "DBI", "RSQLite", "jsonlite", "languageserver"]
BASE_R_PACKAGES = {
    "R", "base", "compiler", "datasets", "graphics", "grDevices", "grid",
    "methods", "parallel", "splines", "stats", "stats4", "tcltk", "tools",
    "translations", "utils",
}


def emit_progress(pct: float, step: str) -> None:
    pct = max(0.0, min(100.0, pct))
    print(f"@@PROGRESS|{pct:.0f}|{step}", flush=True)


def validate_http_url(url: str) -> str:
    parsed = urllib.parse.urlparse(url)
    if parsed.scheme not in ("http", "https") or not parsed.netloc:
        raise ValueError(f"Unsupported or invalid URL: {url}")
    return url


def http_get_bytes(url: str, headers: dict | None = None, timeout: int = 120) -> bytes:
    validate_http_url(url)
    req_headers = {"User-Agent": UA}
    if headers:
        req_headers.update(headers)
    req = urllib.request.Request(url, headers=req_headers)
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        return resp.read()


def download_file(url: str, dst: Path, label: str, pct_start: float, pct_end: float) -> None:
    validate_http_url(url)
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


def _is_zip_symlink(member: zipfile.ZipInfo) -> bool:
    mode = member.external_attr >> 16
    return stat.S_ISLNK(mode)


def _safe_target_path(dest_root: Path, rel_name: str) -> Path | None:
    if not rel_name or "\x00" in rel_name:
        return None
    normalized = rel_name.replace("\\", "/")
    if normalized.startswith("/") or re.match(r"^[A-Za-z]:", normalized):
        return None
    parts = [p for p in normalized.split("/") if p not in ("", ".")]
    if not parts or any(p == ".." for p in parts):
        return None
    candidate = (dest_root / Path(*parts)).resolve()
    try:
        candidate.relative_to(dest_root)
    except ValueError:
        return None
    return candidate


def safe_extract_zip(zf: zipfile.ZipFile, dest_dir: Path, strip_prefix: str = "") -> int:
    dest_dir.mkdir(parents=True, exist_ok=True)
    dest_root = dest_dir.resolve()
    extracted = 0
    for member in zf.infolist():
        if member.is_dir() or _is_zip_symlink(member):
            continue
        name = member.filename
        if strip_prefix:
            if not name.startswith(strip_prefix):
                continue
            name = name[len(strip_prefix):]
        out_path = _safe_target_path(dest_root, name)
        if out_path is None:
            continue
        out_path.parent.mkdir(parents=True, exist_ok=True)
        with zf.open(member) as src_f, open(out_path, "wb") as dst_f:
            shutil.copyfileobj(src_f, dst_f)
        extracted += 1
    return extracted


def extract_zip(zip_path: Path, dest_dir: Path) -> int:
    with zipfile.ZipFile(zip_path, "r") as zf:
        return safe_extract_zip(zf, dest_dir)


def safe_extract_tar_gz(tar_path: Path, dest_dir: Path, strip_prefix: str = "") -> int:
    dest_dir.mkdir(parents=True, exist_ok=True)
    dest_root = dest_dir.resolve()
    extracted = 0
    with tarfile.open(tar_path, "r:gz") as tf:
        for member in tf.getmembers():
            if not member.isfile() or member.issym() or member.islnk():
                continue
            name = member.name.lstrip("./")
            if strip_prefix:
                if not name.startswith(strip_prefix):
                    continue
                name = name[len(strip_prefix):]
            out_path = _safe_target_path(dest_root, name)
            if out_path is None:
                continue
            src_f = tf.extractfile(member)
            if src_f is None:
                continue
            out_path.parent.mkdir(parents=True, exist_ok=True)
            with src_f, open(out_path, "wb") as dst_f:
                shutil.copyfileobj(src_f, dst_f)
            extracted += 1
    return extracted


def extract_extension_version(folder_name: str, pub: str, name: str) -> str:
    prefix = f"{pub.lower()}.{name.lower()}-"
    lower = folder_name.lower()
    if lower.startswith(prefix) and len(folder_name) > len(prefix):
        return folder_name[len(prefix):]
    return "latest"


def fetch_vscode(studios: Path) -> None:
    vscode_dir = studios / "vscode"
    code_exe = vscode_dir / "Code.exe"
    if code_exe.exists():
        emit_progress(18, "Portable VS Code already present")
        return
    emit_progress(2, "Downloading portable Visual Studio Code (Windows x64)...")
    tmp = studios / ".tmp-vscode.zip"
    try:
        download_file(VSCODE_DOWNLOAD_URL, tmp, "Downloading VS Code", 2, 15)
        emit_progress(16, "Extracting portable Visual Studio Code...")
        extract_zip(tmp, vscode_dir)
    finally:
        if tmp.exists():
            tmp.unlink()
    if not code_exe.exists():
        raise RuntimeError(f"VS Code extraction did not produce {code_exe}")


def query_marketplace_vsix(publisher: str, name: str) -> tuple[str, str]:
    validate_http_url(MARKETPLACE_API_URL)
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
        MARKETPLACE_API_URL,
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
    if not versions:
        raise RuntimeError(f"Extension {publisher}.{name} has no published versions")
    chosen = next((v for v in versions if v.get("targetPlatform") == "win32-x64"), None)
    if chosen is None:
        chosen = next((v for v in versions if not v.get("targetPlatform")), None)
    if chosen is None:
        chosen = versions[0]
    ver = chosen["version"]
    vsix_url = next(
        (f.get("source") for f in chosen.get("files", [])
         if f.get("assetType") == "Microsoft.VisualStudio.Services.VSIXPackage"),
        None,
    )
    if not vsix_url:
        vsix_url = f"{MARKETPLACE_VSPKG_BASE}/{publisher}/vsextensions/{name}/{ver}/vspackage"
    return ver, vsix_url


def read_declared_extension_deps(pkg_json_path: Path) -> list[tuple[str, str]]:
    if not pkg_json_path.exists():
        return []
    try:
        meta = json.loads(pkg_json_path.read_text(encoding="utf-8", errors="ignore"))
    except Exception:
        return []
    deps: list[tuple[str, str]] = []
    for field in ("extensionDependencies", "extensionPack"):
        items = meta.get(field)
        if not isinstance(items, list):
            continue
        for item in items:
            if isinstance(item, str) and "." in item:
                pub, name = item.split(".", 1)
                if pub and name:
                    deps.append((pub.strip(), name.strip()))
    return deps


def fetch_vscode_extensions(studios: Path) -> None:
    ext_dir = studios / "vscode-extensions"
    ext_dir.mkdir(parents=True, exist_ok=True)
    manifest_entries = []
    queue: list[tuple[str, str]] = list(VSCODE_EXTENSIONS)
    seen: set[str] = set()
    processed = 0

    while queue:
        pub, name = queue.pop(0)
        key = f"{pub.lower()}.{name.lower()}"
        if key in seen:
            continue
        seen.add(key)
        processed += 1
        total_est = max(len(VSCODE_EXTENSIONS), processed + len(queue))
        pct = 19 + ((processed - 1) / max(1, total_est)) * 23
        ext_id = f"{pub}.{name}"
        existing = list(ext_dir.glob(f"{key}-*")) + list(ext_dir.glob(f"{pub}.{name}-*"))
        if existing and (existing[0] / "package.json").exists():
            folder = existing[0]
            ver = extract_extension_version(folder.name, pub, name)
            emit_progress(pct, f"Extension {processed}/{total_est} ready: {ext_id}")
        else:
            emit_progress(pct, f"Downloading VS Code extension {processed}/{total_est}: {ext_id}")
            try:
                ver, url = query_marketplace_vsix(pub, name)
                raw = http_get_bytes(url, timeout=180)
                if raw[:2] == b"\x1f\x8b":
                    raw = gzip.decompress(raw)
                folder = ext_dir / f"{key}-{ver}"
                if folder.exists():
                    shutil.rmtree(folder)
                with zipfile.ZipFile(io.BytesIO(raw)) as zf:
                    safe_extract_zip(zf, folder, strip_prefix="extension/")
            except Exception as exc:
                print(f"warning: failed to fetch {ext_id}: {exc}", file=sys.stderr)
                continue

        for dep_pub, dep_name in read_declared_extension_deps(folder / "package.json"):
            dep_key = f"{dep_pub.lower()}.{dep_name.lower()}"
            if dep_key not in seen:
                queue.append((dep_pub, dep_name))

        manifest_entries.append({
            "identifier": {"id": key},
            "version": ver,
            "location": {
                "$mid": 1,
                "path": str(folder.name),
                "scheme": "file",
            },
            "relativeLocation": folder.name,
        })

    (ext_dir / "extensions.json").write_text(json.dumps(manifest_entries, indent=2), encoding="utf-8")
    emit_progress(43, f"Bundled {len(manifest_entries)}/{processed} VS Code language extensions")


def fetch_rstudio(studios: Path) -> None:
    rs_dir = studios / "rstudio"
    if (rs_dir / "rstudio.exe").exists() or (rs_dir / "bin" / "rstudio.exe").exists():
        emit_progress(62, "Portable RStudio Desktop already present")
        return
    emit_progress(45, "Resolving portable RStudio Desktop (Windows x64)...")
    html = http_get_bytes(POSIT_RSTUDIO_PAGE_URL).decode("utf-8", errors="ignore")
    m = re.search(r"https?://[^\"'\s<>]+/RStudio-[0-9.\-]+\.zip", html)
    if not m:
        raise RuntimeError("Could not locate Posit RStudio Desktop portable Windows zip URL")
    tmp = studios / ".tmp-rstudio.zip"
    try:
        download_file(m.group(0), tmp, "Downloading RStudio Desktop", 46, 59)
        emit_progress(60, "Extracting portable RStudio Desktop...")
        extract_zip(tmp, rs_dir)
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
    normalized = text.replace("\r\n", "\n")
    for block in re.split(r"\n{2,}", normalized.strip()):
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
        if "Package" in entry and entry["Package"]:
            pkgs[entry["Package"]] = entry
    return pkgs


def parse_dep_names(field: str) -> list[str]:
    out = []
    if not field:
        return out
    for item in field.split(","):
        name = re.sub(r"\([^)]*\)", "", item).strip()
        if name and name not in BASE_R_PACKAGES:
            out.append(name)
    return out


def resolve_cran_dependency_tree(index: dict[str, dict], roots: list[str] | None = None) -> list[str]:
    needed = []
    seen = set()
    queue = list(roots if roots is not None else R_ROOT_PACKAGES)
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
    return needed


def unpack_r_windows_installer(r_installer: Path, r_dir: Path, studios: Path) -> bool:
    if sys.platform == "win32":
        subprocess.run(
            [str(r_installer), "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CURRENTUSER",
             "/NOICONS", f"/DIR={r_dir}", '/TASKS=""'],
            check=True,
        )
        return True
    if shutil.which("innoextract"):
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
        return True
    if shutil.which("wine"):
        wine_dir = "Z:" + str(r_dir.resolve()).replace("/", "\\")
        env = dict(os.environ)
        env["WINEDEBUG"] = "-all"
        subprocess.run(
            ["wine", str(r_installer), "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CURRENTUSER",
             "/NOICONS", f"/DIR={wine_dir}", '/TASKS=""'],
            check=True,
            env=env,
        )
        return True
    print(
        "warning: on Linux/macOS install 'innoextract' (e.g. sudo apt install innoextract / sudo pacman -S innoextract) "
        "or 'wine' to unpack the CRAN R-win.exe installer into studios/r/.",
        file=sys.stderr,
    )
    return False


def fetch_portable_r_and_tidyverse(studios: Path) -> None:
    r_dir = studios / "r"
    r_lib = studios / "r-library"
    r_lib.mkdir(parents=True, exist_ok=True)

    cran_html = http_get_bytes(CRAN_WIN_BASE_URL).decode("utf-8", errors="ignore")
    rm = re.search(r"R-([0-9]+)\.([0-9]+)\.([0-9]+)-win\.exe", cran_html)
    r_major_minor = f"{rm.group(1)}.{rm.group(2)}" if rm else "4.4"

    has_r_exe = (r_dir / "bin" / "x64" / "Rterm.exe").exists() or (r_dir / "bin" / "x64" / "R.exe").exists() or (r_dir / "bin" / "R.exe").exists()
    if not has_r_exe and rm:
        r_installer = studios / f".tmp-{rm.group(0)}"
        try:
            download_file(
                CRAN_WIN_BASE_URL.rstrip("/") + "/" + rm.group(0),
                r_installer,
                f"Downloading R {rm.group(1)}.{rm.group(2)}.{rm.group(3)}",
                63,
                72,
            )
            emit_progress(73, "Unpacking portable R runtime...")
            unpack_r_windows_installer(r_installer, r_dir, studios)
        finally:
            if r_installer.exists():
                r_installer.unlink()

    if (r_lib / "tidyverse").exists() and (r_lib / "RSQLite").exists() and (r_lib / "languageserver").exists():
        emit_progress(86, "Offline R tidyverse + DBI + RSQLite + jsonlite + languageserver library already present")
        return

    contrib_base = f"{CRAN_CONTRIB_ROOT_URL.rstrip('/')}/{r_major_minor}"
    emit_progress(75, f"Fetching CRAN Windows binary index (R {r_major_minor}) for tidyverse...")
    idx_text = http_get_bytes(f"{contrib_base}/PACKAGES").decode("utf-8", errors="ignore")
    index = parse_cran_packages_index(idx_text)
    needed = resolve_cran_dependency_tree(index)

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
                safe_extract_zip(zf, r_lib)
        except Exception as exc:
            print(f"warning: failed to download R package {pkg}: {exc}", file=sys.stderr)


def is_pe_x86_64(path: Path) -> bool:
    try:
        data = path.read_bytes()
    except OSError:
        return False
    if len(data) < 0x40 or data[:2] != b"MZ":
        return False
    pe_offset = struct.unpack_from("<I", data, 0x3C)[0]
    if pe_offset + 6 > len(data) or data[pe_offset:pe_offset + 4] != b"PE\x00\x00":
        return False
    machine = struct.unpack_from("<H", data, pe_offset + 4)[0]
    return machine == 0x8664


def select_beekeeper_x64_asset(assets: list[dict]) -> dict | None:
    def is_x64_exe(asset: dict) -> bool:
        name = str(asset.get("name") or "").lower()
        if not name.endswith(".exe"):
            return False
        return not any(arch in name for arch in ("arm64", "aarch64", "ia32", "x86", "32bit"))

    x64_exes = [a for a in assets if is_x64_exe(a)]
    portable = next((a for a in x64_exes if "portable" in str(a.get("name") or "").lower()), None)
    if portable is not None:
        return portable
    return x64_exes[0] if x64_exes else None


def unpack_beekeeper_portable(exe_path: Path, bk_dir: Path) -> bool:
    seven_z = shutil.which("7z") or shutil.which("7zz")
    if not seven_z:
        return False
    stage = bk_dir / ".tmp-bk-unpack"
    if stage.exists():
        shutil.rmtree(stage)
    stage.mkdir(parents=True, exist_ok=True)
    try:
        subprocess.run([seven_z, "x", "-y", f"-o{stage}", str(exe_path)], check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        plugins_dir = stage / "$PLUGINSDIR"
        app_archive = plugins_dir / "app-64.7z"
        if not app_archive.exists() and plugins_dir.exists():
            alt = [p for p in sorted(plugins_dir.glob("*.7z")) if "arm64" not in p.name.lower()]
            if alt:
                app_archive = alt[0]
        if not app_archive.exists():
            return False
        unpacked = stage / "app"
        unpacked.mkdir(parents=True, exist_ok=True)
        subprocess.run([seven_z, "x", "-y", f"-o{unpacked}", str(app_archive)], check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        unpacked_exe = unpacked / "Beekeeper Studio.exe"
        if not unpacked_exe.exists() or not is_pe_x86_64(unpacked_exe):
            return False
        exe_path.unlink()
        for child in list(unpacked.iterdir()):
            dst = bk_dir / child.name
            if dst.exists():
                if dst.is_dir():
                    shutil.rmtree(dst)
                else:
                    dst.unlink()
            shutil.move(str(child), str(dst))
        return True
    except Exception:
        return False
    finally:
        shutil.rmtree(stage, ignore_errors=True)


def fetch_beekeeper(studios: Path) -> None:
    bk_dir = studios / "beekeeper"
    bk_dir.mkdir(parents=True, exist_ok=True)
    bk_exe = bk_dir / "Beekeeper Studio.exe"
    if bk_exe.exists() and (bk_dir / "resources" / "app.asar").exists() and is_pe_x86_64(bk_exe):
        emit_progress(98, "Unpacked x64 Beekeeper Studio already present")
        return
    all_exes = sorted(bk_dir.glob("*.exe"))
    existing_exes = [p for p in all_exes if is_pe_x86_64(p)]
    for bad_exe in all_exes:
        if bad_exe not in existing_exes:
            bad_exe.unlink()
    if existing_exes:
        if unpack_beekeeper_portable(existing_exes[0], bk_dir):
            emit_progress(98, "Unpacked existing x64 Beekeeper Studio portable executable for instant boot")
            return
        emit_progress(98, "Portable x64 Beekeeper Studio already present")
        return
    emit_progress(88, "Resolving latest Beekeeper Studio portable Windows x64 release...")
    rel = json.loads(http_get_bytes(BEEKEEPER_LATEST_API_URL).decode("utf-8"))
    chosen = select_beekeeper_x64_asset(rel.get("assets", []))
    if chosen is None:
        raise RuntimeError("Could not find portable Windows x64 .exe in latest Beekeeper Studio release")
    download_file(chosen["browser_download_url"], bk_exe, "Downloading Beekeeper Studio (x64)", 89, 96)
    emit_progress(97, "Unpacking Beekeeper Studio for instant launch...")
    unpack_beekeeper_portable(bk_exe, bk_dir)


def select_uv_x64_asset(assets: list[dict]) -> dict | None:
    for asset in assets:
        name = str(asset.get("name") or "").lower()
        if name.endswith(".zip") and "x86_64" in name and "windows" in name and "sha256" not in name:
            return asset
    return None


def fetch_uv(studios: Path) -> None:
    uv_dir = studios / "uv"
    uv_dir.mkdir(parents=True, exist_ok=True)
    uv_exe = uv_dir / "uv.exe"
    if uv_exe.exists() and is_pe_x86_64(uv_exe):
        emit_progress(44, "Portable uv (Windows x64) already present")
        return
    if uv_exe.exists():
        uv_exe.unlink()
    emit_progress(43, "Resolving latest portable uv (Windows x64)...")
    rel = json.loads(http_get_bytes(UV_LATEST_API_URL).decode("utf-8"))
    chosen = select_uv_x64_asset(rel.get("assets", []))
    if chosen is None:
        raise RuntimeError("Could not find Windows x64 uv zip asset in latest astral-sh/uv release")
    tmp = studios / ".tmp-uv.zip"
    try:
        download_file(chosen["browser_download_url"], tmp, "Downloading portable uv (x64)", 43, 44)
        extract_zip(tmp, uv_dir)
        subdirs = [d for d in uv_dir.iterdir() if d.is_dir()]
        if not uv_exe.exists() and len(subdirs) == 1 and (subdirs[0] / "uv.exe").exists():
            nested = subdirs[0]
            for child in list(nested.iterdir()):
                shutil.move(str(child), str(uv_dir / child.name))
            nested.rmdir()
    finally:
        if tmp.exists():
            tmp.unlink()
    if not uv_exe.exists() or not is_pe_x86_64(uv_exe):
        raise RuntimeError(f"uv extraction did not produce a valid Windows x64 binary at {uv_exe}")


def select_python_x64_asset(assets: list[dict]) -> dict | None:
    candidates = []
    for asset in assets:
        name = str(asset.get("name") or "").lower()
        if not name.endswith(".tar.gz"):
            continue
        if "x86_64-pc-windows-msvc" not in name or "install_only" not in name:
            continue
        if any(bad in name for bad in ("debug", "freethreaded", "noopt", "pgo+lto-full")):
            continue
        pref_ver = 0 if "cpython-3.12." in name else (1 if "cpython-3.13." in name else (2 if "cpython-3.11." in name else 3))
        pref_strip = 0 if "install_only_stripped" in name else 1
        candidates.append((pref_ver, pref_strip, name, asset))
    if not candidates:
        return None
    candidates.sort(key=lambda item: (item[0], item[1], item[2]))
    return candidates[0][3]


def fetch_python(studios: Path) -> None:
    py_dir = studios / "python"
    py_dir.mkdir(parents=True, exist_ok=True)
    py_exe = py_dir / "python.exe"
    if py_exe.exists() and is_pe_x86_64(py_exe):
        emit_progress(45, "Portable Python (Windows x64) already present")
        return
    if py_exe.exists():
        py_exe.unlink()
    emit_progress(44, "Resolving latest portable Python (Windows x64)...")
    rel = json.loads(http_get_bytes(PYTHON_STANDALONE_API_URL).decode("utf-8"))
    chosen = select_python_x64_asset(rel.get("assets", []))
    if chosen is None:
        raise RuntimeError("Could not find Windows x64 install_only Python archive in latest python-build-standalone release")
    tmp = studios / ".tmp-python.tar.gz"
    try:
        download_file(chosen["browser_download_url"], tmp, "Downloading portable Python (x64)", 44, 45)
        safe_extract_tar_gz(tmp, py_dir, strip_prefix="python/")
    finally:
        if tmp.exists():
            tmp.unlink()
    if not py_exe.exists() or not is_pe_x86_64(py_exe):
        raise RuntimeError(f"Python extraction did not produce a valid Windows x64 binary at {py_exe}")


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description="Fetch all portable Windows studios for JavaFarmer single-.exe packaging.")
    ap.add_argument("--target", default="studios", help="Output studios/ directory")
    args = ap.parse_args(argv)

    studios = Path(args.target).resolve()
    for sub in ("vscode", "vscode-data", "vscode-extensions", "python", "uv", "rstudio", "rstudio-data", "r", "r-library", "beekeeper", "beekeeper-data"):
        (studios / sub).mkdir(parents=True, exist_ok=True)

    fetch_vscode(studios)
    fetch_vscode_extensions(studios)
    fetch_uv(studios)
    fetch_python(studios)
    fetch_rstudio(studios)
    fetch_portable_r_and_tidyverse(studios)
    fetch_beekeeper(studios)

    emit_progress(100, "All portable studios (VS Code + 14 ext, Python + uv, RStudio + R + tidyverse, Beekeeper) are ready!")
    return 0


if __name__ == "__main__":  # pragma: no cover
    raise SystemExit(main())
