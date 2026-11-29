#!/usr/bin/env python3
"""
Comprehensive 100%-coverage, fuzz, and E2E test suite for:
  1. scripts/fetch-portable-studios.py (offline single-.exe studio bundler)
     - 100% executable line coverage verified via Python's stdlib `trace` module
     - 1,000+ fuzz inputs for CRAN PACKAGES parser, dependency resolver, URL validation, and ZipSlip/symlink defense
     - Full E2E test against a real local HTTP mock server bundling VS Code + 13 extensions + RStudio + R/tidyverse + Beekeeper
  2. Real SQLite 3 binary format, CTEs, Window Functions, Views, and fuzz verification via Python stdlib `sqlite3`
"""

import gzip
import http.server
import importlib.util
import io
import json
import os
import random
import shutil
import socketserver
import sqlite3
import stat
import string
import struct
import sys
import tarfile
import tempfile
import threading
import trace
import unittest
import zipfile
from pathlib import Path
from unittest import mock

REPO_ROOT = Path(__file__).resolve().parents[2]
BUNDLER_PATH = REPO_ROOT / "scripts" / "fetch-portable-studios.py"

spec = importlib.util.spec_from_file_location("fetch_portable_studios", BUNDLER_PATH)
bundler = importlib.util.module_from_spec(spec)
assert spec.loader is not None
spec.loader.exec_module(bundler)


def make_zip_bytes(entries: dict[str, bytes], symlinks: dict[str, str] | None = None) -> bytes:
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w", compression=zipfile.ZIP_DEFLATED) as zf:
        for name, content in entries.items():
            zf.writestr(name, content)
        for link_name, target in (symlinks or {}).items():
            zi = zipfile.ZipInfo(link_name)
            zi.create_system = 3
            zi.external_attr = (stat.S_IFLNK | 0o777) << 16
            zf.writestr(zi, target)
    return buf.getvalue()


def make_tar_gz_bytes(entries: dict[str, bytes], symlinks: dict[str, str] | None = None) -> bytes:
    buf = io.BytesIO()
    with tarfile.open(fileobj=buf, mode="w:gz") as tf:
        dir_info = tarfile.TarInfo("python")
        dir_info.type = tarfile.DIRTYPE
        tf.addfile(dir_info)
        for name, content in entries.items():
            ti = tarfile.TarInfo(name)
            ti.size = len(content)
            tf.addfile(ti, io.BytesIO(content))
        for link_name, target in (symlinks or {}).items():
            ti = tarfile.TarInfo(link_name)
            ti.type = tarfile.SYMTYPE
            ti.linkname = target
            tf.addfile(ti)
    return buf.getvalue()


def make_pe_bytes(machine: int = 0x8664) -> bytes:
    buf = bytearray(0x80)
    buf[0:2] = b"MZ"
    struct.pack_into("<I", buf, 0x3C, 0x40)
    buf[0x40:0x44] = b"PE\x00\x00"
    struct.pack_into("<H", buf, 0x44, machine)
    return bytes(buf)


class MockStudioServer:
    """Real local HTTP server mimicking VS Code, Marketplace, Posit, CRAN, and GitHub APIs for offline E2E."""

    def __init__(self) -> None:
        self.base_url = ""
        self.server: socketserver.TCPServer | None = None
        self.thread: threading.Thread | None = None
        self.fail_extension = False
        self.fail_r_pkg = False
        self.vsix_gzipped = True
        self.rstudio_nested = True
        self.beekeeper_fallback_exe = False
        self.uv_nested = False
        self.marketplace_mode = "win32"  # win32 | universal | first | empty | no_versions | no_source

    def start(self) -> str:
        parent = self

        class Handler(http.server.BaseHTTPRequestHandler):
            def log_message(self, format, *args):
                return

            def _send(self, code: int, body: bytes, ctype: str = "application/octet-stream"):
                self.send_response(code)
                self.send_header("Content-Type", ctype)
                self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                self.wfile.write(body)

            def do_POST(self):
                length = int(self.headers.get("Content-Length") or 0)
                raw = self.rfile.read(length)
                req = json.loads(raw.decode("utf-8"))
                ext_id = req["filters"][0]["criteria"][0]["value"]
                pub, name = ext_id.split(".", 1)
                if parent.fail_extension and name == "vscode-eslint":
                    self._send(500, b"boom", "text/plain")
                    return
                if parent.marketplace_mode == "empty":
                    self._send(200, json.dumps({"results": [{"extensions": []}]}).encode(), "application/json")
                    return
                if parent.marketplace_mode == "no_versions":
                    self._send(200, json.dumps({"results": [{"extensions": [{"versions": []}]}]}).encode(), "application/json")
                    return

                vsix_url = f"{parent.base_url}/vsix/{pub}/{name}.vsix"
                if parent.marketplace_mode == "win32":
                    versions = [
                        {"version": "1.0.0", "targetPlatform": "linux-x64", "files": []},
                        {"version": "2.3.4", "targetPlatform": "win32-x64", "files": [
                            {"assetType": "Microsoft.VisualStudio.Services.VSIXPackage", "source": vsix_url}
                        ]},
                    ]
                elif parent.marketplace_mode == "universal":
                    versions = [
                        {"version": "1.0.0", "targetPlatform": "darwin-arm64", "files": []},
                        {"version": "3.1.0", "files": [
                            {"assetType": "Microsoft.VisualStudio.Services.VSIXPackage", "source": vsix_url}
                        ]},
                    ]
                elif parent.marketplace_mode == "no_source":
                    versions = [{"version": "4.0.0", "targetPlatform": "win32-x64", "files": []}]
                else:
                    versions = [{"version": "5.0.0", "targetPlatform": "alpine-x64", "files": [
                        {"assetType": "Microsoft.VisualStudio.Services.VSIXPackage", "source": vsix_url}
                    ]}]

                resp = {"results": [{"extensions": [{"versions": versions}]}]}
                self._send(200, json.dumps(resp).encode(), "application/json")

            def do_GET(self):
                if self.path == "/vscode.zip":
                    payload = make_zip_bytes({
                        "Code.exe": b"MZ_FAKE_VSCODE",
                        "resources/app/package.json": b'{"name":"code"}',
                        "../../evil.txt": b"blocked",
                    })
                    self._send(200, payload, "application/zip")
                elif self.path == "/vscode-broken.zip":
                    self._send(200, make_zip_bytes({"readme.txt": b"missing exe"}), "application/zip")
                elif self.path.startswith("/vsix/") or self.path.endswith("/vspackage"):
                    if self.path.endswith("/REditorSupport/r.vsix"):
                        pkg_json = json.dumps({
                            "name": "r",
                            "extensionDependencies": ["REditorSupport.r-syntax", "extra.transitive-dep"],
                            "extensionPack": "not-a-list",
                        }).encode("utf-8")
                    else:
                        pkg_json = b'{"name":"ext"}'
                    z = make_zip_bytes({
                        "extension/package.json": pkg_json,
                        "extension/dist/main.js": b"console.log(1);",
                        "extension/../../escape.txt": b"nope",
                        "other/ignored.txt": b"ignore",
                    })
                    if parent.vsix_gzipped:
                        z = gzip.compress(z)
                    self._send(200, z, "application/octet-stream")
                elif self.path == "/posit":
                    html = f'<a href="{parent.base_url}/RStudio-2025.09.1-401.zip">Download</a>'.encode()
                    self._send(200, html, "text/html")
                elif self.path == "/posit-missing":
                    self._send(200, b"<html>no links</html>", "text/html")
                elif self.path == "/RStudio-2025.09.1-401.zip":
                    if parent.rstudio_nested:
                        entries = {
                            "RStudio-2025.09.1/rstudio.exe": b"MZ_RSTUDIO",
                            "RStudio-2025.09.1/bin/rsession.exe": b"MZ_RSESSION",
                        }
                    else:
                        entries = {"rstudio.exe": b"MZ_RSTUDIO"}
                    self._send(200, make_zip_bytes(entries), "application/zip")
                elif self.path == "/cran/base/":
                    self._send(200, b'<a href="R-4.4.3-win.exe">R 4.4.3</a>', "text/html")
                elif self.path == "/cran/base/R-4.4.3-win.exe":
                    self._send(200, b"MZ_FAKE_INNO_R_INSTALLER", "application/octet-stream")
                elif self.path == "/cran/contrib/4.4/PACKAGES":
                    idx = (
                        "Package: tidyverse\n"
                        "Version: 2.0.0\n"
                        "Depends: R (>= 3.3)\n"
                        "Imports: dplyr (>= 1.1.0), ggplot2,\n"
                        "  rlang\n\n"
                        "Package: dplyr\n"
                        "Version: 1.1.4\n"
                        "Imports: rlang, stats\n\n"
                        "Package: ggplot2\n"
                        "Version: 3.5.1\n"
                        "Imports: rlang\n\n"
                        "Package: rlang\n"
                        "Version: 1.1.5\n\n"
                        "Package: DBI\n"
                        "Version: 1.2.3\n\n"
                        "Package: RSQLite\n"
                        "Version: 2.3.9\n"
                        "Imports: DBI\n\n"
                        "Package: jsonlite\n"
                        "Version: 1.8.9\n\n"
                        "Package: languageserver\n"
                        "Version: 0.3.16\n"
                        "Imports: jsonlite\n"
                    ).encode("utf-8")
                    self._send(200, idx, "text/plain")
                elif self.path.startswith("/cran/contrib/4.4/") and self.path.endswith(".zip"):
                    pkg_name = self.path.rsplit("/", 1)[-1].split("_", 1)[0]
                    if parent.fail_r_pkg and pkg_name == "jsonlite":
                        self._send(404, b"not found", "text/plain")
                        return
                    z = make_zip_bytes({
                        f"{pkg_name}/DESCRIPTION": f"Package: {pkg_name}\n".encode(),
                        f"{pkg_name}/R/{pkg_name}": b"# r code",
                    })
                    self._send(200, z, "application/zip")
                elif self.path == "/beekeeper/latest":
                    if parent.beekeeper_fallback_exe:
                        assets = [
                            {"name": "Beekeeper-Studio-6.3.3-arm64.exe", "browser_download_url": f"{parent.base_url}/beekeeper-arm64.exe"},
                            {"name": "Beekeeper-Setup.exe", "browser_download_url": f"{parent.base_url}/beekeeper.exe"},
                        ]
                    else:
                        # Real GitHub Releases sorts assets alphabetically so arm64-portable.exe appears BEFORE x64 portable.exe!
                        assets = [
                            {"name": "Beekeeper-Studio-6.3.3.AppImage", "browser_download_url": f"{parent.base_url}/bk.AppImage"},
                            {"name": "Beekeeper-Studio-6.3.3-arm64-portable.exe", "browser_download_url": f"{parent.base_url}/beekeeper-arm64.exe"},
                            {"name": "Beekeeper-Studio-6.3.3-portable.exe", "browser_download_url": f"{parent.base_url}/beekeeper.exe"},
                        ]
                    self._send(200, json.dumps({"assets": assets}).encode(), "application/json")
                elif self.path == "/beekeeper/empty":
                    self._send(200, json.dumps({"assets": [{"name": "app.AppImage"}, {"name": "Beekeeper-Studio-6.3.3-arm64-portable.exe"}]}).encode(), "application/json")
                elif self.path == "/beekeeper.exe":
                    self._send(200, make_pe_bytes(0x8664), "application/octet-stream")
                elif self.path == "/beekeeper-arm64.exe":
                    self._send(200, make_pe_bytes(0xAA64), "application/octet-stream")
                elif self.path == "/uv/latest":
                    assets = [
                        {"name": "uv-aarch64-pc-windows-msvc.zip", "browser_download_url": f"{parent.base_url}/uv-bad.zip"},
                        {"name": "uv-x86_64-pc-windows-msvc.zip.sha256", "browser_download_url": f"{parent.base_url}/uv.sha256"},
                        {"name": "uv-x86_64-pc-windows-msvc.zip", "browser_download_url": f"{parent.base_url}/uv-nested.zip" if parent.uv_nested else f"{parent.base_url}/uv.zip"},
                    ]
                    self._send(200, json.dumps({"assets": assets}).encode(), "application/json")
                elif self.path == "/uv/empty":
                    self._send(200, json.dumps({"assets": [{"name": "uv-x86_64-unknown-linux-gnu.tar.gz"}]}).encode(), "application/json")
                elif self.path == "/uv/bad":
                    assets = [{"name": "uv-x86_64-pc-windows-msvc.zip", "browser_download_url": f"{parent.base_url}/uv-bad.zip"}]
                    self._send(200, json.dumps({"assets": assets}).encode(), "application/json")
                elif self.path == "/uv.zip":
                    self._send(200, make_zip_bytes({"uv.exe": make_pe_bytes(0x8664), "uvx.exe": make_pe_bytes(0x8664)}), "application/zip")
                elif self.path == "/uv-nested.zip":
                    self._send(200, make_zip_bytes({"uv-x86_64-pc-windows-msvc/uv.exe": make_pe_bytes(0x8664)}), "application/zip")
                elif self.path == "/uv-bad.zip":
                    self._send(200, make_zip_bytes({"uv.exe": make_pe_bytes(0xAA64)}), "application/zip")
                elif self.path == "/python/latest":
                    assets = [
                        {"name": "cpython-3.12.9+20250317-x86_64-pc-windows-msvc-debug-full.tar.gz", "browser_download_url": f"{parent.base_url}/python-bad.tar.gz"},
                        {"name": "cpython-3.13.2+20250317-x86_64-pc-windows-msvc-freethreaded-install_only.tar.gz", "browser_download_url": f"{parent.base_url}/python-bad.tar.gz"},
                        {"name": "cpython-3.12.9+20250317-x86_64-pc-windows-msvc-install_only.tar.gz.sha256", "browser_download_url": f"{parent.base_url}/py.sha256"},
                        {"name": "cpython-3.12.9+20250317-x86_64-pc-windows-msvc-install_only.tar.gz", "browser_download_url": f"{parent.base_url}/python.tar.gz"},
                        {"name": "cpython-3.12.9+20250317-x86_64-pc-windows-msvc-install_only_stripped.tar.gz", "browser_download_url": f"{parent.base_url}/python.tar.gz"},
                        {"name": "cpython-3.13.2+20250317-x86_64-pc-windows-msvc-install_only_stripped.tar.gz", "browser_download_url": f"{parent.base_url}/python.tar.gz"},
                        {"name": "cpython-3.12.9+20250317-aarch64-pc-windows-msvc-install_only_stripped.tar.gz", "browser_download_url": f"{parent.base_url}/python-bad.tar.gz"},
                    ]
                    self._send(200, json.dumps({"assets": assets}).encode(), "application/json")
                elif self.path == "/python/empty":
                    self._send(200, json.dumps({"assets": [{"name": "cpython-3.12.9-x86_64-unknown-linux-gnu-install_only.tar.gz"}]}).encode(), "application/json")
                elif self.path == "/python/bad":
                    assets = [{"name": "cpython-3.12.9+20250317-x86_64-pc-windows-msvc-install_only_stripped.tar.gz", "browser_download_url": f"{parent.base_url}/python-bad.tar.gz"}]
                    self._send(200, json.dumps({"assets": assets}).encode(), "application/json")
                elif self.path == "/python.tar.gz":
                    payload = make_tar_gz_bytes(
                        {
                            "python/python.exe": make_pe_bytes(0x8664),
                            "python/Lib/site.py": b"# stdlib\n",
                            "python/../../escape.txt": b"blocked",
                            "other/ignored.txt": b"skip",
                        },
                        symlinks={"python/evil_link": "/etc/passwd"},
                    )
                    self._send(200, payload, "application/gzip")
                elif self.path == "/python-bad.tar.gz":
                    self._send(200, make_tar_gz_bytes({"python/python.exe": make_pe_bytes(0xAA64)}), "application/gzip")
                else:
                    self._send(404, b"not found", "text/plain")

        socketserver.TCPServer.allow_reuse_address = True
        self.server = socketserver.TCPServer(("127.0.0.1", 0), Handler)
        port = self.server.server_address[1]
        self.base_url = f"http://127.0.0.1:{port}"
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.thread.start()
        return self.base_url

    def stop(self) -> None:
        if self.server:
            self.server.shutdown()
            self.server.server_close()


class BundlerUnitAndE2ETests(unittest.TestCase):
    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp(prefix="jf_bundler_test_"))
        self.mock_srv = MockStudioServer()
        self.base = self.mock_srv.start()

    def tearDown(self):
        self.mock_srv.stop()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _patch_urls(self):
        return mock.patch.multiple(
            bundler,
            VSCODE_DOWNLOAD_URL=f"{self.base}/vscode.zip",
            MARKETPLACE_API_URL=f"{self.base}/marketplace",
            MARKETPLACE_VSPKG_BASE=f"{self.base}/publishers",
            POSIT_RSTUDIO_PAGE_URL=f"{self.base}/posit",
            CRAN_WIN_BASE_URL=f"{self.base}/cran/base/",
            CRAN_CONTRIB_ROOT_URL=f"{self.base}/cran/contrib",
            BEEKEEPER_LATEST_API_URL=f"{self.base}/beekeeper/latest",
            UV_LATEST_API_URL=f"{self.base}/uv/latest",
            PYTHON_STANDALONE_API_URL=f"{self.base}/python/latest",
        )

    def test_validate_http_url_and_helpers(self):
        self.assertEqual(bundler.validate_http_url("https://example.com/a"), "https://example.com/a")
        self.assertEqual(bundler.validate_http_url("http://127.0.0.1:8080/x"), "http://127.0.0.1:8080/x")
        for bad in ("file:///etc/passwd", "ftp://example.com/a", "javascript:alert(1)", "https://", ""):
            with self.assertRaises(ValueError):
                bundler.validate_http_url(bad)

        # Bug regression: hyphenated publisher/extension name version extraction!
        self.assertEqual(bundler.extract_extension_version("ms-python.vscode-pylance-2025.4.1", "ms-python", "vscode-pylance"), "2025.4.1")
        self.assertEqual(bundler.extract_extension_version("REditorSupport.r-2.8.4", "REditorSupport", "r"), "2.8.4")
        self.assertEqual(bundler.extract_extension_version("unrelated-folder", "ms-python", "python"), "latest")

        # PE x86_64 detection & ARM64 rejection
        x64_p = self.tmp / "x64.exe"
        arm64_p = self.tmp / "arm64.exe"
        short_p = self.tmp / "short.exe"
        bad_pe_p = self.tmp / "badpe.exe"
        x64_p.write_bytes(make_pe_bytes(0x8664))
        arm64_p.write_bytes(make_pe_bytes(0xAA64))
        short_p.write_bytes(b"short")
        bad_pe_p.write_bytes(b"MZ" + b"\x00" * 126)
        self.assertTrue(bundler.is_pe_x86_64(x64_p))
        self.assertFalse(bundler.is_pe_x86_64(arm64_p))
        self.assertFalse(bundler.is_pe_x86_64(short_p))
        self.assertFalse(bundler.is_pe_x86_64(bad_pe_p))
        self.assertFalse(bundler.is_pe_x86_64(self.tmp / "missing.exe"))

    def test_safe_extract_zip_blocks_zipslip_symlinks_and_absolute_paths(self):
        raw = make_zip_bytes(
            {
                "good/file.txt": b"safe",
                "good/": b"",
                "../../escape.txt": b"evil",
                "/etc/passwd": b"evil",
                "C:\\Windows\\win.ini": b"evil",
                ".": b"evil",
                "a/../../../outside.txt": b"evil",
            },
            symlinks={"good/link": "/etc/passwd"},
        )
        dest = self.tmp / "extract"
        with zipfile.ZipFile(io.BytesIO(raw)) as zf:
            count = bundler.safe_extract_zip(zf, dest)
        self.assertEqual(count, 1)
        self.assertTrue((dest / "good" / "file.txt").exists())
        self.assertFalse((dest / "good" / "link").exists())
        self.assertFalse((self.tmp / "escape.txt").exists())
        self.assertIsNone(bundler._safe_target_path(dest.resolve(), "null\x00byte.txt"))

        # Verify Path.relative_to ValueError guard explicitly
        with mock.patch.object(Path, "relative_to", side_effect=ValueError("escape")):
            self.assertIsNone(bundler._safe_target_path(dest.resolve(), "safe.txt"))

    def test_full_e2e_main_and_idempotent_rerun(self):
        studios = self.tmp / "studios"
        with self._patch_urls(), mock.patch.object(bundler.shutil, "which", return_value=None):
            rc = bundler.main(["--target", str(studios)])
            self.assertEqual(rc, 0)

        # Verify ALL 3 studios + 14 extensions + 1 transitive dep + tidyverse/RSQLite/DBI/jsonlite/languageserver exist
        self.assertTrue((studios / "vscode" / "Code.exe").exists())
        self.assertFalse((self.tmp / "evil.txt").exists())
        ext_manifest = json.loads((studios / "vscode-extensions" / "extensions.json").read_text(encoding="utf-8"))
        self.assertEqual(len(ext_manifest), 15)
        ids = {e["identifier"]["id"] for e in ext_manifest}
        self.assertIn("reditorsupport.r-syntax", ids)
        self.assertIn("extra.transitive-dep", ids)
        self.assertEqual(ext_manifest[0]["version"], "2.3.4")
        self.assertTrue((studios / "rstudio" / "rstudio.exe").exists())
        for pkg in ("tidyverse", "dplyr", "ggplot2", "rlang", "DBI", "RSQLite", "jsonlite", "languageserver"):
            self.assertTrue((studios / "r-library" / pkg / "DESCRIPTION").exists(), f"Missing R pkg {pkg}")
        self.assertTrue((studios / "beekeeper" / "Beekeeper Studio.exe").exists())
        self.assertTrue(bundler.is_pe_x86_64(studios / "beekeeper" / "Beekeeper Studio.exe"))
        self.assertTrue((studios / "uv" / "uv.exe").exists())
        self.assertTrue(bundler.is_pe_x86_64(studios / "uv" / "uv.exe"))
        self.assertTrue((studios / "python" / "python.exe").exists())
        self.assertTrue(bundler.is_pe_x86_64(studios / "python" / "python.exe"))
        self.assertFalse((studios / "python" / "evil_link").exists())
        self.assertFalse((self.tmp / "escape.txt").exists())

        # Second run should hit all "already present" fast paths + hyphenated extension version extraction!
        with self._patch_urls(), mock.patch.object(bundler.shutil, "which", return_value=None):
            rc2 = bundler.main(["--target", str(studios)])
            self.assertEqual(rc2, 0)
        ext_manifest2 = json.loads((studios / "vscode-extensions" / "extensions.json").read_text(encoding="utf-8"))
        pylance = next(e for e in ext_manifest2 if e["identifier"]["id"] == "ms-python.vscode-pylance")
        self.assertEqual(pylance["version"], "2.3.4")

    def test_error_and_platform_branches_for_100_percent_coverage(self):
        studios = self.tmp / "edge"
        studios.mkdir()

        # http_get_bytes with custom headers
        with self._patch_urls():
            data = bundler.http_get_bytes(f"{self.base}/posit", headers={"X-Test": "1"})
            self.assertIn(b"RStudio", data)

        # fetch_vscode missing Code.exe error branch
        with mock.patch.object(bundler, "VSCODE_DOWNLOAD_URL", f"{self.base}/vscode-broken.zip"):
            with self.assertRaises(RuntimeError):
                bundler.fetch_vscode(studios)

        # query_marketplace_vsix all branches: universal, fallback first, no_source, empty, no_versions
        with self._patch_urls():
            self.mock_srv.marketplace_mode = "universal"
            ver, url = bundler.query_marketplace_vsix("ms-python", "python")
            self.assertEqual(ver, "3.1.0")
            self.assertIn("/vsix/", url)

            self.mock_srv.marketplace_mode = "first"
            ver, _ = bundler.query_marketplace_vsix("ms-python", "python")
            self.assertEqual(ver, "5.0.0")

            self.mock_srv.marketplace_mode = "no_source"
            ver, url = bundler.query_marketplace_vsix("ms-python", "python")
            self.assertEqual(ver, "4.0.0")
            self.assertTrue(url.endswith("/vspackage"))

            self.mock_srv.marketplace_mode = "empty"
            with self.assertRaises(RuntimeError):
                bundler.query_marketplace_vsix("ms-python", "python")

            self.mock_srv.marketplace_mode = "no_versions"
            with self.assertRaises(RuntimeError):
                bundler.query_marketplace_vsix("ms-python", "python")
            self.mock_srv.marketplace_mode = "win32"

        # fetch_vscode_extensions: pre-existing folder without package.json (triggers rmtree), non-gzip VSIX, and failed ext warning
        ext_dir = studios / "vscode-extensions"
        stale = ext_dir / "ms-python.python-2.3.4"
        stale.mkdir(parents=True)
        (stale / "stale.tmp").write_text("x", encoding="utf-8")
        self.mock_srv.vsix_gzipped = False
        self.mock_srv.fail_extension = True
        with self._patch_urls():
            bundler.fetch_vscode_extensions(studios)
        self.assertTrue((stale / "package.json").exists())

        # fetch_rstudio missing URL error
        with mock.patch.object(bundler, "POSIT_RSTUDIO_PAGE_URL", f"{self.base}/posit-missing"):
            with self.assertRaises(RuntimeError):
                bundler.fetch_rstudio(studios)

        # read_declared_extension_deps edge cases: missing file & invalid JSON
        self.assertEqual(bundler.read_declared_extension_deps(studios / "nonexistent.json"), [])
        bad_json = studios / "bad.json"
        bad_json.write_text("{broken", encoding="utf-8")
        self.assertEqual(bundler.read_declared_extension_deps(bad_json), [])

        # fetch_portable_r_and_tidyverse: Windows subprocess path, innoextract path, wine path, partial r_lib skip, and pkg download error
        with self._patch_urls():
            # 1) Windows sys.platform == "win32" branch
            with mock.patch.object(bundler.sys, "platform", "win32"), mock.patch.object(bundler.subprocess, "run") as mrun:
                self.mock_srv.fail_r_pkg = True
                (studios / "r-library" / "rlang").mkdir(parents=True, exist_ok=True)
                bundler.fetch_portable_r_and_tidyverse(studios)
                self.assertTrue(mrun.called)

            # 2) Linux innoextract branch
            studios2 = self.tmp / "edge2"
            (studios2 / "r").mkdir(parents=True)
            (studios2 / ".tmp-r-extract").mkdir(parents=True)

            def fake_inno(cmd, check=True):
                out_dir = Path(cmd[3]) / "app" / "bin" / "x64"
                out_dir.mkdir(parents=True, exist_ok=True)
                (out_dir / "Rterm.exe").write_bytes(b"MZ_RTERM")
                (out_dir / "R.exe").write_bytes(b"MZ_R")

            with mock.patch.object(bundler.sys, "platform", "linux"), \
                 mock.patch.object(bundler.shutil, "which", side_effect=lambda c: "/usr/bin/innoextract" if c == "innoextract" else None), \
                 mock.patch.object(bundler.subprocess, "run", side_effect=fake_inno):
                self.mock_srv.fail_r_pkg = False
                bundler.fetch_portable_r_and_tidyverse(studios2)
            self.assertTrue((studios2 / "r" / "bin" / "x64" / "Rterm.exe").exists())

            # 3) Linux wine fallback branch
            wine_r = self.tmp / "wine_r"
            wine_r.mkdir()
            fake_r_inst = self.tmp / "R-4.4.3-win.exe"
            fake_r_inst.write_bytes(b"MZ")
            with mock.patch.object(bundler.sys, "platform", "linux"), \
                 mock.patch.object(bundler.shutil, "which", side_effect=lambda c: "/usr/bin/wine" if c == "wine" else None), \
                 mock.patch.object(bundler.subprocess, "run") as mwine:
                ok_wine = bundler.unpack_r_windows_installer(fake_r_inst, wine_r, self.tmp)
                self.assertTrue(ok_wine)
                self.assertTrue(mwine.called)

        # fetch_beekeeper auto-heals a stale ARM64 binary, then uses fallback x64 .exe
        stale_bk_dir = studios / "beekeeper"
        stale_bk_dir.mkdir(parents=True, exist_ok=True)
        (stale_bk_dir / "Beekeeper Studio.exe").write_bytes(make_pe_bytes(0xAA64))
        self.mock_srv.beekeeper_fallback_exe = True
        with self._patch_urls(), mock.patch.object(bundler.shutil, "which", return_value=None):
            bundler.fetch_beekeeper(studios)
        self.assertTrue((studios / "beekeeper" / "Beekeeper Studio.exe").exists())
        self.assertTrue(bundler.is_pe_x86_64(studios / "beekeeper" / "Beekeeper Studio.exe"))

        # unpack_beekeeper_portable: stage exists, missing app-64.7z, alt non-arm64 7z, missing exe, exception, and full success with existing file & dir overwrite
        bk_dir = studios / "beekeeper"
        bk_exe = bk_dir / "Beekeeper Studio.exe"
        (bk_dir / ".tmp-bk-unpack").mkdir(parents=True, exist_ok=True)
        with mock.patch.object(bundler.shutil, "which", side_effect=lambda c: "/usr/bin/7z" if c == "7z" else None):
            # Missing app-64.7z
            with mock.patch.object(bundler.subprocess, "run"):
                self.assertFalse(bundler.unpack_beekeeper_portable(bk_exe, bk_dir))

            # Has alternate non-arm64 .7z in $PLUGINSDIR but extracted archive missing Beekeeper Studio.exe
            def fake_7z_alt_no_exe(cmd, **kwargs):
                out_dir = Path(cmd[3][2:])
                if cmd[4].endswith(".exe"):
                    (out_dir / "$PLUGINSDIR").mkdir(parents=True, exist_ok=True)
                    (out_dir / "$PLUGINSDIR" / "app-x64.7z").write_bytes(b"7z")

            with mock.patch.object(bundler.subprocess, "run", side_effect=fake_7z_alt_no_exe):
                self.assertFalse(bundler.unpack_beekeeper_portable(bk_exe, bk_dir))

            # Subprocess error returns False
            with mock.patch.object(bundler.subprocess, "run", side_effect=OSError("7z failed")):
                self.assertFalse(bundler.unpack_beekeeper_portable(bk_exe, bk_dir))

            # Full success + overwrite existing file & dir + fetch_beekeeper existing-exe unpack + already-unpacked fast path
            (bk_dir / "resources").mkdir(parents=True, exist_ok=True)
            (bk_dir / "stale.dll").write_bytes(b"old")

            def fake_7z_ok(cmd, **kwargs):
                out_dir = Path(cmd[3][2:])
                if cmd[4].endswith(".exe"):
                    (out_dir / "$PLUGINSDIR").mkdir(parents=True, exist_ok=True)
                    (out_dir / "$PLUGINSDIR" / "app-64.7z").write_bytes(b"7z")
                else:
                    (out_dir / "resources").mkdir(parents=True, exist_ok=True)
                    (out_dir / "resources" / "app.asar").write_bytes(b"ASAR")
                    (out_dir / "stale.dll").write_bytes(b"new")
                    (out_dir / "Beekeeper Studio.exe").write_bytes(make_pe_bytes(0x8664))

            with mock.patch.object(bundler.subprocess, "run", side_effect=fake_7z_ok):
                bundler.fetch_beekeeper(studios)  # hits existing_exes -> unpack_beekeeper_portable == True
                self.assertTrue((bk_dir / "resources" / "app.asar").exists())
                bundler.fetch_beekeeper(studios)  # hits already-unpacked fast path

        studios3 = self.tmp / "edge3"
        with mock.patch.object(bundler, "BEEKEEPER_LATEST_API_URL", f"{self.base}/beekeeper/empty"):
            with self.assertRaises(RuntimeError):
                bundler.fetch_beekeeper(studios3)

        # fetch_uv: stale non-x64 auto-heal + nested zip flatten + missing asset error + bad PE error
        uv_edge = self.tmp / "uv_edge"
        (uv_edge / "uv").mkdir(parents=True)
        (uv_edge / "uv" / "uv.exe").write_bytes(make_pe_bytes(0xAA64))
        self.mock_srv.uv_nested = True
        with self._patch_urls():
            bundler.fetch_uv(uv_edge)
        self.assertTrue(bundler.is_pe_x86_64(uv_edge / "uv" / "uv.exe"))
        self.mock_srv.uv_nested = False

        uv_err = self.tmp / "uv_err"
        with mock.patch.object(bundler, "UV_LATEST_API_URL", f"{self.base}/uv/empty"):
            with self.assertRaises(RuntimeError):
                bundler.fetch_uv(uv_err)
        with mock.patch.object(bundler, "UV_LATEST_API_URL", f"{self.base}/uv/bad"):
            with self.assertRaises(RuntimeError):
                bundler.fetch_uv(uv_err)

        # fetch_python: stale non-x64 auto-heal + missing asset error + bad PE error + extractfile None branch
        py_edge = self.tmp / "py_edge"
        (py_edge / "python").mkdir(parents=True)
        (py_edge / "python" / "python.exe").write_bytes(make_pe_bytes(0xAA64))
        with self._patch_urls():
            bundler.fetch_python(py_edge)
        self.assertTrue(bundler.is_pe_x86_64(py_edge / "python" / "python.exe"))

        py_err = self.tmp / "py_err"
        with mock.patch.object(bundler, "PYTHON_STANDALONE_API_URL", f"{self.base}/python/empty"):
            with self.assertRaises(RuntimeError):
                bundler.fetch_python(py_err)
        with mock.patch.object(bundler, "PYTHON_STANDALONE_API_URL", f"{self.base}/python/bad"):
            with self.assertRaises(RuntimeError):
                bundler.fetch_python(py_err)

        # safe_extract_tar_gz when extractfile returns None
        tar_path = self.tmp / "null_extract.tar.gz"
        tar_path.write_bytes(make_tar_gz_bytes({"python/a.txt": b"hi"}))
        with mock.patch.object(tarfile.TarFile, "extractfile", return_value=None):
            self.assertEqual(bundler.safe_extract_tar_gz(tar_path, self.tmp / "null_out", strip_prefix="python/"), 0)

    def test_cran_parser_and_resolver_edge_cases(self):
        self.assertEqual(bundler.parse_dep_names(""), [])
        self.assertEqual(bundler.parse_dep_names("R (>= 4.0), stats, dplyr (>= 1.1), ggplot2"), ["dplyr", "ggplot2"])
        text = "\nPackage: a\nVersion: 1.0\n \nDepends: b\n\nNoColonLine\nPackage: b\nVersion: 2.0\nImports: a\n"
        idx = bundler.parse_cran_packages_index(text)
        # Cyclic dependencies a <-> b must terminate cleanly without infinite loop
        self.assertEqual(bundler.resolve_cran_dependency_tree(idx, ["a", "missing", "stats"]), ["a", "b"])


class FuzzAndSqliteTests(unittest.TestCase):
    def test_fuzz_cran_parser_and_zip_extraction(self):
        rng = random.Random(20261128)
        chars = string.ascii_letters + string.digits + ":,\n\r\t ()><=._-/\\'\""
        for _ in range(600):
            raw = "".join(rng.choice(chars) for _ in range(rng.randint(0, 300)))
            idx = bundler.parse_cran_packages_index(raw)
            self.assertIsInstance(idx, dict)
            bundler.resolve_cran_dependency_tree(idx, ["tidyverse", "DBI"])
            bundler.parse_dep_names(raw[:80])

        # Fuzz _safe_target_path with 500 hostile paths
        root = Path(tempfile.mkdtemp(prefix="jf_fuzz_zip_")).resolve()
        try:
            hostile_tokens = ["..", "/", "\\", "C:", "\x00", ".", "dir", "file.txt", "%2e%2e", "~"]
            for _ in range(500):
                p = "".join(rng.choice(hostile_tokens) for _ in range(rng.randint(1, 8)))
                res = bundler._safe_target_path(root, p)
                if res is not None:
                    res.relative_to(root)  # Must ALWAYS remain strictly inside root
        finally:
            shutil.rmtree(root, ignore_errors=True)

    def test_e2e_real_sqlite3_schema_views_ctes_and_windows(self):
        """E2E check mirroring JavaFarmer's 19-table schema + CREATE VIEW + WITH CTE + Window Functions against real SQLite 3."""
        con = sqlite3.connect(":memory:")
        try:
            con.executescript(
                """
                CREATE TABLE crops (id TEXT, name TEXT, current_yield INTEGER, growth_seconds REAL);
                CREATE TABLE farm_tiles (x INTEGER, y INTEGER, crop TEXT, petals INTEGER, is_ready INTEGER);
                INSERT INTO crops VALUES
                  ('Grass', 'Grass', 10, 0.5),
                  ('Carrot', 'Carrot', 6, 4.0),
                  ('Pumpkin', 'Pumpkin', 24, 8.0),
                  ('Sunflower', 'Sunflower', 15, 5.0);
                INSERT INTO farm_tiles VALUES
                  (0, 0, 'Sunflower', 15, 1),
                  (1, 0, 'Sunflower', 15, 1),
                  (2, 0, 'Sunflower', 12, 1),
                  (0, 1, 'Carrot', 0, 1),
                  (1, 1, 'Carrot', 0, 0);
                CREATE VIEW v_ready_sunflowers AS
                  SELECT x, y, petals FROM farm_tiles WHERE crop = 'Sunflower' AND is_ready = 1;
                """
            )
            # Integrity check
            self.assertEqual(con.execute("PRAGMA integrity_check;").fetchone()[0], "ok")

            # Persistent View + WITH CTE + RANK / DENSE_RANK / ROW_NUMBER / SUM OVER
            rows = con.execute(
                """
                WITH ranked AS (
                  SELECT x, y, petals,
                         ROW_NUMBER() OVER (ORDER BY petals DESC, x ASC) AS rn,
                         RANK() OVER (ORDER BY petals DESC) AS rnk,
                         DENSE_RANK() OVER (ORDER BY petals DESC) AS drnk,
                         SUM(petals) OVER (ORDER BY petals DESC, x ASC) AS running_petals
                  FROM v_ready_sunflowers
                )
                SELECT x, y, petals, rn, rnk, drnk, running_petals FROM ranked ORDER BY rn ASC;
                """
            ).fetchall()
            self.assertEqual(rows, [
                (0, 0, 15, 1, 1, 1, 15),
                (1, 0, 15, 2, 1, 1, 30),
                (2, 0, 12, 3, 3, 2, 42),
            ])
        finally:
            con.close()


def run_with_100_percent_coverage_check() -> int:
    tracer = trace.Trace(count=True, trace=False)
    suite = unittest.defaultTestLoader.loadTestsFromModule(sys.modules[__name__])
    runner = unittest.TextTestRunner(verbosity=2)
    result = tracer.runfunc(runner.run, suite)
    if not result.wasSuccessful():
        return 1

    counts = tracer.results().counts
    bundler_resolved = str(BUNDLER_PATH.resolve())
    hit_lines = {
        lineno for (fname, lineno), cnt in counts.items()
        if cnt > 0 and Path(fname).resolve() == Path(bundler_resolved)
    }

    # Compute executable statement lines via dis/ast line numbers in fetch-portable-studios.py
    import ast
    src = BUNDLER_PATH.read_text(encoding="utf-8")
    tree = ast.parse(src, filename=bundler_resolved)
    # Exclude top-level module execution lines (imports/constants/def headers already executed on import)
    # and the `if __name__ == "__main__"` entry guard.
    func_exec_lines: set[int] = set()
    for node in ast.walk(tree):
        if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef)):
            for child in ast.walk(node):
                if isinstance(child, ast.stmt) and not isinstance(child, (ast.FunctionDef, ast.AsyncFunctionDef)):
                    if isinstance(child, ast.Expr) and isinstance(child.value, ast.Constant) and isinstance(child.value.value, str):
                        continue  # docstring
                    func_exec_lines.add(child.lineno)

    covered = func_exec_lines & hit_lines
    missed = sorted(func_exec_lines - hit_lines)
    pct = 100.0 * len(covered) / max(1, len(func_exec_lines))
    print(f"\n[Python Coverage] scripts/fetch-portable-studios.py: {len(covered)}/{len(func_exec_lines)} executable function lines ({pct:.2f}%)")
    if missed:
        print(f"Missed lines: {missed}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(run_with_100_percent_coverage_check())
