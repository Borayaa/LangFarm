# SQL (SQLite) & Cloudflare D1 Studio

Welcome to **JavaFarmer SQL**! You can now write `.sql` files directly in *The Farmer Was Replaced* and explore live game data inside the floating **Cloudflare D1 Studio** window (press **F7** anytime).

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

```sql
SELECT
  c.name AS crop,
  p.resource_name AS cost_resource,
  p.cost_amount AS required_per_seed,
  r.amount AS player_has,
  (r.amount / p.cost_amount) AS max_plantable
FROM crops c
JOIN planting_costs p ON c.id = p.crop_id
JOIN player_resources r ON p.resource_name = r.resource_name
WHERE c.name = 'Carrot';
```

Compare base vs upgraded harvest yields (Grass jumps `1 -> 10` after unlocking Grass Yield):

```sql
SELECT name, yield_resource, base_yield, current_yield
FROM crops
ORDER BY current_yield DESC;
```

## SQL Integration in Java & R

- **From Java (`.java`)**: use `FarmDB.query("SELECT ...")`, `FarmDB.scalarNumber("SELECT current_yield FROM crops WHERE id = 'Grass'")`, or JDBC `DriverManager.getConnection("jdbc:sqlite:farm.db")`.
- **From R (`.R`)**: use `r_db_get_query(con, "SELECT ...")` / `farm_sql("SELECT ...")` to pull SQLite results straight into the **RStudio Workbench** (**F8**) Data Viewer and Plots panes.

## Hotkeys

- **F7** — Toggle Cloudflare D1 SQLite Studio floating window
- **F8** — Toggle RStudio Workbench (Plots, Environment, Data Viewer & Console)
- **F9** — Toggle Info Window Language Picker (read docs in Java, Python, R, SQL, C, C++, C#, Rust, Zig, or JS)
