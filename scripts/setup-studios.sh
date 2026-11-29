#!/usr/bin/env bash
# Installs all 14 official VS Code language extensions and tidyverse/DBI/RSQLite/jsonlite/languageserver
# into local or portable studios/ directories. With --from-source, also shallow-clones the
# upstream VS Code, RStudio, and Beekeeper Studio repositories into vendor/.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
VENDOR="$ROOT/vendor"
STUDIOS_DIR="${STUDIOS_DIR:-$ROOT/studios}"
FROM_SOURCE=0
SKIP_EXTENSIONS=0
SKIP_TIDYVERSE=0

while [[ $# -gt 0 ]]; do
  case "$1" in
    --from-source) FROM_SOURCE=1 ;;
    --skip-extensions) SKIP_EXTENSIONS=1 ;;
    --skip-tidyverse) SKIP_TIDYVERSE=1 ;;
    --studios-dir) shift; STUDIOS_DIR="$1" ;;
    *) echo "unknown option: $1" >&2; exit 2 ;;
  esac
  shift
done

EXTENSIONS=(
  ms-python.python
  ms-python.vscode-pylance
  vscjava.vscode-java-pack
  redhat.java
  REditorSupport.r
  REditorSupport.r-syntax
  alexcvzz.vscode-sqlite
  mtxr.sqltools
  mtxr.sqltools-driver-sqlite
  ms-vscode.cpptools
  ms-dotnettools.csharp
  rust-lang.rust-analyzer
  ziglang.vscode-zig
  dbaeumer.vscode-eslint
)

if [[ $FROM_SOURCE -eq 1 ]]; then
  mkdir -p "$VENDOR"
  echo "==> Cloning upstream GitHub repositories into $VENDOR"
  [[ -d "$VENDOR/vscode" ]] || git clone --depth 1 https://github.com/microsoft/vscode.git "$VENDOR/vscode"
  [[ -d "$VENDOR/rstudio" ]] || git clone --depth 1 https://github.com/rstudio/rstudio.git "$VENDOR/rstudio"
  [[ -d "$VENDOR/beekeeper-studio" ]] || git clone --depth 1 https://github.com/beekeeper-studio/beekeeper-studio.git "$VENDOR/beekeeper-studio"
fi

if [[ $SKIP_EXTENSIONS -eq 0 ]]; then
  if command -v code >/dev/null 2>&1; then
    echo "==> Installing all ${#EXTENSIONS[@]} official VS Code language extensions..."
    for ext in "${EXTENSIONS[@]}"; do
      echo "    + $ext"
      code --install-extension "$ext" --force >/dev/null || true
    done
  else
    echo "Note: 'code' CLI not found on PATH. On Windows run scripts/setup-studios.ps1 to download portable VS Code (+ all 14 extensions), RStudio, R + tidyverse, and Beekeeper Studio."
  fi
fi

if [[ $SKIP_TIDYVERSE -eq 0 ]]; then
  if command -v Rscript >/dev/null 2>&1; then
    RLIB="$STUDIOS_DIR/r-library"
    mkdir -p "$RLIB"
    echo "==> Installing R packages (tidyverse, DBI, RSQLite, jsonlite, languageserver) into $RLIB ..."
    Rscript --vanilla -e "lib <- '$RLIB'; .libPaths(c(lib, .libPaths())); pkgs <- c('tidyverse', 'DBI', 'RSQLite', 'jsonlite', 'languageserver'); need <- pkgs[!pkgs %in% rownames(installed.packages(lib.loc=lib))]; if (length(need) > 0) install.packages(need, lib=lib, repos='https://cloud.r-project.org', dependencies=TRUE); cat('tidyverse bundle ready\n')" || true
  else
    echo "Note: 'Rscript' not found on PATH. On Windows scripts/setup-studios.ps1 installs portable R + tidyverse, DBI, RSQLite, jsonlite, and languageserver automatically."
  fi
fi
