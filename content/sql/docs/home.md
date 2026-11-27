# SQL (SQLite) & Cloudflare D1 Studio

Welcome to **JavaFarmer SQL**! Write `.sql` files directly in *The Farmer Was Replaced* and explore live game data inside the floating **Cloudflare D1 Studio** window (press **F7** anytime).

## Live SQLite Tables

Every tick and upgrade stays synced with these relational SQLite tables:

- `crops` — crop definitions, `base_yield`, `current_yield` (e.g. Grass = `1` Hay base, `10` Hay once upgraded), `upgraded_yield`, `growth_seconds`, `requires_tilled`.
- `planting_costs` — exact per-seed planting costs (`Carrot` = `2 Hay` + `2 Wood`, `Pumpkin` = `4 Carrot`, `Sunflower` = `2 Carrot` + `2 Wood`).
- `player_resources` — your live inventory (`Hay`, `Wood`, `Carrot`, `Pumpkin`, `Power`, `Cactus`, `Gold`, `Water`).
- `farm_tiles` — live `(x, y)` coordinates, ground type, crop, growth %, water level, and `is_ready`.
- `upgrades` — unlock tree nodes across Farm, Java OOP, R/RStudio, and SQL/D1.
- `harvest_log` — historical harvests tagged by language.

## Quick Queries

Check how many Carrots you can plant right now:

`SELECT c.name AS crop, p.resource_name, p.cost_amount, r.amount AS owned
FROM crops c
JOIN planting_costs p ON c.id = p.crop_id
JOIN player_resources r ON p.resource_name = r.resource_name
WHERE c.name = 'Carrot';`

Compare base vs upgraded harvest yields (Grass jumps `1 -> 10` after unlocking Grass Yield):

`SELECT name, yield_resource, base_yield, current_yield
FROM crops
ORDER BY current_yield DESC;`

## SQL Integration in Java & R

- **From Java (`.java`)**: use `FarmDB.query("SELECT ...")`, `FarmDB.scalarNumber("SELECT current_yield FROM crops WHERE id = 'Grass'")`, or JDBC `DriverManager.getConnection("jdbc:sqlite:farm.db")`.
- **From R (`.R`)**: use `r_db_get_query(con, "SELECT ...")` / `r_farm_sql("SELECT ...")` to pull SQLite results straight into the **RStudio Workbench** (**F8**) Data Viewer and Plots panes.

## Hotkeys

- **F7** — Toggle Cloudflare D1 SQLite Studio floating window
- **F8** — Toggle RStudio Workbench (Plots, Environment, Data Viewer & Console)
- **F9** — Toggle / pin Info Window Language Picker (auto-appears whenever an Info Window is open)

## {{@table_of_contents_section_general_info}}
[External Editor](docs/external_editor.md)      [First Program](docs/first_program.md)      [Getting Started](docs/getting_started.md)      [Loading Backups](docs/backup.md)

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
