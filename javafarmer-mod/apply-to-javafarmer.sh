#!/usr/bin/env bash
set -euo pipefail

# Applies the JavaFarmer Extension Pack (SQL D1, Java OOP + JDBC, RStudio + DBI,
# Info Language Picker, Extended Unlock Trees, Linux/Omarchy Guide) onto a local
# clone of https://github.com/Borayaa/JavaFarmer.

if [ $# -lt 1 ]; then
  echo "Usage: $0 /path/to/local/JavaFarmer"
  exit 1
fi

TARGET_REPO="$1"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

if [ ! -f "$TARGET_REPO/JavaFarmer.sln" ]; then
  echo "Error: $TARGET_REPO does not look like a JavaFarmer repository (JavaFarmer.sln not found)."
  exit 1
fi

echo "==> Copying Compiler, Plugin, Content, and Docs files into $TARGET_REPO ..."
cp -rv "$SCRIPT_DIR/src/"* "$TARGET_REPO/src/"
cp -rv "$SCRIPT_DIR/content/"* "$TARGET_REPO/content/"
mkdir -p "$TARGET_REPO/docs"
cp -rv "$SCRIPT_DIR/docs/"* "$TARGET_REPO/docs/"

echo ""
echo "==> Patch files copied! Next, wire these 4 small hooks in $TARGET_REPO:"
echo ""
echo "1) src/JavaFarmer.Compiler/Languages/Java/JavaCompiler.cs (top of CompileImpl & ToIrImpl):"
echo "     var oop = JavaOopPreprocessor.Transform(javaSource);"
echo "     if (oop.Diagnostics.Count > 0) return Fail(javaSource, oop.Diagnostics);"
echo "     javaSource = oop.DesugaredSource;"
echo ""
echo "2) src/JavaFarmer.Plugin/Extensions/ExtensionBootstrap.cs (inside RegisterAll):"
echo "     ExtensionHost.Register(new LanguageMastery.LanguageMasteryExtension());"
echo ""
echo "3) src/JavaFarmer.Plugin/Plugin.cs (end of Awake, after GamePatches.ReloadStrings()):"
echo "     Sql.D1SqlStudioWindow.EnsureCreated();"
echo "     RStudio.RStudioFloatingWindow.EnsureCreated();"
echo "     InfoLanguagePicker.EnsureCreated();"
echo ""
echo "4) src/JavaFarmer.Plugin/Patches.cs (inside GamePatches.LoadDocPostfix):"
echo "     string lang = InfoLanguagePicker.EffectiveLanguage(ActiveLanguage.Id);"
echo ""
echo "==> Then build & install on your Arch / Omarchy machine:"
echo "     cd \"$TARGET_REPO\" && dotnet test && ./scripts/install.sh"
