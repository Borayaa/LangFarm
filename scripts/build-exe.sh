#!/usr/bin/env bash
# Builds dist/JavaFarmer.exe: ONE single self-extracting Windows .exe that ALREADY CONTAINS:
#   - The Farmer Was Replaced game files
#   - Official BepInEx 5.4.23.6 (SHA-256 verified)
#   - Compiled JavaFarmer mod (Plugin + Compiler + 10-language docs)
#   - Portable Visual Studio Code + ALL 14 official language extensions
#   - Portable RStudio Desktop + Portable R + tidyverse (DBI, RSQLite, jsonlite, languageserver)
#   - Portable Beekeeper Studio (Windows x64)
# No separate studio installation is required after building — double-click JavaFarmer.exe and play!
#
#   scripts/build-exe.sh [--skip-package] [--studios-dir <dir>] [--no-studios]
#
# By default, if studios/ is missing or incomplete, build-exe.sh automatically runs
# scripts/fetch-portable-studios.py to download & bundle every studio inside the single .exe.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
LAUNCHER="$ROOT/src/JavaFarmer.Launcher"
GAME_SRC="${GAME_DIR:-$ROOT}"
GAME_SRC="${GAME_SRC%/}"
DIST_ROOT="${DIST_DIR:-$ROOT/dist}"
export DIST_DIR="$DIST_ROOT"
EXE_NAME="${EXE_NAME:-JavaFarmer.exe}"
OUT="$DIST_ROOT/$EXE_NAME"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$ROOT/src/JavaFarmer.Plugin/JavaFarmer.Plugin.csproj" | head -n1)"
VERSION="${VERSION:-0.0.0}"
SKIP_PACKAGE=0
BUNDLE_STUDIOS=1
STUDIOS_SRC="${STUDIOS_DIR:-$ROOT/studios}"

while [[ $# -gt 0 ]]; do
  case "$1" in
    --skip-package) SKIP_PACKAGE=1 ;;
    --studios-dir) shift; STUDIOS_SRC="$1" ;;
    --no-studios) BUNDLE_STUDIOS=0 ;;
    -h|--help) sed -n '2,15p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; exit 0 ;;
    *) echo "unknown option: $1" >&2; exit 2 ;;
  esac
  shift
done

# Game files copied into the exe. Nothing else from the game folder is used.
GAME_FILES=(TheFarmerWasReplaced.exe UnityPlayer.dll UnityCrashHandler64.exe TheFarmerWasReplaced_Data MonoBleedingEdge D3D12)
for f in "${GAME_FILES[@]}"; do
  if [[ ! -e "$GAME_SRC/$f" ]]; then
    echo "error: $GAME_SRC/$f not found (set GAME_DIR to the game folder)" >&2
    exit 1
  fi
done

# Always ensure ALL 3 portable studios (+14 VS Code extensions + R + tidyverse) are bundled inside the .exe
if [[ $BUNDLE_STUDIOS -eq 1 ]]; then
  echo "==> Ensuring portable VS Code (+14 ext), RStudio + R + tidyverse, and Beekeeper Studio exist in $STUDIOS_SRC"
  python3 "$ROOT/scripts/fetch-portable-studios.py" --target "$STUDIOS_SRC"
  [[ -f "$STUDIOS_SRC/vscode/Code.exe" ]] || { echo "error: portable VS Code missing at $STUDIOS_SRC/vscode/Code.exe" >&2; exit 1; }
  [[ -f "$STUDIOS_SRC/python/python.exe" ]] || { echo "error: portable Python missing at $STUDIOS_SRC/python/python.exe" >&2; exit 1; }
  [[ -f "$STUDIOS_SRC/uv/uv.exe" ]] || { echo "error: portable uv missing at $STUDIOS_SRC/uv/uv.exe" >&2; exit 1; }
  [[ -f "$STUDIOS_SRC/rstudio/rstudio.exe" || -f "$STUDIOS_SRC/rstudio/bin/rstudio.exe" ]] || { echo "error: portable RStudio missing in $STUDIOS_SRC/rstudio" >&2; exit 1; }
  [[ -f "$STUDIOS_SRC/r/bin/x64/Rterm.exe" || -f "$STUDIOS_SRC/r/bin/x64/R.exe" || -f "$STUDIOS_SRC/r/bin/R.exe" ]] || {
    echo "error: portable R runtime missing in $STUDIOS_SRC/r/bin/x64/Rterm.exe (install 'innoextract' or 'wine' on Linux/macOS and re-run)" >&2
    exit 1
  }
  compgen -G "$STUDIOS_SRC/vscode-extensions/reditorsupport.r-syntax-*" >/dev/null || {
    echo "error: REditorSupport.r-syntax extension missing in $STUDIOS_SRC/vscode-extensions" >&2
    exit 1
  }
  compgen -G "$STUDIOS_SRC/beekeeper/*.exe" >/dev/null || { echo "error: portable Beekeeper Studio missing in $STUDIOS_SRC/beekeeper" >&2; exit 1; }
  python3 - "$STUDIOS_SRC" <<'PY'
import struct, sys
from pathlib import Path

def check_x64(exe: Path, label: str) -> None:
    data = exe.read_bytes()
    if len(data) < 0x40 or data[:2] != b"MZ":
        sys.exit(f"error: {label} ({exe}) is not a valid Windows PE executable")
    pe_off = struct.unpack_from("<I", data, 0x3C)[0]
    machine = struct.unpack_from("<H", data, pe_off + 4)[0] if pe_off + 6 <= len(data) and data[pe_off:pe_off+4] == b"PE\x00\x00" else 0
    if machine != 0x8664:
        sys.exit(f"error: {label} ({exe}) has PE machine 0x{machine:04X}, expected Windows x64 (0x8664)")

studios = Path(sys.argv[1])
check_x64(studios / "python" / "python.exe", "Portable Python")
check_x64(studios / "uv" / "uv.exe", "Portable uv")
bk_dir = studios / "beekeeper"
exes = sorted(bk_dir.glob("*.exe"))
if not exes:
    sys.exit("error: no Beekeeper Studio .exe found")
check_x64(exes[0], "Beekeeper Studio")
if not (bk_dir / "resources" / "app.asar").exists():
    print("warning: Beekeeper Studio is still packed as NSIS portable (install 7z/p7zip to unpack for instant boot)", file=sys.stderr)
PY
fi

# Host-side Go tools must not inherit a cross-compile target from the caller's shell.
host_go() { env -u GOOS -u GOARCH CGO_ENABLED=0 go "$@"; }

WORK="$(mktemp -d "${TMPDIR:-/tmp}/javafarmer-exe.XXXXXX")"
SYSO="$LAUNCHER/rsrc_windows_amd64.syso"
cleanup() { rm -rf "$WORK"; rm -f "$SYSO"; }
trap cleanup EXIT

echo "==> Testing the launcher"
(cd "$LAUNCHER" && host_go vet ./... && env GOOS=windows GOARCH=amd64 go vet ./... && host_go test ./...)

if [[ $SKIP_PACKAGE -eq 0 ]]; then
  GAME_DIR="$GAME_SRC" "$ROOT/scripts/package.sh"
fi
if [[ ! -f "$DIST_ROOT/JavaFarmer/BepInEx/plugins/JavaFarmer/JavaFarmer.Plugin.dll" ]]; then
  echo "error: dist/JavaFarmer is missing (run scripts/package.sh)" >&2
  exit 1
fi

echo "==> Staging a fresh game copy in $WORK/game"
STAGE="$WORK/game"
mkdir -p "$STAGE"
for f in "${GAME_FILES[@]}"; do
  cp -R "$GAME_SRC/$f" "$STAGE/"
done
rm -rf "$STAGE/TheFarmerWasReplaced_Data/StreamingAssets/Languages/.git"
rm -f "$STAGE/TheFarmerWasReplaced_Data/Plugins/x86_64/"*.bak
EMU_CFG="$STAGE/TheFarmerWasReplaced_Data/Plugins/x86_64/steam_settings/configs.main.ini"
if [[ -f "$EMU_CFG" ]]; then
  # the Steam emulator must not open network ports
  sed -i 's/^disable_networking=.*/disable_networking=1/' "$EMU_CFG"
  grep -q '^disable_networking=1' "$EMU_CFG" || printf '[main::connectivity]\ndisable_networking=1\n' >> "$EMU_CFG"
fi

echo "==> Installing BepInEx + JavaFarmer into the staged copy"
"$ROOT/scripts/install.sh" "$STAGE" | sed -n '1,/^JavaFarmer is installed/p'
[[ -f "$STAGE/BepInEx/core/BepInEx.dll" && -f "$STAGE/winhttp.dll" ]] || { echo "error: BepInEx was not installed" >&2; exit 1; }

PLUGIN_STAGE="$STAGE/BepInEx/plugins/JavaFarmer"
[[ -f "$ROOT/scripts/setup-studios.ps1" ]] && cp "$ROOT/scripts/setup-studios.ps1" "$PLUGIN_STAGE/setup-studios.ps1"
[[ -f "$ROOT/scripts/setup-studios.sh" ]] && cp "$ROOT/scripts/setup-studios.sh" "$PLUGIN_STAGE/setup-studios.sh"
[[ -f "$ROOT/scripts/prewarm-studios-ram.ps1" ]] && cp "$ROOT/scripts/prewarm-studios-ram.ps1" "$PLUGIN_STAGE/prewarm-studios-ram.ps1"

if [[ $BUNDLE_STUDIOS -eq 1 ]]; then
  echo "==> Embedding portable studios (VS Code + 14 ext, RStudio + R + tidyverse, Beekeeper Studio x64) into single .exe stage"
  mkdir -p "$PLUGIN_STAGE/studios"
  cp -R "$STUDIOS_SRC"/. "$PLUGIN_STAGE/studios/"
fi

WINDRES="$(command -v llvm-windres || command -v x86_64-w64-mingw32-windres || true)"
if [[ -n "$WINDRES" ]]; then
  echo "==> Adding the game icon and version info ($(basename "$WINDRES"))"
  RES="$WORK/res"
  mkdir -p "$RES"
  (cd "$LAUNCHER" && host_go run ./cmd/jfres -exe "$STAGE/TheFarmerWasReplaced.exe" -ico "$RES/icon.ico")
  IFS=. read -r V1 V2 V3 _ <<<"$VERSION.0.0.0"
  cat > "$RES/app.manifest" <<EOF
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<assembly xmlns="urn:schemas-microsoft-com:asm.v1" manifestVersion="1.0">
  <assemblyIdentity type="win32" name="JavaFarmer.Launcher" version="$V1.$V2.$V3.0" processorArchitecture="amd64"/>
  <trustInfo xmlns="urn:schemas-microsoft-com:asm.v3">
    <security><requestedPrivileges><requestedExecutionLevel level="asInvoker" uiAccess="false"/></requestedPrivileges></security>
  </trustInfo>
  <compatibility xmlns="urn:schemas-microsoft-com:compatibility.v1">
    <application><supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}"/></application>
  </compatibility>
</assembly>
EOF
  cat > "$RES/app.rc" <<EOF
1 ICON "icon.ico"
1 24 "app.manifest"
1 VERSIONINFO
FILEVERSION $V1,$V2,$V3,0
PRODUCTVERSION $V1,$V2,$V3,0
FILEOS 0x40004
FILETYPE 0x1
BEGIN
  BLOCK "StringFileInfo"
  BEGIN
    BLOCK "040904b0"
    BEGIN
      VALUE "FileDescription", "The Farmer Was Replaced with JavaFarmer + Bundled VS Code, RStudio & Beekeeper"
      VALUE "FileVersion", "$VERSION"
      VALUE "InternalName", "JavaFarmer"
      VALUE "OriginalFilename", "$EXE_NAME"
      VALUE "ProductName", "JavaFarmer"
      VALUE "ProductVersion", "$VERSION"
    END
  END
  BLOCK "VarFileInfo"
  BEGIN
    VALUE "Translation", 0x409, 1200
  END
END
EOF
  (cd "$RES" && "$WINDRES" --target=x86_64-w64-mingw32 -O coff -i app.rc -o "$SYSO")
else
  echo "warning: no llvm-windres/x86_64-w64-mingw32-windres: the exe gets no icon or version info" >&2
fi

echo "==> Building the launcher with native Windows extraction progress bar (windows/amd64)"
(cd "$LAUNCHER" && env CGO_ENABLED=0 GOOS=windows GOARCH=amd64 go build -trimpath -buildvcs=false \
  -ldflags "-s -w -H=windowsgui -buildid=" -o "$WORK/launcher.exe" .)

echo "==> Packing EVERYTHING into ONE single offline .exe ($OUT)"
mkdir -p "$DIST_ROOT"
(cd "$LAUNCHER" && host_go run ./cmd/jfpack -stage "$STAGE" -launcher "$WORK/launcher.exe" -out "$OUT" \
  -release "$VERSION" -mtime "${SOURCE_DATE_EPOCH:-1577836800}")

SIZE="$(stat -c %s "$OUT" 2>/dev/null || stat -f %z "$OUT")"
SHA="$(sha256sum "$OUT" 2>/dev/null | cut -d' ' -f1 || shasum -a 256 "$OUT" | cut -d' ' -f1)"
echo "==> Done (ALL-IN-ONE single offline .exe)"
echo "    exe:    $OUT"
echo "    size:   $SIZE bytes ($((SIZE / 1048576)) MiB)"
echo "    sha256: $SHA"
