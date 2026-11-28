# RStudio, Tidyverse & Live SQLite Bridge

JavaFarmer brings full **R + Tidyverse** analytics into *The Farmer Was Replaced* — both inside the in-game `.R` compiler and inside embedded **RStudio Desktop**.

## Native In-Game Buttons

- **`R`** (top-right bar) — Open or dock **RStudio Desktop** with `tidyverse`, `DBI`, `RSQLite`, and `jsonlite` preloaded from `.Rprofile`.
- **`++`** (top-right bar) — Open **Visual Studio Code** with all 13 official language extensions (including `REditorSupport.r`).
- **`SQL`** (top-right bar) — Open **Beekeeper Studio** on your live `farm.sqlite` database.
- **`Pipeline`** (top-right bar) — Run `pipeline.sql` → `pipeline.R` → `pipeline.java` in one click.
- **Info Language Button** (beside Back) — Switch Info Window language anytime.

## Tidyverse Pipes & Verbs (In-Game & RStudio)

Use standard `|>` or `%>%` pipes with `tibble`, `filter`, `mutate`, `arrange`, `group_by`, `summarise`, `select`, `count`, `distinct`, `slice_head`, `slice_tail`, `pull`, `desc`, and `ggplot(...) + geom_*()`:

`library(tidyverse)

top_sunflowers <- farm_sunflowers() |>
  filter(is_max_bonus == 1) |>
  arrange(desc(petals)) |>
  slice_head(n = 5)

farm_send("sunflower", "best_x", top_sunflowers$x[1])
farm_send("sunflower", "best_y", top_sunflowers$y[1])`

## Live RStudio Helper Functions (`.Rprofile`)

RStudio automatically loads helpers for all 19 live `farm.sqlite` tables:

- `farm_tables()` — list every table and saved custom `CREATE VIEW` in `farm.sqlite`
- `farm_query("SELECT ...")` — run any SQL query (including `WITH` CTEs and Window Functions)
- `farm_tiles()`, `farm_resources()`, `farm_crops()`, `farm_sunflowers()`, `farm_pumpkins()`, `farm_maze()`, `farm_dino()`, `farm_traffic()`, `farm_history()`, `farm_actions()`, `farm_bus()`
- `farm_send(channel, key, value)` — send values straight into `polyglot_bus` so Java/Python drones react immediately
- `farm_highlight(x, y, color = "#3b82f6", label = "")` — render 3D tile markers on the live farm grid
- `farm_save_plot(plot_obj)` — save `plots/latest.png` and show it inside the collapsible in-game R Plot HUD

CSV and JSON exports of every table are also refreshed automatically in `<save>/exports/`.
