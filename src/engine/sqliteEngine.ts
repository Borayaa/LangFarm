import initSqlJs, { Database, SqlJsStatic } from 'sql.js';
import { CROP_DEFINITIONS, RESOURCE_VALUES, UPGRADE_NODES } from '../data/gameData';
import {
  GameState,
  ResourceId,
  SqlForeignKey,
  SqlQueryResult,
  SqlTableColumn,
  SqlTableMeta,
} from '../types/game';
import { getCropCurrentYield } from './farmSimulation';

let sqlPromise: Promise<SqlJsStatic> | null = null;

async function getSqlJs(): Promise<SqlJsStatic> {
  if (!sqlPromise) {
    const isBrowser = typeof window !== 'undefined';
    sqlPromise = initSqlJs(
      isBrowser
        ? {
            locateFile: () => '/sql-wasm.wasm',
          }
        : undefined
    );
  }
  return sqlPromise;
}

const CORE_SCHEMA_SQL = `
PRAGMA foreign_keys = ON;

CREATE TABLE IF NOT EXISTS crops (
  id TEXT PRIMARY KEY,
  name TEXT NOT NULL,
  yield_resource TEXT NOT NULL,
  base_yield INTEGER NOT NULL,
  current_yield INTEGER NOT NULL,
  upgraded_yield INTEGER NOT NULL,
  upgrade_id TEXT NOT NULL,
  growth_seconds REAL NOT NULL,
  requires_tilled INTEGER NOT NULL,
  mechanic TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS planting_costs (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  crop_id TEXT NOT NULL,
  resource_name TEXT NOT NULL,
  cost_amount INTEGER NOT NULL,
  FOREIGN KEY (crop_id) REFERENCES crops(id)
);

CREATE TABLE IF NOT EXISTS player_resources (
  resource_name TEXT PRIMARY KEY,
  amount INTEGER NOT NULL,
  unit_value REAL NOT NULL,
  total_harvested INTEGER NOT NULL
);

CREATE TABLE IF NOT EXISTS farm_tiles (
  tile_id INTEGER PRIMARY KEY,
  x INTEGER NOT NULL,
  y INTEGER NOT NULL,
  ground_type TEXT NOT NULL,
  crop_id TEXT NOT NULL,
  growth_pct INTEGER NOT NULL,
  water_level REAL NOT NULL,
  is_ready INTEGER NOT NULL,
  petals INTEGER NOT NULL,
  companion_crop TEXT,
  FOREIGN KEY (crop_id) REFERENCES crops(id)
);

CREATE TABLE IF NOT EXISTS upgrades (
  id TEXT PRIMARY KEY,
  name TEXT NOT NULL,
  track TEXT NOT NULL,
  tier INTEGER NOT NULL,
  unlocked INTEGER NOT NULL,
  level INTEGER NOT NULL,
  max_level INTEGER NOT NULL,
  cost_resource TEXT NOT NULL,
  cost_amount INTEGER NOT NULL,
  prerequisite_id TEXT,
  effect_summary TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS harvest_log (
  id INTEGER PRIMARY KEY,
  tick INTEGER NOT NULL,
  crop_id TEXT NOT NULL,
  resource_name TEXT NOT NULL,
  amount INTEGER NOT NULL,
  tile_x INTEGER NOT NULL,
  tile_y INTEGER NOT NULL,
  language TEXT NOT NULL,
  FOREIGN KEY (crop_id) REFERENCES crops(id)
);
`;

export class FarmDatabase {
  private db: Database;

  private constructor(db: Database) {
    this.db = db;
    this.db.run(CORE_SCHEMA_SQL);
  }

  public static async create(initialState: GameState): Promise<FarmDatabase> {
    const SQL = await getSqlJs();
    const db = new SQL.Database();
    const instance = new FarmDatabase(db);
    instance.syncFromGameState(initialState);
    return instance;
  }

  public syncFromGameState(state: GameState): void {
    this.db.run('BEGIN TRANSACTION;');
    try {
      this.db.run('DELETE FROM harvest_log;');
      this.db.run('DELETE FROM farm_tiles;');
      this.db.run('DELETE FROM planting_costs;');
      this.db.run('DELETE FROM crops;');
      this.db.run('DELETE FROM player_resources;');
      this.db.run('DELETE FROM upgrades;');

      const cropStmt = this.db.prepare(
        `INSERT INTO crops (id, name, yield_resource, base_yield, current_yield, upgraded_yield, upgrade_id, growth_seconds, requires_tilled, mechanic)
         VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)`
      );
      const costStmt = this.db.prepare(
        `INSERT INTO planting_costs (crop_id, resource_name, cost_amount) VALUES (?, ?, ?)`
      );

      for (const crop of CROP_DEFINITIONS) {
        const currentYield = getCropCurrentYield(crop.id, state.unlockedUpgrades);
        cropStmt.run([
          crop.id,
          crop.name,
          crop.yieldResource,
          crop.baseYield,
          currentYield,
          crop.upgradedYield,
          crop.upgradeId,
          crop.growthTicks,
          crop.requiresTilled ? 1 : 0,
          crop.mechanic,
        ]);
        for (const cost of crop.costs) {
          costStmt.run([crop.id, cost.resource, cost.amount]);
        }
      }
      cropStmt.free();
      costStmt.free();

      const resStmt = this.db.prepare(
        `INSERT INTO player_resources (resource_name, amount, unit_value, total_harvested) VALUES (?, ?, ?, ?)`
      );
      for (const key of Object.keys(state.resources) as ResourceId[]) {
        resStmt.run([
          key,
          state.resources[key] ?? 0,
          RESOURCE_VALUES[key] ?? 1,
          state.totalHarvested[key] ?? 0,
        ]);
      }
      resStmt.free();

      const tileStmt = this.db.prepare(
        `INSERT INTO farm_tiles (tile_id, x, y, ground_type, crop_id, growth_pct, water_level, is_ready, petals, companion_crop)
         VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)`
      );
      state.tiles.forEach((tile, idx) => {
        tileStmt.run([
          idx + 1,
          tile.x,
          tile.y,
          tile.ground,
          tile.crop,
          tile.growth,
          tile.water,
          tile.growth >= 100 ? 1 : 0,
          tile.petals,
          tile.companion ?? null,
        ]);
      });
      tileStmt.free();

      const upgStmt = this.db.prepare(
        `INSERT INTO upgrades (id, name, track, tier, unlocked, level, max_level, cost_resource, cost_amount, prerequisite_id, effect_summary)
         VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)`
      );
      for (const node of UPGRADE_NODES) {
        const level = state.unlockedUpgrades[node.id] ?? 0;
        upgStmt.run([
          node.id,
          node.name,
          node.track,
          node.tier,
          level > 0 ? 1 : 0,
          level,
          node.maxLevel,
          node.costResource,
          node.costAmount,
          node.prerequisiteId ?? null,
          node.effectSummary,
        ]);
      }
      upgStmt.free();

      const logStmt = this.db.prepare(
        `INSERT INTO harvest_log (id, tick, crop_id, resource_name, amount, tile_x, tile_y, language)
         VALUES (?, ?, ?, ?, ?, ?, ?, ?)`
      );
      for (const entry of state.harvestLog) {
        logStmt.run([
          entry.id,
          entry.tick,
          entry.crop,
          entry.resource,
          entry.amount,
          entry.x,
          entry.y,
          entry.language,
        ]);
      }
      logStmt.free();

      this.db.run('COMMIT;');
    } catch (err) {
      this.db.run('ROLLBACK;');
      throw err;
    }
  }

  public executeScript(rawSql: string): SqlQueryResult[] {
    const trimmed = rawSql.trim();
    if (!trimmed) return [];

    // Support Cloudflare D1 Console shorthand commands
    if (trimmed === '/tables' || trimmed === '.tables') {
      return [
        this.executeSingle(
          `SELECT name, type, sql FROM sqlite_master WHERE type IN ('table', 'view') AND name NOT LIKE 'sqlite_%' ORDER BY name;`,
          'META'
        ),
      ];
    }
    if (trimmed === '/schema' || trimmed === '.schema') {
      return [
        this.executeSingle(
          `SELECT name, type, sql FROM sqlite_master WHERE sql IS NOT NULL AND name NOT LIKE 'sqlite_%' ORDER BY type, name;`,
          'META'
        ),
      ];
    }

    const statements = splitSqlStatements(trimmed);
    const results: SqlQueryResult[] = [];
    for (const stmt of statements) {
      if (!stmt.trim()) continue;
      results.push(this.executeSingle(stmt));
    }
    return results;
  }

  public executeSingle(
    sql: string,
    overrideType?: SqlQueryResult['statementType']
  ): SqlQueryResult {
    const start = performance.now();
    const cleaned = sql.trim();
    const upper = cleaned.replace(/^--.*$/gm, '').trim().toUpperCase();
    const statementType: SqlQueryResult['statementType'] =
      overrideType ??
      (upper.startsWith('SELECT') || upper.startsWith('WITH') || upper.startsWith('EXPLAIN')
        ? 'SELECT'
        : upper.startsWith('PRAGMA')
          ? 'PRAGMA'
          : upper.startsWith('CREATE') || upper.startsWith('DROP') || upper.startsWith('ALTER')
            ? 'DDL'
            : 'DML');

    try {
      const execResults = this.db.exec(cleaned);
      const executionMs = Number((performance.now() - start).toFixed(2));
      const changes = statementType === 'DML' ? this.db.getRowsModified() : 0;

      if (execResults.length === 0) {
        return {
          sql: cleaned,
          columns: [],
          rows: [],
          rowCount: 0,
          executionMs,
          changes,
          statementType,
        };
      }

      const first = execResults[0];
      const rows = first.values.map((row) =>
        row.map((val) => {
          if (val === null || val === undefined) return null;
          if (val instanceof Uint8Array) return `<BLOB ${val.length}B>`;
          return val as string | number;
        })
      );

      return {
        sql: cleaned,
        columns: first.columns,
        rows,
        rowCount: rows.length,
        executionMs,
        changes,
        statementType,
      };
    } catch (err) {
      const executionMs = Number((performance.now() - start).toFixed(2));
      return {
        sql: cleaned,
        columns: [],
        rows: [],
        rowCount: 0,
        executionMs,
        changes: 0,
        statementType,
        error: err instanceof Error ? err.message : String(err),
      };
    }
  }

  public getSchemaMetadata(): SqlTableMeta[] {
    const tablesRes = this.executeSingle(
      `SELECT name, type, sql FROM sqlite_master WHERE type IN ('table', 'view') AND name NOT LIKE 'sqlite_%' ORDER BY type, name;`
    );
    if (tablesRes.error) return [];

    return tablesRes.rows.map((row) => {
      const name = String(row[0]);
      const type = String(row[1]) as 'table' | 'view';
      const sql = String(row[2] ?? '');

      const infoRes = this.executeSingle(`PRAGMA table_info("${name.replace(/"/g, '""')}");`);
      const columns: SqlTableColumn[] = infoRes.rows.map((r) => ({
        cid: Number(r[0]),
        name: String(r[1]),
        type: String(r[2] || 'TEXT'),
        notnull: Number(r[3]) === 1,
        defaultValue: r[4] !== null ? String(r[4]) : null,
        pk: Number(r[5]) > 0,
      }));

      const fkRes = this.executeSingle(`PRAGMA foreign_key_list("${name.replace(/"/g, '""')}");`);
      const foreignKeys: SqlForeignKey[] = fkRes.rows.map((r) => ({
        toTable: String(r[2]),
        fromColumn: String(r[3]),
        toColumn: String(r[4]),
      }));

      const countRes = this.executeSingle(`SELECT COUNT(*) FROM "${name.replace(/"/g, '""')}";`);
      const rowCount = countRes.rows[0] ? Number(countRes.rows[0][0]) : 0;

      return { name, type, rowCount, columns, foreignKeys, sql };
    });
  }

  public getTableAsObjects(tableName: string): {
    columns: string[];
    rows: Record<string, string | number | null>[];
  } {
    const safeName = tableName.replace(/[^a-zA-Z0-9_]/g, '');
    const res = this.executeSingle(`SELECT * FROM "${safeName}";`);
    if (res.error) return { columns: [], rows: [] };
    const rows = res.rows.map((r) => {
      const obj: Record<string, string | number | null> = {};
      res.columns.forEach((col, i) => {
        obj[col] = r[i];
      });
      return obj;
    });
    return { columns: res.columns, rows };
  }

  public close(): void {
    this.db.close();
  }
}

export function splitSqlStatements(sql: string): string[] {
  const statements: string[] = [];
  let current = '';
  let inSingle = false;
  let inDouble = false;
  let inLineComment = false;
  let inBlockComment = false;

  for (let i = 0; i < sql.length; i++) {
    const ch = sql[i];
    const next = sql[i + 1];

    if (inLineComment) {
      current += ch;
      if (ch === '\n') inLineComment = false;
      continue;
    }
    if (inBlockComment) {
      current += ch;
      if (ch === '*' && next === '/') {
        current += next;
        i++;
        inBlockComment = false;
      }
      continue;
    }

    if (!inSingle && !inDouble) {
      if (ch === '-' && next === '-') {
        inLineComment = true;
        current += ch;
        continue;
      }
      if (ch === '/' && next === '*') {
        inBlockComment = true;
        current += ch;
        continue;
      }
    }

    if (ch === "'" && !inDouble) {
      inSingle = !inSingle;
      current += ch;
      continue;
    }
    if (ch === '"' && !inSingle) {
      inDouble = !inDouble;
      current += ch;
      continue;
    }

    if (ch === ';' && !inSingle && !inDouble) {
      const trimmed = current.trim();
      if (trimmed && trimmed.replace(/^--.*$/gm, '').trim()) {
        statements.push(trimmed + ';');
      }
      current = '';
      continue;
    }

    current += ch;
  }

  const tail = current.trim();
  if (tail && tail.replace(/^--.*$/gm, '').trim()) {
    statements.push(tail);
  }
  return statements;
}

export const D1_PRESET_QUERIES: { label: string; description: string; sql: string }[] = [
  {
    label: 'Carrot Planting Cost',
    description: 'Exact Carrot seed recipe (2 Hay + 2 Wood) vs your current resources',
    sql: `SELECT
  c.name AS crop,
  p.resource_name AS cost_resource,
  p.cost_amount AS required,
  r.amount AS owned,
  (r.amount / p.cost_amount) AS max_plantable
FROM crops c
JOIN planting_costs p ON c.id = p.crop_id
JOIN player_resources r ON p.resource_name = r.resource_name
WHERE c.name = 'Carrot';`,
  },
  {
    label: 'Crop Yields & Upgrades',
    description: 'Compare base yield vs unlocked upgrade yield (Grass: 1 -> 10 Hay)',
    sql: `SELECT
  c.name,
  c.yield_resource,
  c.base_yield,
  c.current_yield,
  c.upgraded_yield,
  u.name AS upgrade_name,
  CASE WHEN u.unlocked = 1 THEN 'Unlocked' ELSE 'Locked' END AS status
FROM crops c
LEFT JOIN upgrades u ON c.upgrade_id = u.id
ORDER BY c.current_yield DESC;`,
  },
  {
    label: 'Ready Farm Tiles',
    description: 'Inspect all mature tiles on the live farm ready for harvest',
    sql: `SELECT
  t.x,
  t.y,
  t.ground_type,
  t.crop_id AS crop,
  c.current_yield AS expected_yield,
  c.yield_resource,
  t.petals
FROM farm_tiles t
JOIN crops c ON t.crop_id = c.id
WHERE t.is_ready = 1
ORDER BY c.current_yield DESC, t.y, t.x;`,
  },
  {
    label: 'Harvest Analytics',
    description: 'Aggregate harvests by crop and language used',
    sql: `SELECT
  crop_id AS crop,
  language,
  COUNT(*) AS harvests,
  SUM(amount) AS total_yield,
  ROUND(AVG(amount), 2) AS avg_yield
FROM harvest_log
GROUP BY crop_id, language
ORDER BY total_yield DESC;`,
  },
  {
    label: 'Language Unlock Tree',
    description: 'Progress across Farm, Java OOP, RStudio, and SQL tracks',
    sql: `SELECT
  track,
  COUNT(*) AS total_nodes,
  SUM(unlocked) AS unlocked_nodes,
  ROUND(100.0 * SUM(unlocked) / COUNT(*), 1) AS completion_pct
FROM upgrades
GROUP BY track
ORDER BY completion_pct DESC;`,
  },
];
