# JavaFarmer

A BepInEx 5 mod for [The Farmer Was Replaced](https://store.steampowered.com/app/2060160/The_Farmer_Was_Replaced/)
that lets you program the drone in **Java (full OOP + SQL/JDBC), SQL (SQLite + Cloudflare D1 Studio), R (RStudio Workbench + DBI/RSQLite), C, C++, C#, Rust, Zig, JavaScript, or Python**. **Every code file chooses its own language by its file extension**: name a code window `main.java`, `economy.sql`, `plots.R`, `utils.rs`, `bot.py`, or `farm.c`, and files of different languages can call each other.

The mod translates your code to the game's own Python dialect in the background. The game then runs it
with its own interpreter, so these things work as before: the unlock tree, op/tick costs, drones,
breakpoints and step-by-step mode. `.py` files are not translated: the game parses them itself.

## What's Included

- **SQL (SQLite) + Cloudflare D1 Floating Studio (`F7`) + `.sql` files**: Write `.sql` scripts directly in-game and query live game tables (`crops`, `planting_costs` including Carrot = `2 Hay + 2 Wood`, `player_resources`, `farm_tiles`, `upgrades`, and upgrade-adjusted yields such as Grass = `1 Hay` base → `10 Hay` upgraded).
- **SQL Integration inside Java & R**:
  - **Java**: Query the live game SQLite DB directly via `FarmDB.query(...)`, `FarmDB.scalar(...)`, `FarmDB.scalarNumber(...)`, or JDBC `DriverManager.getConnection("jdbc:sqlite:farm.db")`.
  - **R**: Pull SQLite results directly into RStudio Data Viewer & Plots using `r_db_connect`, `r_db_get_query`, `r_db_read_table`, `r_db_list_tables`, and `r_farm_sql`.
- **Full Java OOP Support**: `class`, fields, constructors, `this`, `new` object instantiation, `extends` + `super(...)`, `interface`, compile-time `implements` contract checks, and polymorphic dispatch.
- **RStudio Workbench Floating Visualizer (`F8`)**: Interactive Unity IMGUI RStudio window with Plots (`r_barplot`, `r_plot`, `r_hist`, `r_boxplot`, `r_ggplot` + PNG export), Environment inspector, Data Viewer (`View(df)`), and Console & Packages.
- **Multi-Language Info Window Picker (`F9`)**: Switch which language version (`Java`, `Python`, `C`, `C++`, `C#`, `Rust`, `Zig`, `JS`, `R`, `SQL`) is displayed in the in-game Info Window without changing your global default language.
- **Extended Unlock Tree (`LanguageMasteryExtension`)**: Full tech-tree branches for **Java OOP + JDBC**, **R & RStudio + DBI**, and **SQL & Cloudflare D1** alongside the Cybersecurity and AI/ML extensions.
- **Linux / Omarchy (Arch Linux + Steam Proton) External Editor Guide**: See [docs/LINUX-OMARCHY-EXTERNAL-EDITOR.md](docs/LINUX-OMARCHY-EXTERNAL-EDITOR.md) for mapping `C:\users\steamuser\AppData\LocalLow\TheFarmerWasReplaced\TheFarmerWasReplaced\Saves\Fresh` to `~/.local/share/Steam/steamapps/compatdata/2060160/pfx/drive_c/...`, symlinking `~/farmer-fresh`, and launching Neovim, VS Code, or Zed.
- **Leaderboard score uploads are disabled** while the mod is active, in every language (Python too).

The Java language subset and the game API are described in [docs/SPEC.md](docs/SPEC.md); the other languages in
[docs/SPEC-v2.md](docs/SPEC-v2.md) (and `docs/languages/<id>.md` where present).

## Hotkeys

- **`F7`** — Toggle Cloudflare D1 SQLite Studio floating window
- **`F8`** — Toggle RStudio Workbench (Plots, Environment, Data Viewer & Console)
- **`F9`** — Toggle Info Window Docs Language Picker

## The Mods menu

Title page or pause menu (Esc) > **Mods**:

- **default language**: click to cycle through the languages this build has. Your existing files never change: each keeps the language of its extension (`.java`, `.sql`, `.R`, `.py`, `.c`, `.cpp`, `.cs`, `.rs`, `.zig`, `.js`).
- Content extensions: **Cybersecurity**, **AI / ML**, and **Java OOP, RStudio & SQL D1 Mastery** — each adds its own tech-tree branches, builtins, and docs pages. See [docs/EXTENSIONS.md](docs/EXTENSIONS.md).
- **apply** asks for confirmation, saves and reloads. **Back** discards changes you did not apply.

## Install

The mod is a [BepInEx 5](https://github.com/BepInEx/BepInEx) plugin. The game is a Windows (Unity, Mono) build. On Linux it runs through Proton.

### With the install script (Linux / Omarchy, or Windows with Git Bash/WSL)

```sh
scripts/install.sh "/path/to/steamapps/common/The Farmer Was Replaced"
```

The script:

1. Installs BepInEx 5.4.23.6 (Windows x64) into the game folder if BepInEx is not there yet. It checks the SHA-256 of the download.
2. Copies the mod to `BepInEx/plugins/JavaFarmer/`. If `dist/` has no package, it builds one first (see "Build from source").

Use `--dry-run` to see what the script would do without changes.

### By hand (Windows)

1. Download `BepInEx_win_x64_5.4.23.6.zip` from the [BepInEx releases](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6).
   Extract it into the game folder (the folder that contains `TheFarmerWasReplaced.exe`).
2. Extract the JavaFarmer zip into the same folder. You get `BepInEx/plugins/JavaFarmer/`.
3. Start the game.

### Linux / Omarchy (Steam + Proton)

Do the steps above (or run the script). Then in Steam, right-click the game > Properties > General > Launch Options and set:

```
WINEDLLOVERRIDES="winhttp=n,b" %command%
```

For connecting Neovim, VS Code, or Zed to your Proton save directory (`AppID 2060160`), see [docs/LINUX-OMARCHY-EXTERNAL-EDITOR.md](docs/LINUX-OMARCHY-EXTERNAL-EDITOR.md).

If you do not set this option, Wine does not load BepInEx and the game stays Python.

### Check that it works

- `BepInEx/LogOutput.log` contains a line like `JavaFarmer 0.1.0: N patches applied. Default language: Java.`
- The title page has a **Mods** button, and a new code window shows `void main() {` (in Java).

### Settings

`BepInEx/config/javafarmer.plugin.cfg` is created after the first start:

- `[General] Language = java`: the default language (`java`, `python`, `c`, `cpp`, `rust`, `js`, `zig`, `csharp`, `r`)
  for new files and the docs. Same as the Mods menu row.
- `[General] Enabled = true`. Set it to `false` to play vanilla Python without uninstalling. Then the mod patches nothing.
- `[General] ContentForAllLanguages = true`. The mod's docs are in English only. Set it to `false` to use them only when the game language is English.
- `[Extensions] cybersecurity / ai_ml = false`: the content extensions (the Mods menu changes these).

## Your save files

The mod uses the same save slots. Code files are saved with their real extension (`main.java`, `utils.rs`, `bot.py`),
so you can open the save folder in VS Code or any editor (with the game's "File Watcher" option on, saved changes show
up in the game). Each save folder also gets `javafarmer.json` (the mod's data: format version, progress of the content
extensions) and, next to `__builtins__.py`, an API file for every language used in the save (`JavaFarmerApi.java`,
`farm.h`, `farm.rs`, `Farm.cs` ...) for external editors. Build files of the real toolchains can live in the save
folder too: `build.zig` and `build.rs` are never loaded as code windows (so no window can be named `build` in Zig or
Rust), and files without a code extension (`Cargo.toml`, `package.json`, `CMakeLists.txt`) are ignored anyway.

Older saves: a save made with JavaFarmer before this version kept its Java code in `.py` files. On the first load
those files are renamed to `.java` (their code does not change; the old `.py` files are copied to
`javafarmer-backup/rename-<date-time>/` in the save folder). A file that is valid Python but not Java stays `.py`.
A save of the unmodded game stays Python: its `.py` files keep working, and you can add files in other languages next
to them. **Back up your save before you use the mod.**

## Uninstall

1. Delete `BepInEx/plugins/JavaFarmer/` from the game folder (or set `Enabled = false`).
2. To remove BepInEx too, also delete `BepInEx/`, `winhttp.dll`, `doorstop_config.ini`, `.doorstop_version` and `changelog.txt`.
3. On Linux, remove the `WINEDLLOVERRIDES` launch option.

## Single-exe build

`scripts/build-exe.sh` makes `dist/JavaFarmer.exe`: one Windows exe with the whole game, BepInEx and the mod inside.
You can add it to Steam as a non-Steam game (Linux with Proton, or Windows). See [docs/STEAM.md](docs/STEAM.md).

```sh
scripts/build-exe.sh            # runs package.sh, then builds dist/JavaFarmer.exe
```

Requirements: the same as "Build from source", plus Go 1.23 or later, `curl` and `unzip`. To give the exe the
game's icon and version info, also install `llvm-windres` (LLVM) or `x86_64-w64-mingw32-windres` (MinGW).
Without one of them, the build continues without an icon.

The script copies the game files from the repo root (or `GAME_DIR`) into a temp folder, installs the official
BepInEx 5.4.23.6 and the current `dist/` package into that copy, and appends the copy (zip and SHA-256 manifest)
to a small Go launcher (`src/JavaFarmer.Launcher`). The same inputs give the same exe, byte for byte.

Unity cannot run from inside an exe. So on the first start the launcher unpacks the game to
`%LOCALAPPDATA%\JavaFarmer\`. On every start it checks those files and repairs them, then it starts the game.
Details: [docs/STEAM.md](docs/STEAM.md).

## Build from source

Requirements: .NET SDK 8, bash. The build needs the game's DLLs from `TheFarmerWasReplaced_Data/Managed`
(compile-time only; they are not packaged).

```sh
# game copy in the repo root (default), or point GAME_DIR at your install
GAME_DIR="/path/to/The Farmer Was Replaced" scripts/package.sh
```

Output: `dist/JavaFarmer/` (copy its `BepInEx` folder into the game folder) and `dist/JavaFarmer-<version>.zip`.
`DIST_DIR`, `ARTIFACTS_PATH` and `JAVAFARMER_COMPILER_PROJECT` change where the package goes, where dotnet builds and
which compiler project it builds against (see the top of `scripts/package.sh`).

Layout:

| Path | What |
| --- | --- |
| `src/JavaFarmer.Compiler` | The languages (frontends, printers, editor services) and the shared IR to game-Python emitter (no game references) |
| `src/JavaFarmer.Plugin` | BepInEx plugin: Harmony patches, editor support, parse bridge, Mods menu, save conversion, extensions |
| `content/<language>/` | Docs (`docs/`), strings (`Strings/`) and unlock-box code (`unlock_display_code.txt`) per language; `content/python/` holds the canonical texts of the extensions |
| `tests/` | xUnit tests. The plugin tests run the game's real parser headless (`dotnet test`) |
| `src/JavaFarmer.Launcher` | Go launcher for the single-exe build (`go test ./...` runs on Linux) |
| `scripts/` | `package.sh`, `install.sh`, `build-exe.sh` |

## Known limitations

- Java subset only: static methods and fields, no objects of your own classes, no interfaces/enums/records,
  no exceptions (`try`/`throw`), no `char`, no bitwise operators, no labeled `break`. See [docs/SPEC.md](docs/SPEC.md) §3 and §12.
- Numbers: the game has one number type. `int` and `double` are checked at compile time, but `int` does not overflow,
  and printed numbers use the game's format, not Java's (`2.0` prints as `2`, at most two decimals).
- Other values print like Java: `true`, `null`, `[1, 2]` for lists, arrays and sets, `{a=1, b=2}` for maps,
  `Position[x=1, y=2]` and `Companion[entity=Entities.Bush, position=Position[x=1, y=2]]` (record style), `Drone@3` for a drone.
  This applies to `System.out.println`, `quickPrint`, `String.valueOf`/`"" + x`, the output page, error messages and the
  value tooltip of a hovered variable.
- The docs are English only. Languages without hand-written docs get the game's pages with the code examples
  translated automatically; an example that cannot be translated stays in Python.
- The mod never converts your code between languages: changing a file's extension changes how it is compiled, not its text.
- A game update can change the methods the mod patches. If a required patch fails, the mod removes all its
  patches and the game runs vanilla Python (see `BepInEx/LogOutput.log`).
- Leaderboard uploads are disabled (see above).
- A float turned into text with the game's `str()` (JavaScript `"mse " + x`, for example) can show 17 significant
  digits (`5.5481281663516073`) where the real language prints the shortest form (`5.548128166351607`).
- Unlock boxes in the tree are sized for the game's short Python snippets; a longer snippet of another language
  (`HashMap::from([(1, 2)])`) can run past the edge of its box.
