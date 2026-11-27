# Java OOP, RStudio, SQL D1 & Multi-IDE Workbench

This extension expands the tech tree with three integrated language tracks, a Tri-Language Java+R+SQL bridge, a multi-preset IDE Workbench, and strict modded offline protection:

## 1. Java OOP Mastery (3rd path from Variables)
Unlocks full Object-Oriented Programming in `.java` files: classes, fields, constructors, `this`, `new`, `interface` contracts, `extends` / `super(...)` constructor chaining, local object method dispatch (`bot.score()`), streams, and live SQLite queries via `FarmDB` and JDBC `DriverManager`.

## 2. Tri-Language Capstone: Java + R + SQL (`polyglot_java_r_sql`)
Bridges all three languages seamlessly:
- From **Java**: call `RBridge.sqlPlot(title, sql)`, `RBridge.barplot(...)`, `RBridge.evalLm(sql)`, or share live state via `Polyglot.publish(channel, key, value)` / `Polyglot.fetch(...)`.
- From **R**: use idiomatic `library(DBI)`, `library(RSQLite)`, `data.frame(...)`, `dbConnect(SQLite(), ":memory:")`, `sql_plot(title, sql)`, `java_publish(...)`, and `java_fetch(...)`.
- From **SQL**: run relational `JOIN`, `WHERE`, `GROUP BY`, `ORDER BY`, `LIMIT`, `INSERT`, `UPDATE`, `DELETE`, and `CREATE TABLE` queries against live farm tables (`crops`, `planting_costs`, `player_resources`, `farm_tiles`, `upgrades`, `harvest_log`, `polyglot_bus`), and plot any query directly in RStudio with one click.

## 3. Code Editor Workbench (`F6`) — IntelliJ / VS Code / LazyVim
Switch anytime in **Mods -> code editor style**, BepInEx config (`Editor.CodeEditorPreset`), or the top bar of the `F6` Workbench:
- **IntelliJ IDEA**: Darcula theme, Project Tool Window (`Alt+1`), Structure View (`Ctrl+F12`), Search Everywhere (`Shift+Shift`), Live Templates (`psvm`, `sout`, `fori`, `class`, `FarmDB`, `RBridge`), `Ctrl+D` duplicate line, `Ctrl+/` comment, `Ctrl+Alt+L` format.
- **VS Code**: Dark+ theme, Explorer (`Ctrl+B`), Quick Open (`Ctrl+P`), Command Palette (`Ctrl+Shift+P`), `Alt+Shift+F` format, `F5` run.
- **LazyVim**: TokyoNight theme, modal `NORMAL`/`INSERT`/`VISUAL`/`COMMAND` editing, Neo-tree (`<Space>e`), Telescope (`<Space>ff`), lualine statusbar, `gcc`/`dd`/`yy`/`p`, and Ex commands (`:w`, `:q`, `:run`, `:fmt`, `:r`, `:sql`, `:set ...`).
- **Auto-Closing Brackets**: Typing `(`, `{`, `[`, `"`, or `'` automatically inserts the matching closer (and skips over duplicate closers) in every code window across all languages.

## 4. Floating Tools & Offline Mode
- **F6**: IDE Workbench (IntelliJ / VS Code / LazyVim)
- **F7**: Cloudflare D1 SQLite Studio (live farm sync + 1-click Plot in RStudio)
- **F8**: RStudio Workbench (`Ctrl+1/2/4/5/8` panes, `Ctrl+Enter` run, `Alt+-` `<-`, `Ctrl+Shift+M` `|>`, Plots, Environment, Data Viewer, Console, History)
- **F9**: Multi-Language Info Window Picker (auto-docks above any open Info Window)
- **Offline Mod Guard**: All Steam leaderboards, score uploads, stats/achievement syncing, and outbound network requests are disabled while the mod is active.
