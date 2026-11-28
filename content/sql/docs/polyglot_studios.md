# SQLite Studio, Beekeeper & Polyglot Pipelines

JavaFarmer writes a live, real **SQLite 3** database (`farm.sqlite`) inside your active save folder and lets you query it from `.sql` files, **Beekeeper Studio**, **RStudio**, and **Java**.

## Native In-Game Buttons

- **`SQL`** (top-right bar) — Open or dock **Beekeeper Studio** connected directly to `farm.sqlite`.
- **`R`** (top-right bar) — Open **RStudio Desktop** with `tidyverse` + `DBI`/`RSQLite` ready.
- **`++`** (top-right bar) — Open **Visual Studio Code** with all 13 official language extensions (`alexcvzz.vscode-sqlite`, `mtxr.sqltools`, `mtxr.sqltools-driver-sqlite`, and more).
- **`Pipeline`** (top-right bar) — Execute `pipeline.sql` → `pipeline.R` → `pipeline.java` sequentially.
- **Info Language Button** (beside Back) — Switch documentation language anytime.

## All 19 Live `farm.sqlite` Tables

- `world_state`, `drones`, `crops`, `planting_costs`, `grounds`, `polyculture_rules`, `hats`, `player_resources`, `upgrades`
- `farm_tiles` — `(x, y, ground, crop, growth_pct, water_level, is_ready, petals, companion_crop, companion_x, companion_y)`
- `sunflowers` — `(x, y, petals, rank_desc, is_max_bonus)`
- `pumpkin_patches` — `(patch_id, min_x, min_y, width, height, tile_count, is_square, all_ready)`
- `maze_grid` — `(x, y, cell_type, is_treasure, is_hedge)`
- `dino_state` — `(entity_type, x, y, tail_length)`
- `drone_traffic` — `(x, y, visits)`
- `resource_history` — `(minute_index, resource, amount, delta_per_min)`
- `drone_actions` — `(seq, drone_id, action, x, y, detail)`
- `harvest_log` & `polyglot_bus`

## Persistent `CREATE VIEW`, CTEs & Window Functions

Save reusable SQL views directly from `.sql` scripts or Beekeeper Studio — they persist across restarts in `.javafarmer/custom_sql.json` and are written into `sqlite_master`:

`CREATE OR REPLACE VIEW v_ready_sunflowers AS
WITH ranked AS (
  SELECT x, y, petals,
         RANK() OVER (ORDER BY petals DESC) AS rnk
  FROM sunflowers
)
SELECT * FROM ranked WHERE rnk = 1;`

Every sync also updates CSV and JSON files in `<save>/exports/<table>.csv` and `<save>/exports/<table>.json`.
