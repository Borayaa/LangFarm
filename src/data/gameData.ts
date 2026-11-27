import {
  CodeFile,
  CropDefinition,
  CropId,
  FarmTile,
  GameState,
  HarvestLogEntry,
  ResourceId,
  UpgradeNode,
} from '../types/game';

export const RESOURCE_VALUES: Record<ResourceId, number> = {
  Hay: 1,
  Wood: 2,
  Carrot: 6,
  Pumpkin: 24,
  Power: 12,
  Cactus: 40,
  Gold: 120,
  Water: 3,
};

export const CROP_DEFINITIONS: CropDefinition[] = [
  {
    id: 'Grass',
    name: 'Grass',
    yieldResource: 'Hay',
    baseYield: 1,
    upgradedYield: 10,
    upgradeId: 'grass_yield',
    growthTicks: 2,
    requiresTilled: false,
    costs: [],
    mechanic: 'Grows naturally on Grassland with zero cost. Yields 1 Hay base, or 10 Hay once Grass Yield Mastery is unlocked.',
    color: '#4D9A43',
    accentColor: '#86EFAC',
  },
  {
    id: 'Bush',
    name: 'Bush',
    yieldResource: 'Wood',
    baseYield: 2,
    upgradedYield: 8,
    upgradeId: 'wood_yield',
    growthTicks: 3,
    requiresTilled: false,
    costs: [],
    mechanic: 'Starter source of Wood on Grassland or Soil. Safe to plant densely.',
    color: '#2D6A4F',
    accentColor: '#6EE7B7',
  },
  {
    id: 'Tree',
    name: 'Tree',
    yieldResource: 'Wood',
    baseYield: 5,
    upgradedYield: 20,
    upgradeId: 'trees',
    growthTicks: 5,
    requiresTilled: false,
    costs: [],
    mechanic: 'High Wood yield. Checkerboard spacing avoids neighbor shade slowdown.',
    color: '#1B4332',
    accentColor: '#34D399',
  },
  {
    id: 'Carrot',
    name: 'Carrot',
    yieldResource: 'Carrot',
    baseYield: 1,
    upgradedYield: 6,
    upgradeId: 'carrots',
    growthTicks: 4,
    requiresTilled: true,
    costs: [
      { resource: 'Hay', amount: 2 },
      { resource: 'Wood', amount: 2 },
    ],
    mechanic: 'Requires tilled soil. Costs 2 Hay and 2 Wood per seed planted.',
    color: '#EA580C',
    accentColor: '#FDBA74',
  },
  {
    id: 'Pumpkin',
    name: 'Pumpkin',
    yieldResource: 'Pumpkin',
    baseYield: 2,
    upgradedYield: 12,
    upgradeId: 'pumpkins',
    growthTicks: 6,
    requiresTilled: true,
    costs: [{ resource: 'Carrot', amount: 4 }],
    mechanic: 'Requires tilled soil. Adjacent mature Pumpkins fuse into mega-pumpkins for multiplied output.',
    color: '#D97706',
    accentColor: '#FCD34D',
  },
  {
    id: 'Sunflower',
    name: 'Sunflower',
    yieldResource: 'Power',
    baseYield: 5,
    upgradedYield: 25,
    upgradeId: 'sunflowers',
    growthTicks: 4,
    requiresTilled: true,
    costs: [{ resource: 'Carrot', amount: 2 }],
    mechanic: 'Spawns with 7–15 petals. Harvesting the highest-petal Sunflower first grants bonus Power.',
    color: '#CA8A04',
    accentColor: '#FEF08A',
  },
  {
    id: 'Cactus',
    name: 'Cactus',
    yieldResource: 'Cactus',
    baseYield: 3,
    upgradedYield: 18,
    upgradeId: 'cacti',
    growthTicks: 5,
    requiresTilled: true,
    costs: [{ resource: 'Pumpkin', amount: 4 }],
    mechanic: 'Spawns with measurable height. Sorted rows cascade-harvest for quadratic bonuses.',
    color: '#15803D',
    accentColor: '#BBF7D0',
  },
  {
    id: 'Dinosaur',
    name: 'Dinosaur',
    yieldResource: 'Gold',
    baseYield: 4,
    upgradedYield: 24,
    upgradeId: 'polyculture',
    growthTicks: 7,
    requiresTilled: true,
    costs: [{ resource: 'Cactus', amount: 4 }],
    mechanic: 'Endgame farm relic. Yields Gold when harvested in paired companion tiles.',
    color: '#7C3AED',
    accentColor: '#DDD6FE',
  },
];

export const CROP_MAP: Record<CropId, CropDefinition> = CROP_DEFINITIONS.reduce(
  (acc, crop) => {
    acc[crop.id] = crop;
    return acc;
  },
  {} as Record<CropId, CropDefinition>
);

export const UPGRADE_NODES: UpgradeNode[] = [
  // ================= FARM CORE TRACK =================
  {
    id: 'grass_yield',
    name: 'Grass Yield Mastery',
    track: 'farm',
    tier: 1,
    maxLevel: 1,
    costResource: 'Hay',
    costAmount: 20,
    prerequisiteId: null,
    effectSummary: 'Boosts Grass harvest yield from 1 Hay to 10 Hay per tile.',
    syntaxUnlocked: 'get_yield(Entities.Grass) == 10',
  },
  {
    id: 'wood_yield',
    name: 'Bushes & Timber',
    track: 'farm',
    tier: 1,
    maxLevel: 1,
    costResource: 'Hay',
    costAmount: 30,
    prerequisiteId: null,
    effectSummary: 'Boosts Bush Wood output from 2 to 8 Wood per harvest.',
    syntaxUnlocked: 'plant(Entities.Bush)',
  },
  {
    id: 'trees',
    name: 'Orchard Trees',
    track: 'farm',
    tier: 2,
    maxLevel: 1,
    costResource: 'Wood',
    costAmount: 35,
    prerequisiteId: 'wood_yield',
    effectSummary: 'Boosts Tree harvest yield from 5 to 20 Wood with checkerboard spacing.',
    syntaxUnlocked: 'plant(Entities.Tree)',
  },
  {
    id: 'carrots',
    name: 'Carrot Agronomy',
    track: 'farm',
    tier: 2,
    maxLevel: 1,
    costResource: 'Wood',
    costAmount: 25,
    prerequisiteId: 'grass_yield',
    effectSummary: 'Boosts Carrot harvest from 1 to 6 Carrots (costs 2 Hay + 2 Wood to plant).',
    syntaxUnlocked: 'till(); plant(Entities.Carrot)',
  },
  {
    id: 'expand_farm',
    name: 'Expand Farm Grid',
    track: 'farm',
    tier: 3,
    maxLevel: 2,
    costResource: 'Carrot',
    costAmount: 20,
    prerequisiteId: 'carrots',
    effectSummary: 'Expands farm grid dimensions from 5×5 to 6×6 (and 7×7 at Lv 2).',
    syntaxUnlocked: 'get_world_size()',
  },
  {
    id: 'pumpkins',
    name: 'Mega Pumpkins',
    track: 'farm',
    tier: 3,
    maxLevel: 1,
    costResource: 'Carrot',
    costAmount: 30,
    prerequisiteId: 'carrots',
    effectSummary: 'Multiplies Pumpkin yield from 2 to 12 and enables mega-fusion.',
    syntaxUnlocked: 'plant(Entities.Pumpkin)',
  },
  {
    id: 'sunflowers',
    name: 'Solar Power Array',
    track: 'farm',
    tier: 4,
    maxLevel: 1,
    costResource: 'Pumpkin',
    costAmount: 16,
    prerequisiteId: 'pumpkins',
    effectSummary: 'Increases Sunflower Power yield from 5 to 25 and unlocks petal sorting.',
    syntaxUnlocked: 'measure() -> petals (7..15)',
  },
  {
    id: 'cacti',
    name: 'Cactus Sorting',
    track: 'farm',
    tier: 4,
    maxLevel: 1,
    costResource: 'Power',
    costAmount: 40,
    prerequisiteId: 'sunflowers',
    effectSummary: 'Boosts Cactus yield from 3 to 18 when tiles are sorted by height.',
    syntaxUnlocked: 'plant(Entities.Cactus)',
  },
  {
    id: 'polyculture',
    name: 'Polyculture Synergy',
    track: 'farm',
    tier: 5,
    maxLevel: 1,
    costResource: 'Cactus',
    costAmount: 10,
    prerequisiteId: 'cacti',
    effectSummary: 'Unlocks companion crop synergy and boosts Dinosaur Gold yield to 24.',
    syntaxUnlocked: 'get_companion()',
  },

  // ================= JAVA FULL OOP TRACK =================
  {
    id: 'java_basics',
    name: 'Java Core Runtime',
    track: 'java',
    tier: 1,
    maxLevel: 1,
    costResource: 'Hay',
    costAmount: 10,
    prerequisiteId: null,
    effectSummary: 'Unlocks .java scripts, primitive types (int, double, boolean, String), and Farm.* API.',
    syntaxUnlocked: 'int x = Farm.getPosX(); Farm.harvest();',
  },
  {
    id: 'java_control',
    name: 'Control Flow & Loops',
    track: 'java',
    tier: 2,
    maxLevel: 1,
    costResource: 'Hay',
    costAmount: 20,
    prerequisiteId: 'java_basics',
    effectSummary: 'Unlocks Java for, while, if/else, and switch statements for field traversal.',
    syntaxUnlocked: 'for (int i = 0; i < n; i++) { ... }',
  },
  {
    id: 'java_methods',
    name: 'Methods & Arrays',
    track: 'java',
    tier: 2,
    maxLevel: 1,
    costResource: 'Wood',
    costAmount: 20,
    prerequisiteId: 'java_basics',
    effectSummary: 'Unlocks reusable static methods, typed return values, and Java arrays.',
    syntaxUnlocked: 'static boolean shouldPlant(int row) { ... }',
  },
  {
    id: 'java_classes',
    name: 'Classes & Constructors',
    track: 'java',
    tier: 3,
    maxLevel: 1,
    costResource: 'Wood',
    costAmount: 30,
    prerequisiteId: 'java_control',
    effectSummary: 'Unlocks full Java class definitions, fields, this references, constructors, and new objects.',
    syntaxUnlocked: 'class CropBot { public CropBot(String c) { this.c = c; } }',
  },
  {
    id: 'java_encapsulation',
    name: 'Encapsulation & Overloading',
    track: 'java',
    tier: 3,
    maxLevel: 1,
    costResource: 'Carrot',
    costAmount: 15,
    prerequisiteId: 'java_classes',
    effectSummary: 'Unlocks private/public access modifiers, getters/setters, and overloaded constructors.',
    syntaxUnlocked: 'private int quota; public int getQuota() { return quota; }',
  },
  {
    id: 'java_interfaces',
    name: 'Interfaces & Polymorphism',
    track: 'java',
    tier: 4,
    maxLevel: 1,
    costResource: 'Carrot',
    costAmount: 25,
    prerequisiteId: 'java_classes',
    effectSummary: 'Unlocks interface contracts, implements validation, and polymorphic dispatch.',
    syntaxUnlocked: 'interface HarvestPolicy { void runStep(); }',
  },
  {
    id: 'java_inheritance',
    name: 'Inheritance & Generics',
    track: 'java',
    tier: 4,
    maxLevel: 1,
    costResource: 'Pumpkin',
    costAmount: 12,
    prerequisiteId: 'java_interfaces',
    effectSummary: 'Unlocks extends, super() constructor chaining, ArrayList<T>, and HashMap<K,V>.',
    syntaxUnlocked: 'class SmartBot extends BaseBot implements Policy { super(); }',
  },
  {
    id: 'java_streams',
    name: 'Lambdas & Stream API',
    track: 'java',
    tier: 5,
    maxLevel: 1,
    costResource: 'Power',
    costAmount: 30,
    prerequisiteId: 'java_inheritance',
    effectSummary: 'Unlocks functional lambdas and collection pipelines for farm telemetry.',
    syntaxUnlocked: 'tiles.stream().filter(t -> t.isReady()).count()',
  },
  {
    id: 'java_jdbc_sql',
    name: 'JDBC & FarmDB SQL Bridge',
    track: 'java',
    tier: 5,
    maxLevel: 1,
    costResource: 'Power',
    costAmount: 25,
    prerequisiteId: 'java_interfaces',
    effectSummary: 'Unlocks DriverManager, PreparedStatement, ResultSet, and FarmDB.query() to query live SQLite game data from Java.',
    syntaxUnlocked: 'ResultSet rs = FarmDB.query("SELECT * FROM planting_costs");',
  },

  // ================= R & RSTUDIO TRACK =================
  {
    id: 'r_vectors',
    name: 'R Vectors & Assignment',
    track: 'r',
    tier: 1,
    maxLevel: 1,
    costResource: 'Hay',
    costAmount: 10,
    prerequisiteId: null,
    effectSummary: 'Unlocks .R scripts, <- assignment, c() vectors, sequences 1:n, and 1-based indexing.',
    syntaxUnlocked: 'yields <- c(1, 10, 6); yields[2]',
  },
  {
    id: 'r_dataframes',
    name: 'Data Frames & Native Pipe',
    track: 'r',
    tier: 2,
    maxLevel: 1,
    costResource: 'Wood',
    costAmount: 20,
    prerequisiteId: 'r_vectors',
    effectSummary: 'Unlocks data.frame(), $ column access, subset(), |> pipe, and RStudio Data Viewer.',
    syntaxUnlocked: 'df <- farm_table("crops"); df$current_yield',
  },
  {
    id: 'r_base_plots',
    name: 'RStudio Base Graphics',
    track: 'r',
    tier: 2,
    maxLevel: 1,
    costResource: 'Wood',
    costAmount: 25,
    prerequisiteId: 'r_vectors',
    effectSummary: 'Unlocks plot(), barplot(), hist(), and boxplot() rendered in the RStudio Plots pane.',
    syntaxUnlocked: 'barplot(df$current_yield, names.arg = df$name)',
  },
  {
    id: 'r_stats',
    name: 'Descriptive Statistics',
    track: 'r',
    tier: 3,
    maxLevel: 1,
    costResource: 'Carrot',
    costAmount: 18,
    prerequisiteId: 'r_dataframes',
    effectSummary: 'Unlocks mean(), median(), sd(), cor(), table(), and summary() diagnostics.',
    syntaxUnlocked: 'summary(df$current_yield); sd(df$growth_seconds)',
  },
  {
    id: 'r_ggplot2',
    name: 'Grammar of Graphics (ggplot2)',
    track: 'r',
    tier: 3,
    maxLevel: 1,
    costResource: 'Carrot',
    costAmount: 22,
    prerequisiteId: 'r_base_plots',
    effectSummary: 'Unlocks layered ggplot(df, aes(...)) + geom_bar/line/point/area + labs() visualizations.',
    syntaxUnlocked: 'ggplot(df, aes(x = name, y = current_yield)) + geom_bar()',
  },
  {
    id: 'r_lm',
    name: 'Linear Modeling (stats::lm)',
    track: 'r',
    tier: 4,
    maxLevel: 1,
    costResource: 'Pumpkin',
    costAmount: 14,
    prerequisiteId: 'r_stats',
    effectSummary: 'Unlocks lm(y ~ x) regression modeling with R-squared and fitted trend overlays.',
    syntaxUnlocked: 'fit <- lm(current_yield ~ growth_seconds, data = df)',
  },
  {
    id: 'r_dbi_sql',
    name: 'DBI & RSQLite Bridge',
    track: 'r',
    tier: 5,
    maxLevel: 1,
    costResource: 'Power',
    costAmount: 25,
    prerequisiteId: 'r_ggplot2',
    effectSummary: 'Unlocks farm_sql() to run live SQLite queries directly into R data frames.',
    syntaxUnlocked: 'costs <- farm_sql("SELECT * FROM planting_costs")',
  },

  // ================= SQL & CLOUDFLARE D1 TRACK =================
  {
    id: 'sql_select',
    name: 'SQLite SELECT & .sql Files',
    track: 'sql',
    tier: 1,
    maxLevel: 1,
    costResource: 'Hay',
    costAmount: 10,
    prerequisiteId: null,
    effectSummary: 'Unlocks .sql script files, SELECT, FROM, WHERE, ORDER BY, and live farm tables.',
    syntaxUnlocked: 'SELECT * FROM crops WHERE name = \'Carrot\';',
  },
  {
    id: 'sql_aggregate',
    name: 'Aggregations & GROUP BY',
    track: 'sql',
    tier: 2,
    maxLevel: 1,
    costResource: 'Wood',
    costAmount: 20,
    prerequisiteId: 'sql_select',
    effectSummary: 'Unlocks COUNT, SUM, AVG, MIN, MAX, GROUP BY, and HAVING over harvest telemetry.',
    syntaxUnlocked: 'SELECT crop_id, SUM(amount) FROM harvest_log GROUP BY crop_id;',
  },
  {
    id: 'sql_joins',
    name: 'Relational JOINs',
    track: 'sql',
    tier: 2,
    maxLevel: 1,
    costResource: 'Wood',
    costAmount: 25,
    prerequisiteId: 'sql_select',
    effectSummary: 'Unlocks INNER JOIN and LEFT JOIN across crops, planting_costs, and player_resources.',
    syntaxUnlocked: 'SELECT c.name, p.resource_name, p.cost_amount FROM crops c JOIN planting_costs p ON c.id = p.crop_id;',
  },
  {
    id: 'sql_views_cte',
    name: 'Views & Common Table Expressions',
    track: 'sql',
    tier: 3,
    maxLevel: 1,
    costResource: 'Carrot',
    costAmount: 18,
    prerequisiteId: 'sql_joins',
    effectSummary: 'Unlocks WITH ... AS CTEs and persistent CREATE VIEW virtual farm reports.',
    syntaxUnlocked: 'WITH roi AS (SELECT ...) SELECT * FROM roi;',
  },
  {
    id: 'sql_window',
    name: 'Window Functions',
    track: 'sql',
    tier: 4,
    maxLevel: 1,
    costResource: 'Pumpkin',
    costAmount: 12,
    prerequisiteId: 'sql_aggregate',
    effectSummary: 'Unlocks RANK(), ROW_NUMBER(), and running SUM() OVER (...) analytics.',
    syntaxUnlocked: 'SELECT name, RANK() OVER (ORDER BY current_yield DESC) FROM crops;',
  },
  {
    id: 'sql_dml',
    name: 'Custom Tables & DML',
    track: 'sql',
    tier: 4,
    maxLevel: 1,
    costResource: 'Pumpkin',
    costAmount: 15,
    prerequisiteId: 'sql_views_cte',
    effectSummary: 'Unlocks CREATE TABLE, INSERT, UPDATE, and DELETE for custom farm strategy notes.',
    syntaxUnlocked: 'CREATE TABLE plans (id INTEGER PRIMARY KEY, crop TEXT, target INT);',
  },
  {
    id: 'sql_d1_studio',
    name: 'D1 ERD & Query Planner',
    track: 'sql',
    tier: 5,
    maxLevel: 1,
    costResource: 'Power',
    costAmount: 20,
    prerequisiteId: 'sql_window',
    effectSummary: 'Unlocks full Cloudflare D1 Studio ERD relation inspection and EXPLAIN QUERY PLAN.',
    syntaxUnlocked: 'EXPLAIN QUERY PLAN SELECT * FROM farm_tiles WHERE is_ready = 1;',
  },
];

export function createInitialTiles(gridSize = 5): FarmTile[] {
  const layout: Array<{ crop: CropId; ground: 'Grassland' | 'Soil'; growth: number; petals?: number }> = [
    { crop: 'Grass', ground: 'Grassland', growth: 100 },
    { crop: 'Grass', ground: 'Grassland', growth: 100 },
    { crop: 'Bush', ground: 'Grassland', growth: 100 },
    { crop: 'Tree', ground: 'Grassland', growth: 80 },
    { crop: 'Grass', ground: 'Grassland', growth: 100 },

    { crop: 'Carrot', ground: 'Soil', growth: 100 },
    { crop: 'Carrot', ground: 'Soil', growth: 75 },
    { crop: 'Bush', ground: 'Grassland', growth: 100 },
    { crop: 'Carrot', ground: 'Soil', growth: 100 },
    { crop: 'Grass', ground: 'Grassland', growth: 60 },

    { crop: 'Sunflower', ground: 'Soil', growth: 100, petals: 14 },
    { crop: 'Pumpkin', ground: 'Soil', growth: 100 },
    { crop: 'Carrot', ground: 'Soil', growth: 100 },
    { crop: 'Sunflower', ground: 'Soil', growth: 100, petals: 11 },
    { crop: 'Tree', ground: 'Grassland', growth: 100 },

    { crop: 'Pumpkin', ground: 'Soil', growth: 90 },
    { crop: 'Grass', ground: 'Grassland', growth: 100 },
    { crop: 'Cactus', ground: 'Soil', growth: 100 },
    { crop: 'Bush', ground: 'Grassland', growth: 85 },
    { crop: 'Carrot', ground: 'Soil', growth: 100 },

    { crop: 'Grass', ground: 'Grassland', growth: 100 },
    { crop: 'Sunflower', ground: 'Soil', growth: 100, petals: 15 },
    { crop: 'Carrot', ground: 'Soil', growth: 50 },
    { crop: 'Grass', ground: 'Grassland', growth: 100 },
    { crop: 'Bush', ground: 'Grassland', growth: 100 },
  ];

  const companions: CropId[] = ['Bush', 'Carrot', 'Grass', 'Tree', 'Sunflower'];
  const tiles: FarmTile[] = [];
  for (let y = 0; y < gridSize; y++) {
    for (let x = 0; x < gridSize; x++) {
      const idx = (y * 5 + x) % layout.length;
      const spec = layout[idx];
      tiles.push({
        x,
        y,
        ground: spec.ground,
        crop: spec.crop,
        growth: spec.growth,
        water: spec.ground === 'Soil' ? 0.65 : 0.35,
        petals: spec.crop === 'Sunflower' ? (spec.petals ?? 12) : 0,
        companion: companions[(x + y) % companions.length],
      });
    }
  }
  return tiles;
}

export function createInitialGameState(): GameState {
  const initialHarvestLog: HarvestLogEntry[] = [
    { id: 1, tick: 1, crop: 'Grass', resource: 'Hay', amount: 1, x: 0, y: 0, language: 'python' },
    { id: 2, tick: 2, crop: 'Bush', resource: 'Wood', amount: 2, x: 2, y: 0, language: 'python' },
    { id: 3, tick: 3, crop: 'Carrot', resource: 'Carrot', amount: 1, x: 0, y: 1, language: 'java' },
    { id: 4, tick: 4, crop: 'Tree', resource: 'Wood', amount: 5, x: 4, y: 2, language: 'java' },
    { id: 5, tick: 5, crop: 'Sunflower', resource: 'Power', amount: 5, x: 1, y: 4, language: 'r' },
    { id: 6, tick: 6, crop: 'Pumpkin', resource: 'Pumpkin', amount: 2, x: 1, y: 2, language: 'java' },
    { id: 7, tick: 7, crop: 'Carrot', resource: 'Carrot', amount: 1, x: 2, y: 2, language: 'java' },
    { id: 8, tick: 8, crop: 'Cactus', resource: 'Cactus', amount: 3, x: 2, y: 3, language: 'r' },
  ];

  return {
    gridSize: 5,
    tick: 8,
    tiles: createInitialTiles(5),
    drone: {
      x: 0,
      y: 0,
      lastAction: 'Idle at (0, 0)',
      energy: 100,
    },
    resources: {
      Hay: 120,
      Wood: 95,
      Carrot: 48,
      Pumpkin: 24,
      Power: 60,
      Cactus: 14,
      Gold: 8,
      Water: 30,
    },
    totalHarvested: {
      Hay: 145,
      Wood: 112,
      Carrot: 62,
      Pumpkin: 28,
      Power: 75,
      Cactus: 17,
      Gold: 8,
      Water: 30,
    },
    unlockedUpgrades: {
      // Starter languages unlocked so player can immediately run Java OOP, RStudio, and SQLite
      // Note: grass_yield starts LOCKED so Grass yields 1 Hay initially, and jumps to 10 Hay when unlocked!
      java_basics: 1,
      java_control: 1,
      java_methods: 1,
      java_classes: 1,
      java_interfaces: 1,
      java_jdbc_sql: 1,
      r_vectors: 1,
      r_dataframes: 1,
      r_base_plots: 1,
      r_stats: 1,
      r_ggplot2: 1,
      r_dbi_sql: 1,
      sql_select: 1,
      sql_aggregate: 1,
      sql_joins: 1,
      sql_d1_studio: 1,
    },
    harvestLog: initialHarvestLog,
  };
}

export const DEFAULT_FILES: CodeFile[] = [
  {
    id: 'file-sql',
    name: 'carrot_economy.sql',
    language: 'sql',
    content: `-- Live SQLite query against The Farmer Was Replaced game data
-- Check Carrot planting costs (2 Hay + 2 Wood) vs your live inventory
SELECT
  c.name AS crop,
  p.resource_name AS cost_resource,
  p.cost_amount AS required_per_seed,
  r.amount AS player_has,
  (r.amount / p.cost_amount) AS max_plantable,
  c.base_yield,
  c.current_yield
FROM crops c
JOIN planting_costs p ON c.id = p.crop_id
JOIN player_resources r ON p.resource_name = r.resource_name
WHERE c.name = 'Carrot';

-- Compare base vs upgraded harvest yields (unlock Grass Yield Mastery to see 1 -> 10!)
SELECT
  name AS crop,
  yield_resource,
  base_yield,
  current_yield,
  CASE WHEN current_yield > base_yield THEN 'Upgraded' ELSE 'Base' END AS status
FROM crops
ORDER BY current_yield DESC;`,
  },
  {
    id: 'file-java',
    name: 'SmartHarvester.java',
    language: 'java',
    content: `// Full Java OOP + Live SQLite JDBC / FarmDB integration
interface HarvestPolicy {
    boolean shouldHarvest();
    void executeTile();
}

class FarmAgent {
    protected String name;
    protected int harvestedCount;

    public FarmAgent(String name) {
        this.name = name;
        this.harvestedCount = 0;
    }

    public int getHarvestedCount() {
        return this.harvestedCount;
    }
}

class CarrotBot extends FarmAgent implements HarvestPolicy {
    private Entity targetCrop;

    public CarrotBot(String name, Entity targetCrop) {
        super(name);
        this.targetCrop = targetCrop;
    }

    public boolean shouldHarvest() {
        return Farm.canHarvest();
    }

    public void executeTile() {
        if (this.shouldHarvest()) {
            Farm.harvest();
            this.harvestedCount = this.harvestedCount + 1;
        }
        if (Farm.getGroundType() != Ground.Soil) {
            Farm.till();
        }
        Farm.plant(this.targetCrop);
    }
}

public class Main {
    public static void main(String[] args) {
        // Query live game SQLite DB directly from Java via JDBC!
        Connection conn = DriverManager.getConnection("jdbc:sqlite:farm.db");
        PreparedStatement ps = conn.prepareStatement(
            "SELECT resource_name, cost_amount FROM planting_costs WHERE crop_id = ? ORDER BY resource_name"
        );
        ps.setString(1, "Carrot");
        ResultSet rs = ps.executeQuery();

        System.out.println("=== Java JDBC Query: Carrot Planting Costs ===");
        while (rs.next()) {
            System.out.println("  Requires " + rs.getInt("cost_amount") + " " + rs.getString("resource_name"));
        }

        int grassYield = FarmDB.scalar("SELECT current_yield FROM crops WHERE id = 'Grass'");
        System.out.println("Live SQLite Grass Yield: " + grassYield + " Hay");

        HarvestPolicy bot = new CarrotBot("AlphaDrone", Entity.Carrot);
        int size = Farm.getWorldSize();

        for (int i = 0; i < size; i++) {
            bot.executeTile();
            Farm.move(Direction.East);
        }

        CarrotBot typedBot = (CarrotBot) bot;
        System.out.println("Agent: " + typedBot.name + " | Harvested: " + typedBot.getHarvestedCount());
        System.out.println("Remaining Hay: " + Farm.numItems(Item.Hay) + " | Wood: " + Farm.numItems(Item.Wood));
    }
}`,
  },
  {
    id: 'file-r',
    name: 'yield_analysis.R',
    language: 'r',
    content: `# RStudio analytics + DBI / RSQLite live SQL integration & plots
library(DBI)
library(RSQLite)

con <- DBI::dbConnect(RSQLite::SQLite(), ":memory:")
crops_df <- DBI::dbGetQuery(con, "SELECT * FROM crops ORDER BY current_yield DESC")
carrot_costs <- DBI::dbGetQuery(con, "
  SELECT p.resource_name, p.cost_amount, r.amount AS owned
  FROM planting_costs p
  JOIN player_resources r ON p.resource_name = r.resource_name
  WHERE p.crop_id = 'Carrot'
")
inv_df <- dbReadTable(con, "player_resources")

print("Carrot Planting Costs from SQLite (DBI::dbGetQuery):")
print(carrot_costs)

print("Summary of Current Crop Yields:")
summary(crops_df$current_yield)

# Linear model: growth ticks vs current yield
model <- lm(current_yield ~ growth_seconds, data = crops_df)
print(model)

# 1. Base R barplot of live player inventory
barplot(
  inv_df$amount,
  names.arg = inv_df$resource_name,
  main = "Live Player Resource Inventory",
  xlab = "Resource",
  ylab = "Units Held",
  col = "#2563EB"
)

# 2. Grammar of Graphics (ggplot2) crop yield comparison
ggplot(crops_df, aes(x = name, y = current_yield)) +
  geom_bar(fill = "#F6821F") +
  labs(
    title = "Crop Harvest Yield (Current Upgrade Tier)",
    x = "Crop Species",
    y = "Yield Per Tile"
  )

# 3. Scatter + trendline plot of growth time vs yield
plot(
  crops_df$growth_seconds,
  crops_df$current_yield,
  type = "b",
  main = "Growth Time vs Harvest Yield",
  xlab = "Growth Ticks",
  ylab = "Yield Per Harvest",
  col = "#16A34A"
)
dbDisconnect(con)`,
  },
  {
    id: 'file-py',
    name: 'auto_farm.py',
    language: 'python',
    content: `# Classic The Farmer Was Replaced Python script
world_size = get_world_size()
harvested = 0

for i in range(world_size):
    if can_harvest():
        harvest()
        harvested = harvested + 1
    if get_ground_type() != Grounds.Soil:
        till()
    plant(Entities.Carrot)
    move(North)

print("Python sweep complete. Harvested:", harvested)
print("Hay:", num_items(Items.Hay), "Wood:", num_items(Items.Wood))`,
  },
];
