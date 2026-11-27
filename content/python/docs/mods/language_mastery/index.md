# Java OOP, RStudio, Beekeeper Studio & VS Code Workbench

This extension expands the tech tree with three integrated language tracks, a Tri-Language Java+R+SQL bridge, native in-game studio screens cloned from the game's own UI system, and strict modded offline protection:

## 1. Java OOP Mastery (3rd path from Variables)
Unlocks full Object-Oriented Programming in `.java` files: classes, fields, constructors, `this`, `new`, `interface` contracts, `extends` / `super(...)` constructor chaining, local object method dispatch (`bot.score()`), streams, and live SQLite queries via `FarmDB` and JDBC `DriverManager`.

## 2. Tri-Language Capstone: Java + R + SQL (`polyglot_java_r_sql`)
Bridges all three languages seamlessly:
- From **Java**: call `RBridge.sqlPlot(title, sql)`, `RBridge.barplot(...)`, `RBridge.evalLm(sql)`, or share live state via `Polyglot.publish(channel, key, value)` / `Polyglot.fetch(...)`.
- From **R**: use idiomatic `library(DBI)`, `library(RSQLite)`, `data.frame(...)`, `dbConnect(SQLite(), ":memory:")`, `sql_plot(title, sql)`, `java_publish(...)`, and `java_fetch(...)`.
- From **SQL**: run relational `JOIN`, `WHERE`, `GROUP BY`, `ORDER BY`, `LIMIT`, `INSERT`, `UPDATE`, `DELETE`, and `CREATE TABLE` queries against all 12 live farm tables (`world_state`, `drones`, `crops`, `planting_costs`, `grounds`, `polyculture_rules`, `hats`, `player_resources`, `farm_tiles`, `upgrades`, `harvest_log`, `polyglot_bus`), and plot any query directly in RStudio with one click.

## 3. Native Top-Right HUD Buttons & Full-Screen Studios
Three native HUD buttons sit directly beside `+` (New File), `i` (Info), and Upgrade, each with its shortcut shown on tooltip:
- **`++` — VS Code Editor (`F6`)**: Full-screen native uGUI workspace inspired by VS Code (`microsoft/vscode`) with Activity Bar, Explorer (`Ctrl+B`), Workspace Search, Bundled Language Extensions, Multi-File Tabs, Command Palette (`Ctrl+Shift+P`), Quick Open (`Ctrl+P`), Problems/Output panel, and Status Bar.
- **`R` — RStudio Workbench (`F8`)**: Authentic 4-pane native uGUI layout inspired by Posit RStudio (`rstudio/rstudio`) — Top-Left Source, Bottom-Left Interactive R Console, Top-Right Environment/History/Connections, and Bottom-Right Plots/Data Viewer/Packages (`Ctrl+1/2/4/5/8`, `Ctrl+Enter`, `Alt+-` `<-`, `Ctrl+Shift+M` `|>`).
- **`SQL` — Beekeeper Studio (`F7`)**: Native uGUI SQLite client inspired by Beekeeper Studio (`beekeeper-studio/beekeeper-studio`) with Connection & Schema Sidebar across all 12 live game tables, Saved Queries, Multi-Tab SQL Editor, Results Data Grid, Structure view, Query History, and 1-click Plot in RStudio.

## 4. Smart Editing, Native Info Language Button & Offline Mode
- **Auto-Closing & Auto-Deleting Brackets**: Typing `(`, `{`, `[`, `"`, or `'` automatically inserts the matching closer (and skips duplicate closers), and deleting an opening bracket/quote with Backspace deletes its matching closer too across every native code window and the VS Code screen.
- **Native Info Window Language Button (`F9`)**: Cloned directly beside the Back button inside any Info Window using the game's own button system so you can switch documentation language independently of the default language (Shift+click resets to Auto).
- **Offline Mod Guard**: All Steam leaderboards, score uploads, stats/achievement syncing, and outbound network requests are disabled while the mod is active.
