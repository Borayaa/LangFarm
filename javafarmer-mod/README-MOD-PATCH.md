# JavaFarmer Mod Extension Pack (SQL D1, Java OOP + JDBC, RStudio + DBI, Info Language Picker, Unlock Trees, Linux Guide)

This directory contains ready-to-apply C# source files, docs, and an automated installer script targeting **`https://github.com/Borayaa/JavaFarmer`** (BepInEx 5 / `netstandard2.1`).

## Included Additions

1. **SQL (SQLite) + Cloudflare D1 Floating Studio + `.sql` Language**
   - `src/JavaFarmer.Compiler/Languages/Sql/SqlLanguage.cs` — Auto-discovered `ILanguage` (`Id = "sql"`, `.sql` extension, syntax highlighter, lowering to `sql_exec`).
   - `src/JavaFarmer.Plugin/Sql/FarmSqliteEngine.cs` — Live game tables (`crops`, `planting_costs` with Carrot = `2 Hay + 2 Wood`, `player_resources`, `farm_tiles`, `upgrades`, Grass yield `1 -> 10`).
   - `src/JavaFarmer.Plugin/Sql/FarmSqlBridge.cs` — Shared live SQLite handle bridge for **Java (`FarmDB` / JDBC)** and **R (`DBI` / `RSQLite`)**.
   - `src/JavaFarmer.Plugin/Sql/D1SqlStudioWindow.cs` — Cloudflare D1-styled floating Unity IMGUI window (**F7**).
2. **Full Java OOP + Live SQL Integration**
   - `src/JavaFarmer.Compiler/Languages/Java/JavaOopPreprocessor.cs` — Full Java OOP desugarer (`interface`, `implements` verification, `class`, constructors, `this`, `extends`/`super`, `new`, polymorphism) + `FarmDB.*` / JDBC call lowering.
3. **RStudio Workbench Floating Visualizer + DBI/RSQLite Integration**
   - `src/JavaFarmer.Plugin/RStudio/RStudioPlotRuntime.cs` — Captures R plots (`barplot`, `plot`, `hist`, `boxplot`, `ggplot`), `data.frame`s, `summary()`, and `lm()`.
   - `src/JavaFarmer.Plugin/RStudio/RStudioFloatingWindow.cs` — Floating Unity IMGUI RStudio Workbench (**F8**) with `Texture2D` chart renderer, PNG export, Environment, Data Viewer, and Console & Packages.
4. **Multi-Language Info Window Selector**
   - `src/JavaFarmer.Plugin/InfoLanguagePicker.cs` — Independent docs language picker (**F9**) allowing players to browse Info docs in Python, Java, C, C++, C#, Rust, Zig, JS, R, or SQL without changing `ActiveLanguage.Id`.
5. **Extended Unlock Tree for Java OOP, R/RStudio & SQL/D1**
   - `src/JavaFarmer.Plugin/Extensions/LanguageMastery/LanguageMasteryExtension.cs` — Native `ContentExtension` adding full unlock trees and live builtins for Java OOP + JDBC, RStudio + DBI, and SQL + D1.
6. **Linux / Omarchy (Arch + Proton) External Editor Guide**
   - `content/java/docs/external_editor.md` & `docs/LINUX-OMARCHY-EXTERNAL-EDITOR.md`.

## Applying to Your Local `Borayaa/JavaFarmer` Clone

```bash
chmod +x ./javafarmer-mod/apply-to-javafarmer.sh
./javafarmer-mod/apply-to-javafarmer.sh /path/to/your/JavaFarmer
```

The script copies all new files into the exact target folders and prints the 4 one-line wiring edits (in `JavaCompiler.cs`, `ExtensionBootstrap.cs`, `Plugin.cs`, and `Patches.cs`) before running `dotnet build` / `scripts/install.sh`.
