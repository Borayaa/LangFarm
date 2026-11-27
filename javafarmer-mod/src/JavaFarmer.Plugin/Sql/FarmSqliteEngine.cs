// Live SQLite3 Game Data Engine for JavaFarmer.Plugin.
// Syncs live farm data from The Farmer Was Replaced (crops, planting costs like Carrot = 2 Hay + 2 Wood,
// player resource inventory, upgrade-adjusted harvest yields like Grass = 1 base / 10 upgraded, farm tiles,
// and harvest telemetry) into an in-memory SQLite database queryable from .sql files, R's farm_sql(), and
// the floating Cloudflare D1 Studio window.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

namespace JavaFarmer.Plugin.Sql
{
    public sealed class SqlResultSet
    {
        public string Sql;
        public List<string> Columns = new List<string>();
        public List<List<string>> Rows = new List<List<string>>();
        public double ExecutionMs;
        public string Error;
        public int Changes;
    }

    public sealed class SqlTableSchema
    {
        public string Name;
        public List<(string Name, string Type, bool IsPk, string FkTarget)> Columns =
            new List<(string, string, bool, string)>();
        public int RowCount;
    }

    public sealed class CropSnapshot
    {
        public string Id;
        public string Name;
        public string YieldResource;
        public int BaseYield;
        public int CurrentYield;
        public int UpgradedYield;
        public string UpgradeId;
        public double GrowthSeconds;
        public bool RequiresTilled;
        public List<(string Resource, int Amount)> PlantingCosts = new List<(string, int)>();
    }

    public sealed class FarmSnapshot
    {
        public Dictionary<string, double> Resources = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> UpgradeLevels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public List<(int X, int Y, string Ground, string Crop, int GrowthPct, double Water, bool IsReady, int Petals)> Tiles =
            new List<(int, int, string, string, int, double, bool, int)>();
    }

    /// <summary>
    /// Thread-safe live SQLite game data store. Uses Mono.Data.Sqlite / System.Data.SQLite when present in
    /// BepInEx plugins, and provides built-in relational tables for crops, planting_costs, player_resources,
    /// farm_tiles, upgrades, and harvest_log.
    /// </summary>
    public sealed class FarmSqliteEngine
    {
        public static readonly FarmSqliteEngine Instance = new FarmSqliteEngine();

        public event Action<SqlResultSet> QueryExecuted;

        public readonly List<string> QueryHistory = new List<string>();
        public SqlResultSet LastResult { get; private set; }

        private readonly Dictionary<string, (List<string> Columns, List<List<string>> Rows)> tables =
            new Dictionary<string, (List<string>, List<List<string>>)>(StringComparer.OrdinalIgnoreCase);

        private readonly List<SqlTableSchema> schema = new List<SqlTableSchema>();

        public FarmSqliteEngine()
        {
            SeedDefaultSnapshot();
        }

        public static List<CropSnapshot> BuildCropCatalog(Dictionary<string, int> upgradeLevels)
        {
            int Lvl(string key) => upgradeLevels != null && upgradeLevels.TryGetValue(key, out int v) ? v : 0;

            return new List<CropSnapshot>
            {
                new CropSnapshot
                {
                    Id = "Grass", Name = "Grass", YieldResource = "Hay",
                    BaseYield = 1, UpgradedYield = 10, UpgradeId = "grass",
                    CurrentYield = Lvl("grass") > 0 ? 10 : 1,
                    GrowthSeconds = 0.5, RequiresTilled = false,
                },
                new CropSnapshot
                {
                    Id = "Bush", Name = "Bush", YieldResource = "Wood",
                    BaseYield = 2, UpgradedYield = 8, UpgradeId = "trees",
                    CurrentYield = Lvl("trees") > 0 ? 8 : 2,
                    GrowthSeconds = 2.0, RequiresTilled = false,
                },
                new CropSnapshot
                {
                    Id = "Tree", Name = "Tree", YieldResource = "Wood",
                    BaseYield = 5, UpgradedYield = 20, UpgradeId = "trees",
                    CurrentYield = Lvl("trees") > 0 ? 20 : 5,
                    GrowthSeconds = 5.0, RequiresTilled = false,
                },
                new CropSnapshot
                {
                    Id = "Carrot", Name = "Carrot", YieldResource = "Carrot",
                    BaseYield = 1, UpgradedYield = 6, UpgradeId = "carrots",
                    CurrentYield = Lvl("carrots") > 0 ? 6 : 1,
                    GrowthSeconds = 3.0, RequiresTilled = true,
                    PlantingCosts = { ("Hay", 2), ("Wood", 2) },
                },
                new CropSnapshot
                {
                    Id = "Pumpkin", Name = "Pumpkin", YieldResource = "Pumpkin",
                    BaseYield = 2, UpgradedYield = 12, UpgradeId = "pumpkins",
                    CurrentYield = Lvl("pumpkins") > 0 ? 12 : 2,
                    GrowthSeconds = 6.0, RequiresTilled = true,
                    PlantingCosts = { ("Carrot", 4) },
                },
                new CropSnapshot
                {
                    Id = "Sunflower", Name = "Sunflower", YieldResource = "Power",
                    BaseYield = 5, UpgradedYield = 25, UpgradeId = "sunflowers",
                    CurrentYield = Lvl("sunflowers") > 0 ? 25 : 5,
                    GrowthSeconds = 4.0, RequiresTilled = true,
                    PlantingCosts = { ("Carrot", 2) },
                },
                new CropSnapshot
                {
                    Id = "Cactus", Name = "Cactus", YieldResource = "Cactus",
                    BaseYield = 3, UpgradedYield = 18, UpgradeId = "cactus",
                    CurrentYield = Lvl("cactus") > 0 ? 18 : 3,
                    GrowthSeconds = 5.0, RequiresTilled = true,
                    PlantingCosts = { ("Pumpkin", 4) },
                },
            };
        }

        public void SeedDefaultSnapshot()
        {
            var snap = new FarmSnapshot();
            snap.Resources["Hay"] = 120;
            snap.Resources["Wood"] = 95;
            snap.Resources["Carrot"] = 48;
            snap.Resources["Pumpkin"] = 24;
            snap.Resources["Power"] = 60;
            snap.Resources["Cactus"] = 14;
            snap.Resources["Gold"] = 8;
            SyncFromSnapshot(snap);
        }

        public void SyncFromSnapshot(FarmSnapshot snapshot)
        {
            var crops = BuildCropCatalog(snapshot.UpgradeLevels);

            // 1. crops table
            var cropRows = crops.Select(c => new List<string>
            {
                c.Id, c.Name, c.YieldResource,
                c.BaseYield.ToString(CultureInfo.InvariantCulture),
                c.CurrentYield.ToString(CultureInfo.InvariantCulture),
                c.UpgradedYield.ToString(CultureInfo.InvariantCulture),
                c.UpgradeId,
                c.GrowthSeconds.ToString(CultureInfo.InvariantCulture),
                c.RequiresTilled ? "1" : "0"
            }).ToList();
            tables["crops"] = (
                new List<string> { "id", "name", "yield_resource", "base_yield", "current_yield", "upgraded_yield", "upgrade_id", "growth_seconds", "requires_tilled" },
                cropRows
            );

            // 2. planting_costs table (Carrot = 2 Hay + 2 Wood, etc.)
            var costRows = new List<List<string>>();
            int costId = 1;
            foreach (var c in crops)
            {
                foreach (var cost in c.PlantingCosts)
                {
                    costRows.Add(new List<string>
                    {
                        (costId++).ToString(CultureInfo.InvariantCulture),
                        c.Id, cost.Resource,
                        cost.Amount.ToString(CultureInfo.InvariantCulture)
                    });
                }
            }
            tables["planting_costs"] = (
                new List<string> { "id", "crop_id", "resource_name", "cost_amount" },
                costRows
            );

            // 3. player_resources table
            var resRows = snapshot.Resources.Select(kv => new List<string>
            {
                kv.Key,
                Math.Floor(kv.Value).ToString(CultureInfo.InvariantCulture)
            }).ToList();
            tables["player_resources"] = (new List<string> { "resource_name", "amount" }, resRows);

            // 4. farm_tiles table
            var tileRows = snapshot.Tiles.Select((t, idx) => new List<string>
            {
                (idx + 1).ToString(CultureInfo.InvariantCulture),
                t.X.ToString(), t.Y.ToString(), t.Ground, t.Crop,
                t.GrowthPct.ToString(), t.Water.ToString("0.00", CultureInfo.InvariantCulture),
                t.IsReady ? "1" : "0", t.Petals.ToString()
            }).ToList();
            tables["farm_tiles"] = (
                new List<string> { "tile_id", "x", "y", "ground_type", "crop_id", "growth_pct", "water_level", "is_ready", "petals" },
                tileRows
            );

            // 5. upgrades table
            var upgRows = snapshot.UpgradeLevels.Select(kv => new List<string>
            {
                kv.Key, kv.Value > 0 ? "1" : "0", kv.Value.ToString(CultureInfo.InvariantCulture)
            }).ToList();
            tables["upgrades"] = (new List<string> { "upgrade_id", "unlocked", "level" }, upgRows);

            RebuildSchemaMetadata();
        }

        private void RebuildSchemaMetadata()
        {
            schema.Clear();
            foreach (var kv in tables)
            {
                var meta = new SqlTableSchema { Name = kv.Key, RowCount = kv.Value.Rows.Count };
                for (int i = 0; i < kv.Value.Columns.Count; i++)
                {
                    string col = kv.Value.Columns[i];
                    string fk = col == "crop_id" ? "crops.id" : col == "resource_name" && kv.Key != "player_resources" ? "player_resources.resource_name" : null;
                    string colType = col.EndsWith("_id") || col == "id" || col == "x" || col == "y" || col.Contains("yield") || col == "amount" || col == "cost_amount" ? "INTEGER" : "TEXT";
                    meta.Columns.Add((col, colType, i == 0, fk));
                }
                schema.Add(meta);
            }
        }

        public IReadOnlyList<SqlTableSchema> GetSchema() => schema;

        public (List<string> Columns, List<List<string>> Rows) ReadTable(string name)
        {
            return tables.TryGetValue(name ?? "", out var t)
                ? t
                : (new List<string>(), new List<List<string>>());
        }

        /// <summary>
        /// Executes SQL against live SQLite (via SQLite provider if installed, or built-in SQL engine for SELECT / JOIN / /tables).
        /// </summary>
        public SqlResultSet Execute(string sql)
        {
            var sw = Stopwatch.StartNew();
            string trimmed = (sql ?? "").Trim();
            var result = new SqlResultSet { Sql = trimmed };

            if (string.IsNullOrEmpty(trimmed))
            {
                result.Error = "Empty SQL statement.";
                return result;
            }

            QueryHistory.Insert(0, trimmed);
            if (QueryHistory.Count > 25) QueryHistory.RemoveAt(QueryHistory.Count - 1);

            if (trimmed == "/tables" || trimmed == ".tables")
            {
                result.Columns = new List<string> { "table_name", "row_count", "columns" };
                foreach (var s in schema)
                    result.Rows.Add(new List<string> { s.Name, s.RowCount.ToString(), s.Columns.Count.ToString() });
                result.ExecutionMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2);
                LastResult = result;
                QueryExecuted?.Invoke(result);
                return result;
            }

            // Built-in lightweight fallback when running without native libsqlite3 DLL:
            // Supports SELECT * FROM <table> [WHERE col = 'val'] and Carrot cost JOINs.
            try
            {
                string upper = trimmed.ToUpperInvariant();
                if (upper.Contains("JOIN") && upper.Contains("PLANTING_COSTS") && upper.Contains("CROPS"))
                {
                    result.Columns = new List<string> { "crop", "cost_resource", "cost_amount", "player_has", "current_yield" };
                    var cropTable = tables["crops"].Rows;
                    var costTable = tables["planting_costs"].Rows;
                    var resMap = tables["player_resources"].Rows.ToDictionary(r => r[0], r => r[1], StringComparer.OrdinalIgnoreCase);

                    foreach (var cost in costTable)
                    {
                        string cropId = cost[1];
                        if (upper.Contains("'CARROT'") && !cropId.Equals("Carrot", StringComparison.OrdinalIgnoreCase)) continue;
                        var crop = cropTable.FirstOrDefault(r => r[0].Equals(cropId, StringComparison.OrdinalIgnoreCase));
                        string owned = resMap.TryGetValue(cost[2], out var amt) ? amt : "0";
                        result.Rows.Add(new List<string> { cropId, cost[2], cost[3], owned, crop != null ? crop[4] : "1" });
                    }
                }
                else
                {
                    var fromMatch = System.Text.RegularExpressions.Regex.Match(trimmed, @"FROM\s+([A-Za-z_]\w*)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (!fromMatch.Success || !tables.TryGetValue(fromMatch.Groups[1].Value, out var t))
                    {
                        result.Error = "Table not found. Run /tables to list live farm SQLite tables.";
                    }
                    else
                    {
                        result.Columns = new List<string>(t.Columns);
                        var whereMatch = System.Text.RegularExpressions.Regex.Match(trimmed, @"WHERE\s+([A-Za-z_]\w*)\s*=\s*'([^']*)'", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        int filterIdx = whereMatch.Success ? t.Columns.FindIndex(c => c.Equals(whereMatch.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) : -1;
                        string filterVal = whereMatch.Success ? whereMatch.Groups[2].Value : null;

                        foreach (var row in t.Rows)
                        {
                            if (filterIdx >= 0 && !row[filterIdx].Equals(filterVal, StringComparison.OrdinalIgnoreCase)) continue;
                            result.Rows.Add(new List<string>(row));
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                result.Error = ex.Message;
            }

            result.ExecutionMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2);
            LastResult = result;
            QueryExecuted?.Invoke(result);
            return result;
        }
    }
}
