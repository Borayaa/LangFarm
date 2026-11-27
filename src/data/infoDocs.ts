import { Language } from '../types/game';

export interface InfoTopic {
  id: string;
  title: string;
  summary: string;
  sections: {
    heading: string;
    body: string;
    code?: string;
    exampleFileName?: string;
  }[];
}

export const LANGUAGE_LABELS: Record<Language, { name: string; ext: string; tagline: string }> = {
  python: {
    name: 'Python',
    ext: '.py',
    tagline: 'Base game scripting language for rapid drone sweeps',
  },
  java: {
    name: 'Java',
    ext: '.java',
    tagline: 'Full OOP with classes, constructors, inheritance, objects, and interfaces',
  },
  r: {
    name: 'R',
    ext: '.R',
    tagline: 'RStudio-grade statistics, data frames, linear models, and interactive plots',
  },
  sql: {
    name: 'SQL (SQLite)',
    ext: '.sql',
    tagline: 'Cloudflare D1-style relational queries over live game tables',
  },
};

export const INFO_DOCS_BY_LANGUAGE: Record<Language, InfoTopic[]> = {
  python: [
    {
      id: 'getting-started',
      title: 'Getting Started',
      summary: 'Write .py scripts to move your drone, till soil, plant crops, and harvest resources.',
      sections: [
        {
          heading: 'Core Drone Loop',
          body: 'Use built-in functions directly at top level. Check can_harvest() before harvesting, call till() for crops requiring Soil, and advance across the grid with move(North/East/South/West).',
          exampleFileName: 'py_quickstart.py',
          code: `for i in range(get_world_size()):
    if can_harvest():
        harvest()
    if get_ground_type() != Grounds.Soil:
        till()
    plant(Entities.Carrot)
    move(North)`,
        },
      ],
    },
    {
      id: 'farm-api',
      title: 'Farm API Reference',
      summary: 'Standard Python functions exposed to every .py script.',
      sections: [
        {
          heading: 'Movement & Tile Inspection',
          body: 'move(North | South | East | West) shifts the drone with toroidal wrap-around. Use get_pos_x(), get_pos_y(), get_world_size(), get_ground_type(), and get_entity_type() to inspect your tile.',
          code: `size = get_world_size()
x = get_pos_x()
y = get_pos_y()
print("Drone at", x, y, "on", get_ground_type())`,
        },
        {
          heading: 'Harvesting, Planting & Inventory',
          body: 'harvest() collects mature crops (growth == 100%). plant(Entities.Carrot) deducts 2 Hay and 2 Wood on tilled Soil. num_items(Items.Hay) returns your current stockpile.',
          code: `print("Hay:", num_items(Items.Hay))
print("Grass yield:", get_yield(Entities.Grass))`,
        },
      ],
    },
    {
      id: 'crops-yields',
      title: 'Crops, Costs & Yields',
      summary: 'Resource costs to plant and harvest multipliers once upgrades unlock.',
      sections: [
        {
          heading: 'Key Economy Rules',
          body: 'Grass grows freely on Grassland and yields 1 Hay base, rising to 10 Hay once Grass Yield Mastery is unlocked. Carrots require Soil and cost 2 Hay + 2 Wood per seed. Pumpkins cost 4 Carrots; Sunflowers cost 2 Carrots and produce Power.',
          code: `# Plant Carrots only when Hay >= 2 and Wood >= 2
if num_items(Items.Hay) >= 2:
    if num_items(Items.Wood) >= 2:
        if get_ground_type() != Grounds.Soil:
            till()
        plant(Entities.Carrot)`,
        },
      ],
    },
    {
      id: 'advanced',
      title: 'Multi-Language Interop',
      summary: 'Combine Python automation with SQLite telemetry and RStudio charts.',
      sections: [
        {
          heading: 'Inspecting Python Harvests in SQL & R',
          body: 'Every harvest() call from a .py file logs directly into the SQLite harvest_log table with language = "python". Open SQL Studio or run a .R script to compare Python vs Java yields.',
          code: `# After running a Python sweep, switch to SQL Studio:
# SELECT language, SUM(amount) FROM harvest_log GROUP BY language;`,
        },
      ],
    },
  ],

  java: [
    {
      id: 'getting-started',
      title: 'Getting Started (Full OOP)',
      summary: 'JavaFarmer supports full object-oriented Java: interfaces, classes, constructors, extends/super, objects, and polymorphism.',
      sections: [
        {
          heading: 'Classes, Constructors & Objects',
          body: 'Define custom classes with fields and constructors using this.field, instantiate objects with new, and execute from public static void main(String[] args).',
          exampleFileName: 'JavaOopDemo.java',
          code: `class FieldWorker {
    private String role;
    private int cropsPlanted;

    public FieldWorker(String role) {
        this.role = role;
        this.cropsPlanted = 0;
    }

    public void workTile(Entity crop) {
        if (Farm.canHarvest()) {
            Farm.harvest();
        }
        if (Farm.getGroundType() != Ground.Soil) {
            Farm.till();
        }
        if (Farm.plant(crop)) {
            this.cropsPlanted++;
        }
    }

    public String summary() {
        return this.role + " planted " + this.cropsPlanted + " crops";
    }
}

public class Main {
    public static void main(String[] args) {
        FieldWorker worker = new FieldWorker("CarrotSpecialist");
        for (int i = 0; i < 4; i++) {
            worker.workTile(Entity.Carrot);
            Farm.move(Direction.East);
        }
        System.out.println(worker.summary());
    }
}`,
        },
      ],
    },
    {
      id: 'farm-api',
      title: 'Java Farm.* API',
      summary: 'Strongly typed static methods and enum constants for farm automation.',
      sections: [
        {
          heading: 'Farm Class & Enum Constants',
          body: 'Use Farm.harvest(), Farm.till(), Farm.plant(Entity.Carrot), Farm.move(Direction.North), Farm.canHarvest(), Farm.getPosX(), Farm.getPosY(), Farm.getWorldSize(), Farm.getGroundType(), Farm.numItems(Item.Hay), and Farm.getYield(Entity.Grass).',
          code: `int hay = Farm.numItems(Item.Hay);
int wood = Farm.numItems(Item.Wood);
int grassYield = Farm.getYield(Entity.Grass);
System.out.println("Hay=" + hay + " Wood=" + wood + " GrassYield=" + grassYield);`,
        },
      ],
    },
    {
      id: 'crops-yields',
      title: 'Interfaces & Polymorphism',
      summary: 'Enforce compile-time interface contracts across specialized farming strategies.',
      sections: [
        {
          heading: 'Implementing Interfaces with Contract Checking',
          body: 'Declare an interface and implement it across multiple classes. JavaFarmer validates that every implementing class provides all interface methods before execution, and dispatches calls polymorphically through interface-typed variables.',
          exampleFileName: 'PolymorphicFarm.java',
          code: `interface CropStrategy {
    void apply();
    String getLabel();
}

class GrassStrategy implements CropStrategy {
    public void apply() {
        if (Farm.canHarvest()) Farm.harvest();
    }
    public String getLabel() {
        return "Grass (yield=" + Farm.getYield(Entity.Grass) + ")";
    }
}

class CarrotStrategy implements CropStrategy {
    public void apply() {
        if (Farm.canHarvest()) Farm.harvest();
        if (Farm.getGroundType() != Ground.Soil) Farm.till();
        Farm.plant(Entity.Carrot);
    }
    public String getLabel() {
        return "Carrot (cost=2 Hay + 2 Wood)";
    }
}

public class Main {
    public static void main(String[] args) {
        CropStrategy s1 = new GrassStrategy();
        CropStrategy s2 = new CarrotStrategy();
        s1.apply();
        Farm.move(Direction.South);
        s2.apply();
        System.out.println("Ran: " + s1.getLabel() + " & " + s2.getLabel());
    }
}`,
        },
      ],
    },
    {
      id: 'advanced',
      title: 'Inheritance, super() & Collections',
      summary: 'Share behavior across agent hierarchies using extends, super(), instanceof, and ArrayList.',
      sections: [
        {
          heading: 'Base Agent & Subclass Chaining',
          body: 'Use extends to inherit fields and methods, call super(...) inside subclass constructors, check runtime types with instanceof, and collect telemetry in new ArrayList<String>().',
          code: `ArrayList<String> log = new ArrayList<String>();
log.add("Tile(" + Farm.getPosX() + "," + Farm.getPosY() + ")");
System.out.println("Logged entries: " + log.size());`,
        },
        {
          heading: 'SQL Integration (JDBC & FarmDB)',
          body: 'Query the live SQLite game database directly from Java using standard JDBC (DriverManager.getConnection("jdbc:sqlite:farm.db"), Statement, PreparedStatement, ResultSet) or the concise FarmDB.query() / FarmDB.scalar() helpers.',
          exampleFileName: 'JavaSqlPlanner.java',
          code: `public class Main {
    public static void main(String[] args) {
        Connection conn = DriverManager.getConnection("jdbc:sqlite:farm.db");
        PreparedStatement ps = conn.prepareStatement(
            "SELECT resource_name, cost_amount FROM planting_costs WHERE crop_id = ?"
        );
        ps.setString(1, "Carrot");
        ResultSet rs = ps.executeQuery();
        while (rs.next()) {
            System.out.println(rs.getString("resource_name") + ": " + rs.getInt("cost_amount"));
        }
        int grassYield = FarmDB.scalar("SELECT current_yield FROM crops WHERE id = 'Grass'");
        System.out.println("Current Grass yield = " + grassYield);
    }
}`,
        },
      ],
    },
  ],

  r: [
    {
      id: 'getting-started',
      title: 'Getting Started (RStudio)',
      summary: 'Analyze live farm SQLite tables, fit statistical models, and render interactive plots in the RStudio window.',
      sections: [
        {
          heading: 'Vectors, Data Frames & SQLite Bridge',
          body: 'Use <- for assignment, c() for vectors, 1-based indexing v[1], and farm_table() or farm_sql() to pull live game data straight into an R data.frame.',
          exampleFileName: 'r_quickstart.R',
          code: `crops <- farm_table("crops")
inv <- farm_table("player_resources")

# Inspect summary statistics
summary(crops$current_yield)
mean(inv$amount)

# Render a live barplot in the RStudio Plots pane
barplot(
  inv$amount,
  names.arg = inv$resource_name,
  main = "Current Resource Stockpile",
  col = "#2563EB"
)`,
        },
      ],
    },
    {
      id: 'farm-api',
      title: 'RStudio Plots & ggplot2',
      summary: 'Full plotting toolkit: barplot(), plot(), hist(), boxplot(), and layered ggplot2 charts.',
      sections: [
        {
          heading: 'Layered Grammar of Graphics',
          body: 'Compose ggplot(df, aes(x = ..., y = ...)) with geom_bar(), geom_line(), geom_point(), or geom_area(), plus labs(title, x, y). All plots are saved in the RStudio plot history stack with Back/Next navigation and SVG export.',
          exampleFileName: 'r_ggplot_demo.R',
          code: `costs <- farm_sql("
  SELECT c.name, SUM(p.cost_amount) AS total_seed_cost, c.current_yield
  FROM crops c
  LEFT JOIN planting_costs p ON c.id = p.crop_id
  GROUP BY c.id
")

ggplot(costs, aes(x = name, y = current_yield)) +
  geom_bar(fill = "#F6821F") +
  labs(title = "Current Yield by Crop", x = "Crop", y = "Yield")`,
        },
      ],
    },
    {
      id: 'crops-yields',
      title: 'Statistics & Linear Models',
      summary: 'Run summary(), sd(), cor(), and lm(y ~ x) regression directly on farm metrics.',
      sections: [
        {
          heading: 'Fitting Linear Models (stats::lm)',
          body: 'Pass a formula y ~ x and data = df to lm(). Inspect coefficients and R-squared in the Console and Environment pane, and click any data.frame in Environment to open RStudio Data Viewer.',
          code: `crops <- farm_table("crops")
fit <- lm(current_yield ~ growth_seconds, data = crops)
summary(fit)
cor(crops$growth_seconds, crops$current_yield)`,
        },
      ],
    },
    {
      id: 'advanced',
      title: 'Interactive R Console & Drone Control',
      summary: 'Call harvest(), plant(), till(), and move() from R or run quick one-liners in the RStudio Console.',
      sections: [
        {
          heading: 'Combining R Automation & Live Charts',
          body: 'R scripts can control the drone directly with harvest(), till(), plant("Carrot"), and move("East") while simultaneously plotting updated resource distributions.',
          code: `if (can_harvest()) harvest()
move("East")
hist(c(1, 2, 5, 10, 12, 18, 25), main = "Yield Distribution", col = "#0284C7")`,
        },
        {
          heading: 'DBI & RSQLite SQL Integration',
          body: 'Connect to the live game SQLite engine with DBI::dbConnect(RSQLite::SQLite(), ":memory:"), inspect tables via dbListTables(con) / dbReadTable(con, "crops"), and run full SQL JOINs into R data frames using dbGetQuery(con, sql) or farm_sql(sql).',
          exampleFileName: 'r_dbi_sql.R',
          code: `library(DBI)
library(RSQLite)

con <- DBI::dbConnect(RSQLite::SQLite(), ":memory:")
dbListTables(con)

df <- DBI::dbGetQuery(con, "
  SELECT c.name, p.resource_name, p.cost_amount, c.current_yield
  FROM crops c
  JOIN planting_costs p ON c.id = p.crop_id
  WHERE c.name = 'Carrot'
")
print(df)
dbDisconnect(con)`,
        },
      ],
    },
  ],

  sql: [
    {
      id: 'getting-started',
      title: 'Getting Started (SQLite & D1)',
      summary: 'Run real SQLite3 queries in .sql files or inside the Cloudflare D1-styled floating SQL Studio.',
      sections: [
        {
          heading: 'Querying Crop Costs & Player Inventory',
          body: 'Every farm change—planting Carrots (2 Hay + 2 Wood), harvesting Grass (1 Hay base, 10 Hay upgraded), or unlocking upgrades—syncs into real SQLite tables automatically.',
          exampleFileName: 'sql_carrot_check.sql',
          code: `-- Inspect Carrot planting costs and how many seeds you can afford
SELECT
  c.name AS crop,
  p.resource_name,
  p.cost_amount,
  r.amount AS owned,
  (r.amount / p.cost_amount) AS max_seeds
FROM crops c
JOIN planting_costs p ON c.id = p.crop_id
JOIN player_resources r ON p.resource_name = r.resource_name
WHERE c.name = 'Carrot';`,
        },
      ],
    },
    {
      id: 'farm-api',
      title: 'Game Database Schema',
      summary: 'Six live relational SQLite tables with Primary and Foreign Keys.',
      sections: [
        {
          heading: 'Core Tables',
          body: 'crops (base_yield, current_yield, upgraded_yield, growth_seconds, requires_tilled), planting_costs (FK crop_id -> crops.id), player_resources (amount, unit_value, total_harvested), farm_tiles (x, y, ground_type, crop_id, growth_pct, is_ready, petals), upgrades (track, tier, unlocked, cost_resource, cost_amount), and harvest_log (tick, crop_id, amount, language).',
          code: `-- Cloudflare D1 shorthand to list all tables and views:
/tables`,
        },
      ],
    },
    {
      id: 'crops-yields',
      title: 'Yields, Upgrades & Window Functions',
      summary: 'Rank crops by yield-per-second and verify upgrade boosts in real time.',
      sections: [
        {
          heading: 'CTEs & Ranking Analytics',
          body: 'Unlock Grass Yield Mastery in the Upgrades window, then re-run this query to see Grass jump from 1 Hay to 10 Hay immediately.',
          exampleFileName: 'sql_yield_rank.sql',
          code: `WITH yield_rates AS (
  SELECT
    name,
    yield_resource,
    base_yield,
    current_yield,
    ROUND(1.0 * current_yield / growth_seconds, 2) AS yield_per_tick
  FROM crops
)
SELECT
  RANK() OVER (ORDER BY yield_per_tick DESC) AS rank_num,
  name,
  yield_resource,
  base_yield,
  current_yield,
  yield_per_tick
FROM yield_rates;`,
        },
      ],
    },
    {
      id: 'advanced',
      title: 'Custom Tables, Views & ERD',
      summary: 'Create your own SQLite tables and views inside the live database and visualize relationships in D1 Studio.',
      sections: [
        {
          heading: 'Persistent Views & Schema Explorer',
          body: 'You can run CREATE VIEW or CREATE TABLE statements in .sql files or the D1 Console. New tables and views immediately appear in the Cloudflare D1 left sidebar and ERD visualizer.',
          code: `CREATE VIEW IF NOT EXISTS ready_value AS
SELECT
  t.x, t.y, t.crop_id, c.current_yield,
  (c.current_yield * r.unit_value) AS gold_equiv
FROM farm_tiles t
JOIN crops c ON t.crop_id = c.id
JOIN player_resources r ON c.yield_resource = r.resource_name
WHERE t.is_ready = 1;

SELECT * FROM ready_value ORDER BY gold_equiv DESC;`,
        },
      ],
    },
  ],
};
