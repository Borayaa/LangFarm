# SQL (SQLite) & Beekeeper Studio

Welcome to **JavaFarmer SQL**! Write `.sql` files directly in *The Farmer Was Replaced* and explore live game data inside **Beekeeper Studio** using the native **`SQL`** top-right button.

## Live SQLite Tables (19 Tables)

Every sync keeps `farm.sqlite` (and `exports/*.csv` / `exports/*.json`) updated with these live relational tables:

- `crops` — crop definitions, `base_yield`, `current_yield` (e.g. Grass = `1` Hay base, `10` Hay once upgraded), `upgraded_yield`, `growth_seconds`, `requires_tilled`.
- `planting_costs` — exact per-seed planting costs (`Carrot` = `2 Hay` + `2 Wood`, `Pumpkin` = `4 Carrot`, `Sunflower` = `2 Carrot` + `2 Wood`).
- `player_resources` — your live inventory (`Hay`, `Wood`, `Carrot`, `Pumpkin`, `Power`, `Cactus`, `Gold`, `Water`).
- `farm_tiles` — live `(x, y)` coordinates, ground type, crop, growth %, water level, `is_ready`, `petals`, and polyculture `companion_crop`, `companion_x`, `companion_y`.
- `sunflowers`, `pumpkin_patches`, `maze_grid`, `dino_state` — live puzzle, petal ranking, contiguous patch, maze, and dinosaur telemetry.
- `drone_traffic`, `resource_history`, `drone_actions`, `drones`, `world_state`, `grounds`, `polyculture_rules`, `hats`, `upgrades`, `harvest_log`, `polyglot_bus`.

## Quick Queries (CTEs, Window Functions & Persistent Views)

Check how many Carrots you can plant right now:

`SELECT c.name AS crop, p.resource_name, p.cost_amount, r.amount AS owned
FROM crops c
JOIN planting_costs p ON c.id = p.crop_id
JOIN player_resources r ON p.resource_name = r.resource_name
WHERE c.name = 'Carrot';`

Rank ready sunflowers with a `WITH` CTE and `ROW_NUMBER()` window function:

`WITH ready AS (
  SELECT x, y, petals FROM sunflowers
)
SELECT x, y, petals,
       ROW_NUMBER() OVER (ORDER BY petals DESC) AS rank_desc
FROM ready;`

Save reusable views with `CREATE OR REPLACE VIEW my_view AS SELECT ...` — views persist across restarts and appear in Beekeeper Studio and RStudio.

## SQL Integration in Java & R

- **From Java (`.java`)**: use `FarmDB.query("SELECT ...")`, `FarmDB.scalarNumber("SELECT current_yield FROM crops WHERE id = 'Grass'")`, or JDBC `DriverManager.getConnection("jdbc:sqlite:farm.db")`.
- **From R (`.R`)**: use `tidyverse` pipes (`|>` / `%>%`) with `farm_query("SELECT ...")` and `r_farm_sql("SELECT ...")` inside embedded **RStudio Desktop**.

## Native Studio Buttons

- **`++`** — Open Visual Studio Code (with all 13 official language extensions)
- **`R`** — Open RStudio Desktop (preloaded with `tidyverse`, `DBI`, `RSQLite`, and `jsonlite`)
- **`SQL`** — Open Beekeeper Studio connected to `farm.sqlite`
- **`Pipeline`** — Run `pipeline.sql` → `pipeline.R` → `pipeline.java`
- **Info Language Button** (beside Back) — Switch Info Window language

## {{@table_of_contents_section_general_info}}
[External Editor](docs/external_editor.md)      [Polyglot & Studios](docs/polyglot_studios.md)      [First Program](docs/first_program.md)      [Getting Started](docs/getting_started.md)      [Loading Backups](docs/backup.md)

## {{@table_of_contents_section_unlocks}}
{{unlocksTOC}}

## {{@table_of_contents_section_builtins}}
{{builtinsTOC}}

## {{@table_of_contents_section_items}}
{{itemsTOC}}

## {{@table_of_contents_section_entities}}
{{entitiesTOC}}

## {{@table_of_contents_section_grounds}}
{{groundsTOC}}
