# Polyglot Studios, Live SQLite & Tidyverse

JavaFarmer integrates **Visual Studio Code** (with all 13 official language extensions), **RStudio Desktop** (with **tidyverse**, **DBI**, **RSQLite**, and **jsonlite**), and **Beekeeper Studio** directly inside *The Farmer Was Replaced*.

## Native In-Game Buttons

All studio tools open from native game buttons — no keyboard shortcuts are required:

- **`++`** (top-right bar) — Open or dock **Visual Studio Code** on your active save folder, with live IntelliSense stubs in `.javafarmer/stubs/`, auto-synced diagnostics, and Run/Stop/Pipeline tasks in `.vscode/tasks.json`.
- **`R`** (top-right bar) — Open or dock **RStudio Desktop** pre-connected to `farm.sqlite` with `tidyverse` loaded via `.Rprofile`.
- **`SQL`** (top-right bar) — Open or dock **Beekeeper Studio** connected directly to your live `farm.sqlite` database.
- **`Pipeline`** (top-right bar) — Run a chained **SQL → R → Java** polyglot workflow in sequence (`pipeline.sql` → `pipeline.R` → `pipeline.java`).
- **Info Language Button** (beside the Back button inside this Info window) — Switch documentation language between Java, R, SQL, Python, C#, C++, C, Rust, Zig, and JS.

Configure **Format on Save**, **Studio Embed Mode** (Embedded / Side-by-Side / External), **Studio Sync Interval**, and **Install Studios + Tidyverse** in **Mods → JavaFarmer**.

## Live `farm.sqlite` Schema (19 Tables)

Your active save folder continuously exports a real SQLite 3 database (`farm.sqlite`) plus CSV/JSON snapshots (`exports/<table>.csv` and `exports/<table>.json`):

- **Core World**: `world_state`, `drones`, `crops`, `planting_costs`, `grounds`, `polyculture_rules`, `hats`, `player_resources`, `upgrades`
- **Live Grid & Companions**: `farm_tiles` (including `companion_crop`, `companion_x`, `companion_y`)
- **Advanced Mechanics**: `sunflowers` (petal ranking + `is_max_bonus`), `pumpkin_patches` (contiguous square detection), `maze_grid` (hedge/treasure cells), `dino_state` (dinosaur & apple positions)
- **Live Telemetry**: `drone_traffic` (per-tile heat counts), `resource_history` (per-minute resource delta), `drone_actions` (recent action log), `harvest_log`, `polyglot_bus`

Custom SQL views created with `CREATE VIEW` or `CREATE OR REPLACE VIEW` persist across restarts in `.javafarmer/custom_sql.json` and appear natively in Beekeeper Studio and RStudio.

## SQL CTEs & Window Functions

`.sql` scripts and `FarmDB.query(...)` support multi-CTE `WITH` clauses and window functions (`ROW_NUMBER`, `RANK`, `DENSE_RANK`, `LAG`, `LEAD`, `SUM/AVG/COUNT/MIN/MAX ... OVER (PARTITION BY ... ORDER BY ...)`):

`WITH ready AS (
  SELECT x, y, crop, petals
  FROM farm_tiles
  WHERE is_ready = 1
)
SELECT x, y, crop,
       ROW_NUMBER() OVER (PARTITION BY crop ORDER BY petals DESC) AS rn
FROM ready;`

## R + Tidyverse & Two-Way Bridge

Both the in-game `.R` compiler and bundled RStudio support native `|>` and `%>%` pipes along with `tidyverse` verbs (`tibble`, `filter`, `mutate`, `arrange`, `group_by`, `summarise`, `select`, `count`, `slice_head`, `pull`):

`library(tidyverse)
farm_tiles() |>
  filter(is_ready == 1) |>
  group_by(crop) |>
  summarise(n = n(), avg_water = mean(water_level)) |>
  arrange(desc(n))`

Send decisions back into your running drones, highlight 3D farm tiles, or pin a plot inside the HUD:

- `farm_send("strategy", "next_crop", "Sunflower")` — writes to `.javafarmer/polyglot_writeback.json` → live `polyglot_bus` table.
- `farm_highlight(x, y, "#22c55e", "target")` — draws 3D highlight markers directly on the farm grid.
- `farm_save_plot(p)` — saves `plots/latest.png` and displays it in the collapsible in-game R Plot HUD.

## Java OOP, Streams & Polyglot

`.java` scripts support classes, records, enums, interfaces, generics, `Optional`, `StringBuilder`, `Comparator.comparing`, method references (`Type::method`), `Stream` pipelines (`.stream().filter(...).map(...).sorted(...).toList()`), `FarmDB.query(...)`, and `Polyglot.get("strategy", "next_crop")`.
