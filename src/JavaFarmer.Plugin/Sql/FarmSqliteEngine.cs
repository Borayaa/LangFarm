// Live SQLite3 Game Data Engine for JavaFarmer.Plugin.
// Syncs live farm data from The Farmer Was Replaced (crops, planting costs like Carrot = 2 Hay + 2 Wood,
// player resource inventory, upgrade-adjusted harvest yields like Grass = 1 base / 10 upgraded, farm tiles,
// upgrades, harvest_log, and the shared Java <-> R <-> SQL polyglot_bus table).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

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
        public int WorldSize = 6;
        public string SaveName = "Save0";
        public double SpeedFactor = 1.0;
        public Dictionary<string, double> Resources = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> UpgradeLevels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public List<(int X, int Y, string Ground, string Crop, int GrowthPct, double Water, bool IsReady, int Petals, string CompanionCrop, int CompanionX, int CompanionY)> Tiles =
            new List<(int X, int Y, string Ground, string Crop, int GrowthPct, double Water, bool IsReady, int Petals, string CompanionCrop, int CompanionX, int CompanionY)>();
        public List<(int DroneId, int X, int Y, string Hat, string ActiveFile, bool IsRunning)> Drones =
            new List<(int DroneId, int X, int Y, string Hat, string ActiveFile, bool IsRunning)>();
        public List<(int X, int Y, int Petals, int MaxPetals, bool IsMaxPetals, bool Bonus5xEligible)> Sunflowers =
            new List<(int X, int Y, int Petals, int MaxPetals, bool IsMaxPetals, bool Bonus5xEligible)>();
        public List<(int PatchId, int MinX, int MinY, int MaxX, int MaxY, int Width, int Height, int ReadyTiles, int TotalTiles, bool IsGiantReady)> PumpkinPatches =
            new List<(int PatchId, int MinX, int MinY, int MaxX, int MaxY, int Width, int Height, int ReadyTiles, int TotalTiles, bool IsGiantReady)>();
        public List<(int X, int Y, bool HasTreasure, string EntityName)> MazeCells =
            new List<(int X, int Y, bool HasTreasure, string EntityName)>();
        public List<(string EntityType, int X, int Y, int SegmentIndex)> DinoSegments =
            new List<(string EntityType, int X, int Y, int SegmentIndex)>();
    }

    /// <summary>
    /// Thread-safe live relational SQLite engine for .sql files, Java FarmDB/JDBC, R DBI/RSQLite,
    /// Beekeeper Studio, and RStudio Desktop.
    /// </summary>
    public sealed class FarmSqliteEngine
    {
        public static readonly FarmSqliteEngine Instance = new FarmSqliteEngine();

        /// <summary>
        /// Optional provider wired by JavaFarmerPlugin to pull live MainSim.Inst inventory, unlocks, and tiles.
        /// Null in headless unit tests so tests remain deterministic.
        /// </summary>
        public Func<FarmSnapshot> LiveSnapshotProvider;

        public bool IsLiveSynced { get; private set; }
        public DateTime LastSyncUtc { get; private set; }

        public event Action<SqlResultSet> QueryExecuted;

        public readonly List<string> QueryHistory = new List<string>();
        public SqlResultSet LastResult { get; private set; }

        private readonly object gate = new object();
        private readonly Dictionary<string, (List<string> Columns, List<List<string>> Rows)> tables =
            new Dictionary<string, (List<string>, List<List<string>>)>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, string> customViews =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<int, (int X, int Y)> lastDronePositions = new Dictionary<int, (int X, int Y)>();
        private readonly Dictionary<(int X, int Y), (int Count, int LastDroneId, string LastSeenUtc)> droneTraffic =
            new Dictionary<(int X, int Y), (int Count, int LastDroneId, string LastSeenUtc)>();
        private long historyTick;
        private DateTime lastResourceHistoryUtc = DateTime.MinValue;

        private readonly List<SqlTableSchema> schema = new List<SqlTableSchema>();

        public FarmSqliteEngine()
        {
            SeedDefaultSnapshot();
        }

        public static List<CropSnapshot> BuildCropCatalog(Dictionary<string, int> upgradeLevels)
        {
            int Lvl(string key) => upgradeLevels != null && upgradeLevels.TryGetValue(key, out int v) ? v : 0;

            int grassLvl = Lvl("grass");
            int treeLvl = Lvl("trees");
            int carrotLvl = Lvl("carrots");
            int pumpkinLvl = Lvl("pumpkins");
            int sunflowerLvl = Lvl("sunflowers");
            int cactusLvl = Lvl("cactus");

            return new List<CropSnapshot>
            {
                new CropSnapshot
                {
                    Id = "Grass", Name = "Grass", YieldResource = "Hay",
                    BaseYield = 1, UpgradedYield = 10, UpgradeId = "grass",
                    CurrentYield = grassLvl > 0 ? 10 * grassLvl : 1,
                    GrowthSeconds = 0.5, RequiresTilled = false,
                },
                new CropSnapshot
                {
                    Id = "Bush", Name = "Bush", YieldResource = "Wood",
                    BaseYield = 2, UpgradedYield = 8, UpgradeId = "trees",
                    CurrentYield = treeLvl > 0 ? 8 * treeLvl : 2,
                    GrowthSeconds = 2.0, RequiresTilled = false,
                },
                new CropSnapshot
                {
                    Id = "Tree", Name = "Tree", YieldResource = "Wood",
                    BaseYield = 5, UpgradedYield = 20, UpgradeId = "trees",
                    CurrentYield = treeLvl > 0 ? 20 * treeLvl : 5,
                    GrowthSeconds = 5.0, RequiresTilled = false,
                },
                new CropSnapshot
                {
                    Id = "Carrot", Name = "Carrot", YieldResource = "Carrot",
                    BaseYield = 1, UpgradedYield = 6, UpgradeId = "carrots",
                    CurrentYield = carrotLvl > 0 ? 6 * carrotLvl : 1,
                    GrowthSeconds = 3.0, RequiresTilled = true,
                    PlantingCosts = { ("Hay", 2), ("Wood", 2) },
                },
                new CropSnapshot
                {
                    Id = "Pumpkin", Name = "Pumpkin", YieldResource = "Pumpkin",
                    BaseYield = 2, UpgradedYield = 12, UpgradeId = "pumpkins",
                    CurrentYield = pumpkinLvl > 0 ? 12 * pumpkinLvl : 2,
                    GrowthSeconds = 6.0, RequiresTilled = true,
                    PlantingCosts = { ("Carrot", 4) },
                },
                new CropSnapshot
                {
                    Id = "Sunflower", Name = "Sunflower", YieldResource = "Power",
                    BaseYield = 5, UpgradedYield = 25, UpgradeId = "sunflowers",
                    CurrentYield = sunflowerLvl > 0 ? 25 * sunflowerLvl : 5,
                    GrowthSeconds = 4.0, RequiresTilled = true,
                    PlantingCosts = { ("Carrot", 2) },
                },
                new CropSnapshot
                {
                    Id = "Cactus", Name = "Cactus", YieldResource = "Cactus",
                    BaseYield = 3, UpgradedYield = 18, UpgradeId = "cactus",
                    CurrentYield = cactusLvl > 0 ? 18 * cactusLvl : 3,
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
            IsLiveSynced = false;
        }

        /// <summary>Pulls a fresh live snapshot from the running game if LiveSnapshotProvider is bound.</summary>
        public bool RefreshFromLiveGame(bool force = false)
        {
            var provider = LiveSnapshotProvider;
            if (provider == null) return false;
            if (!force && (DateTime.UtcNow - LastSyncUtc).TotalMilliseconds < 250) return IsLiveSynced;
            try
            {
                var snap = provider();
                if (snap == null) return false;
                SyncFromSnapshot(snap);
                IsLiveSynced = true;
                LastSyncUtc = DateTime.UtcNow;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void SyncFromSnapshot(FarmSnapshot snapshot)
        {
            if (snapshot == null) return;
            lock (gate)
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

                // 4. farm_tiles table (includes polyculture companion columns)
                var tileRows = snapshot.Tiles.Select((t, idx) => new List<string>
                {
                    (idx + 1).ToString(CultureInfo.InvariantCulture),
                    t.X.ToString(CultureInfo.InvariantCulture),
                    t.Y.ToString(CultureInfo.InvariantCulture),
                    t.Ground ?? "Soil",
                    t.Crop ?? "",
                    t.GrowthPct.ToString(CultureInfo.InvariantCulture),
                    t.Water.ToString("0.00", CultureInfo.InvariantCulture),
                    t.IsReady ? "1" : "0",
                    t.Petals.ToString(CultureInfo.InvariantCulture),
                    t.CompanionCrop ?? "",
                    t.CompanionX.ToString(CultureInfo.InvariantCulture),
                    t.CompanionY.ToString(CultureInfo.InvariantCulture)
                }).ToList();
                tables["farm_tiles"] = (
                    new List<string> { "tile_id", "x", "y", "ground_type", "crop_id", "growth_pct", "water_level", "is_ready", "petals", "companion_crop", "companion_x", "companion_y" },
                    tileRows
                );

                // 5. upgrades table
                var upgRows = snapshot.UpgradeLevels.Select(kv => new List<string>
                {
                    kv.Key, kv.Value > 0 ? "1" : "0", kv.Value.ToString(CultureInfo.InvariantCulture)
                }).ToList();
                tables["upgrades"] = (new List<string> { "upgrade_id", "unlocked", "level" }, upgRows);

                // 6. world_state table (live farm world telemetry)
                int worldSize = Math.Max(1, snapshot.WorldSize);
                int unlockedCount = snapshot.UpgradeLevels.Values.Count(v => v > 0);
                bool hasPower = snapshot.Resources.TryGetValue("power", out double pwr) && pwr > 0;
                tables["world_state"] = (
                    new List<string> { "metric", "value", "category" },
                    new List<List<string>>
                    {
                        new List<string> { "save_name", snapshot.SaveName ?? "Save0", "save" },
                        new List<string> { "world_size", worldSize.ToString(CultureInfo.InvariantCulture), "grid" },
                        new List<string> { "total_tiles", (worldSize * worldSize).ToString(CultureInfo.InvariantCulture), "grid" },
                        new List<string> { "active_drones", Math.Max(1, snapshot.Drones.Count).ToString(CultureInfo.InvariantCulture), "drones" },
                        new List<string> { "unlocked_upgrades", unlockedCount.ToString(CultureInfo.InvariantCulture), "progression" },
                        new List<string> { "speed_factor", snapshot.SpeedFactor.ToString("0.##", CultureInfo.InvariantCulture), "performance" },
                        new List<string> { "power_boost_active", hasPower ? "1" : "0", "performance" },
                        new List<string> { "live_synced", IsLiveSynced ? "1" : "0", "engine" }
                    }
                );

                // 7. drones table (live active drones & positions)
                var droneRows = new List<List<string>>();
                if (snapshot.Drones.Count > 0)
                {
                    foreach (var d in snapshot.Drones)
                    {
                        droneRows.Add(new List<string>
                        {
                            d.DroneId.ToString(CultureInfo.InvariantCulture),
                            d.X.ToString(CultureInfo.InvariantCulture),
                            d.Y.ToString(CultureInfo.InvariantCulture),
                            string.IsNullOrEmpty(d.Hat) ? "Straw_Hat" : d.Hat,
                            d.ActiveFile ?? "",
                            d.IsRunning ? "1" : "0"
                        });
                    }
                }
                else
                {
                    droneRows.Add(new List<string> { "0", "0", "0", "Straw_Hat", "main", "0" });
                }
                tables["drones"] = (
                    new List<string> { "drone_id", "pos_x", "pos_y", "hat", "active_file", "is_running" },
                    droneRows
                );

                // 8. grounds table (Grassland vs Soil rules)
                tables["grounds"] = (
                    new List<string> { "id", "name", "is_tilled", "compatible_crops", "notes" },
                    new List<List<string>>
                    {
                        new List<string> { "Grassland", "Grassland", "0", "Grass,Bush,Tree", "Default untilled ground; regrows Grass automatically" },
                        new List<string> { "Soil", "Soil", "1", "Carrot,Pumpkin,Sunflower,Cactus,Bush,Tree", "Created via till(); required for seeded crops" }
                    }
                );

                // 9. polyculture_rules table (companion crop bonuses)
                tables["polyculture_rules"] = (
                    new List<string> { "crop_id", "possible_companions", "bonus_multiplier", "unlock_required" },
                    new List<List<string>>
                    {
                        new List<string> { "Grass", "Bush,Tree,Carrot", "5", "polyculture" },
                        new List<string> { "Bush", "Grass,Tree,Carrot", "5", "polyculture" },
                        new List<string> { "Tree", "Grass,Bush,Carrot", "5", "polyculture" },
                        new List<string> { "Carrot", "Grass,Bush,Tree", "5", "polyculture" }
                    }
                );

                // 10. hats table (in-game cosmetic & special hats)
                tables["hats"] = (
                    new List<string> { "id", "name", "is_special", "unlock_source" },
                    new List<List<string>>
                    {
                        new List<string> { "Straw_Hat", "Straw Hat", "0", "start" },
                        new List<string> { "Gray_Hat", "Gray Hat", "0", "hats" },
                        new List<string> { "Green_Hat", "Green Hat", "0", "hats" },
                        new List<string> { "Purple_Hat", "Purple Hat", "0", "hats" },
                        new List<string> { "Brown_Hat", "Brown Hat", "0", "hats" },
                        new List<string> { "Tree_Hat", "Tree Hat", "0", "trees" },
                        new List<string> { "Carrot_Hat", "Carrot Hat", "0", "carrots" },
                        new List<string> { "Pumpkin_Hat", "Pumpkin Hat", "0", "pumpkins" },
                        new List<string> { "Sunflower_Hat", "Sunflower Hat", "0", "sunflowers" },
                        new List<string> { "Cactus_Hat", "Cactus Hat", "0", "cactus" },
                        new List<string> { "Dinosaur_Hat", "Dinosaur Hat", "1", "dinosaurs" },
                        new List<string> { "Top_Hat", "Top Hat", "1", "top_hat" },
                        new List<string> { "Gold_Hat", "Gold Hat", "1", "mazes" }
                    }
                );

                // 11. sunflowers table (petal rankings & 5x bonus eligibility)
                var sfRows = snapshot.Sunflowers.Select(s => new List<string>
                {
                    s.X.ToString(CultureInfo.InvariantCulture),
                    s.Y.ToString(CultureInfo.InvariantCulture),
                    s.Petals.ToString(CultureInfo.InvariantCulture),
                    s.MaxPetals.ToString(CultureInfo.InvariantCulture),
                    s.IsMaxPetals ? "1" : "0",
                    s.Bonus5xEligible ? "1" : "0"
                }).ToList();
                tables["sunflowers"] = (
                    new List<string> { "x", "y", "petals", "max_petals", "is_max_petals", "bonus_5x_eligible" },
                    sfRows
                );

                // 12. pumpkin_patches table (contiguous pumpkin patch readiness)
                var patchRows = snapshot.PumpkinPatches.Select(p => new List<string>
                {
                    p.PatchId.ToString(CultureInfo.InvariantCulture),
                    p.MinX.ToString(CultureInfo.InvariantCulture),
                    p.MinY.ToString(CultureInfo.InvariantCulture),
                    p.MaxX.ToString(CultureInfo.InvariantCulture),
                    p.MaxY.ToString(CultureInfo.InvariantCulture),
                    p.Width.ToString(CultureInfo.InvariantCulture),
                    p.Height.ToString(CultureInfo.InvariantCulture),
                    p.ReadyTiles.ToString(CultureInfo.InvariantCulture),
                    p.TotalTiles.ToString(CultureInfo.InvariantCulture),
                    p.IsGiantReady ? "1" : "0"
                }).ToList();
                tables["pumpkin_patches"] = (
                    new List<string> { "patch_id", "min_x", "min_y", "max_x", "max_y", "width", "height", "ready_tiles", "total_tiles", "is_giant_ready" },
                    patchRows
                );

                // 13. maze_grid table (spatial maze walls & treasure locations)
                var mazeRows = snapshot.MazeCells.Select(mc => new List<string>
                {
                    mc.X.ToString(CultureInfo.InvariantCulture),
                    mc.Y.ToString(CultureInfo.InvariantCulture),
                    mc.HasTreasure ? "1" : "0",
                    mc.EntityName ?? "Hedge"
                }).ToList();
                tables["maze_grid"] = (
                    new List<string> { "x", "y", "has_treasure", "entity_name" },
                    mazeRows
                );

                // 14. dino_state table (dinosaur body segments & apple locations)
                var dinoRows = snapshot.DinoSegments.Select(ds => new List<string>
                {
                    ds.EntityType ?? "Dinosaur",
                    ds.X.ToString(CultureInfo.InvariantCulture),
                    ds.Y.ToString(CultureInfo.InvariantCulture),
                    ds.SegmentIndex.ToString(CultureInfo.InvariantCulture)
                }).ToList();
                tables["dino_state"] = (
                    new List<string> { "entity_type", "x", "y", "segment_index" },
                    dinoRows
                );

                // 15. Track drone_traffic heat-map & drone_actions movement telemetry
                string nowStamp = DateTime.UtcNow.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                if (!tables.ContainsKey("drone_actions"))
                {
                    tables["drone_actions"] = (
                        new List<string> { "id", "drone_id", "action", "x", "y", "detail", "logged_utc" },
                        new List<List<string>>()
                    );
                }
                foreach (var d in snapshot.Drones)
                {
                    bool moved = !lastDronePositions.TryGetValue(d.DroneId, out var prev) || prev.X != d.X || prev.Y != d.Y;
                    if (moved)
                    {
                        lastDronePositions[d.DroneId] = (d.X, d.Y);
                        var key = (d.X, d.Y);
                        int visits = droneTraffic.TryGetValue(key, out var cur) ? cur.Count + 1 : 1;
                        droneTraffic[key] = (visits, d.DroneId, nowStamp);

                        var actTbl = tables["drone_actions"];
                        actTbl.Rows.Add(new List<string>
                        {
                            (actTbl.Rows.Count + 1).ToString(CultureInfo.InvariantCulture),
                            d.DroneId.ToString(CultureInfo.InvariantCulture),
                            d.IsRunning ? "move" : "idle",
                            d.X.ToString(CultureInfo.InvariantCulture),
                            d.Y.ToString(CultureInfo.InvariantCulture),
                            d.ActiveFile ?? "",
                            nowStamp
                        });
                        if (actTbl.Rows.Count > 400) actTbl.Rows.RemoveAt(0);
                    }
                }
                var trafficRows = droneTraffic
                    .OrderByDescending(kv => kv.Value.Count)
                    .Select(kv => new List<string>
                    {
                        kv.Key.X.ToString(CultureInfo.InvariantCulture),
                        kv.Key.Y.ToString(CultureInfo.InvariantCulture),
                        kv.Value.Count.ToString(CultureInfo.InvariantCulture),
                        kv.Value.LastDroneId.ToString(CultureInfo.InvariantCulture),
                        kv.Value.LastSeenUtc
                    }).ToList();
                tables["drone_traffic"] = (
                    new List<string> { "x", "y", "visit_count", "last_drone_id", "last_seen_utc" },
                    trafficRows
                );

                // 16. Append periodic resource_history time-series samples (every >= 3 seconds)
                if (!tables.ContainsKey("resource_history"))
                {
                    tables["resource_history"] = (
                        new List<string> { "id", "tick", "logged_utc", "resource_name", "amount" },
                        new List<List<string>>()
                    );
                }
                if ((DateTime.UtcNow - lastResourceHistoryUtc).TotalSeconds >= 3.0 && snapshot.Resources.Count > 0)
                {
                    lastResourceHistoryUtc = DateTime.UtcNow;
                    historyTick++;
                    var rh = tables["resource_history"];
                    foreach (var kv in snapshot.Resources)
                    {
                        if (kv.Value <= 0 && historyTick > 1) continue;
                        rh.Rows.Add(new List<string>
                        {
                            (rh.Rows.Count + 1).ToString(CultureInfo.InvariantCulture),
                            historyTick.ToString(CultureInfo.InvariantCulture),
                            nowStamp,
                            kv.Key,
                            Math.Floor(kv.Value).ToString(CultureInfo.InvariantCulture)
                        });
                    }
                    while (rh.Rows.Count > 600) rh.Rows.RemoveAt(0);
                }

                // 17. Preserve persistent cross-language tables across syncs
                if (!tables.ContainsKey("polyglot_bus"))
                {
                    tables["polyglot_bus"] = (
                        new List<string> { "channel", "key", "value", "source_lang", "updated_utc" },
                        new List<List<string>>()
                    );
                }
                if (!tables.ContainsKey("harvest_log"))
                {
                    tables["harvest_log"] = (
                        new List<string> { "id", "crop_id", "resource_name", "amount", "source_lang", "logged_utc" },
                        new List<List<string>>()
                    );
                }

                RebuildSchemaMetadataLocked();
            }
        }

        public void RecordDroneAction(int droneId, string action, int x, int y, string detail)
        {
            lock (gate)
            {
                if (!tables.TryGetValue("drone_actions", out var actTbl))
                {
                    actTbl = (new List<string> { "id", "drone_id", "action", "x", "y", "detail", "logged_utc" }, new List<List<string>>());
                    tables["drone_actions"] = actTbl;
                }
                actTbl.Rows.Add(new List<string>
                {
                    (actTbl.Rows.Count + 1).ToString(CultureInfo.InvariantCulture),
                    droneId.ToString(CultureInfo.InvariantCulture),
                    action ?? "action",
                    x.ToString(CultureInfo.InvariantCulture),
                    y.ToString(CultureInfo.InvariantCulture),
                    detail ?? "",
                    DateTime.UtcNow.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
                });
                if (actTbl.Rows.Count > 400) actTbl.Rows.RemoveAt(0);
                RebuildSchemaMetadataLocked();
            }
        }

        public void RegisterCustomView(string viewName, string createViewSql)
        {
            if (string.IsNullOrWhiteSpace(viewName) || string.IsNullOrWhiteSpace(createViewSql)) return;
            lock (gate)
            {
                customViews[viewName.Trim()] = createViewSql.Trim();
            }
        }

        public Dictionary<string, string> GetCustomViews()
        {
            lock (gate)
            {
                return new Dictionary<string, string>(customViews, StringComparer.OrdinalIgnoreCase);
            }
        }

        public void ResetTelemetryForSaveSwitch()
        {
            lock (gate)
            {
                lastDronePositions.Clear();
                droneTraffic.Clear();
                historyTick = 0;
                lastResourceHistoryUtc = DateTime.MinValue;
                if (tables.ContainsKey("resource_history")) tables["resource_history"].Rows.Clear();
                if (tables.ContainsKey("drone_actions")) tables["drone_actions"].Rows.Clear();
                if (tables.ContainsKey("drone_traffic")) tables["drone_traffic"].Rows.Clear();
                RebuildSchemaMetadataLocked();
            }
        }

        /// <summary>Upserts a shared value into the SQLite polyglot_bus table for Java, R, and SQL scripts.</summary>
        public void PublishPolyglot(string channel, string key, string value, string sourceLang)
        {
            channel = string.IsNullOrWhiteSpace(channel) ? "shared" : channel.Trim();
            key = (key ?? "").Trim();
            value = value ?? "";
            sourceLang = string.IsNullOrWhiteSpace(sourceLang) ? "polyglot" : sourceLang.Trim();
            string stamp = DateTime.UtcNow.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

            lock (gate)
            {
                if (!tables.TryGetValue("polyglot_bus", out var bus))
                {
                    bus = (new List<string> { "channel", "key", "value", "source_lang", "updated_utc" }, new List<List<string>>());
                    tables["polyglot_bus"] = bus;
                }
                var existing = bus.Rows.FirstOrDefault(r =>
                    r.Count >= 2 &&
                    r[0].Equals(channel, StringComparison.OrdinalIgnoreCase) &&
                    r[1].Equals(key, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    existing[2] = value;
                    existing[3] = sourceLang;
                    existing[4] = stamp;
                }
                else
                {
                    bus.Rows.Add(new List<string> { channel, key, value, sourceLang, stamp });
                }
                RebuildSchemaMetadataLocked();
            }
        }

        public string FetchPolyglot(string channel, string key)
        {
            channel = string.IsNullOrWhiteSpace(channel) ? "shared" : channel.Trim();
            key = (key ?? "").Trim();
            lock (gate)
            {
                if (!tables.TryGetValue("polyglot_bus", out var bus)) return "";
                var row = bus.Rows.FirstOrDefault(r =>
                    r.Count >= 3 &&
                    r[0].Equals(channel, StringComparison.OrdinalIgnoreCase) &&
                    r[1].Equals(key, StringComparison.OrdinalIgnoreCase));
                return row != null ? row[2] : "";
            }
        }

        public void LogHarvest(string cropId, string resourceName, double amount, string sourceLang)
        {
            lock (gate)
            {
                if (!tables.TryGetValue("harvest_log", out var log))
                {
                    log = (new List<string> { "id", "crop_id", "resource_name", "amount", "source_lang", "logged_utc" }, new List<List<string>>());
                    tables["harvest_log"] = log;
                }
                log.Rows.Add(new List<string>
                {
                    (log.Rows.Count + 1).ToString(CultureInfo.InvariantCulture),
                    cropId ?? "",
                    resourceName ?? "",
                    amount.ToString("0.##", CultureInfo.InvariantCulture),
                    sourceLang ?? "farm",
                    DateTime.UtcNow.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
                });
                if (log.Rows.Count > 200) log.Rows.RemoveAt(0);
                RebuildSchemaMetadataLocked();
            }
        }

        private void RebuildSchemaMetadataLocked()
        {
            schema.Clear();
            foreach (var kv in tables)
            {
                var meta = new SqlTableSchema { Name = kv.Key, RowCount = kv.Value.Rows.Count };
                for (int i = 0; i < kv.Value.Columns.Count; i++)
                {
                    string col = kv.Value.Columns[i];
                    string fk = col == "crop_id" ? "crops.id"
                        : col == "resource_name" && kv.Key != "player_resources" ? "player_resources.resource_name"
                        : null;
                    string colType = col == "id" || col == "tile_id" || col == "drone_id" || col == "patch_id" ||
                        col == "x" || col == "y" || col == "pos_x" || col == "pos_y" ||
                        col == "companion_x" || col == "companion_y" || col == "min_x" || col == "min_y" ||
                        col == "max_x" || col == "max_y" || col == "width" || col == "height" ||
                        col == "ready_tiles" || col == "total_tiles" || col == "is_giant_ready" ||
                        col == "petals" || col == "max_petals" || col == "is_max_petals" || col == "bonus_5x_eligible" ||
                        col == "has_treasure" || col == "segment_index" || col == "visit_count" || col == "last_drone_id" ||
                        col == "tick" || col == "growth_pct" || col == "is_ready" || col == "requires_tilled" ||
                        col == "is_running" || col == "is_tilled" || col == "is_special" ||
                        col == "bonus_multiplier" || col.Contains("yield") || col == "amount" || col == "cost_amount" ||
                        col == "level" || col == "unlocked"
                        ? "INTEGER"
                        : (col == "growth_seconds" || col == "water_level" ? "REAL" : "TEXT");
                    meta.Columns.Add((col, colType, i == 0, fk));
                }
                schema.Add(meta);
            }
        }

        public IReadOnlyList<SqlTableSchema> GetSchema()
        {
            RefreshFromLiveGame();
            lock (gate) return schema.ToList();
        }

        public (List<string> Columns, List<List<string>> Rows) ReadTable(string name)
        {
            RefreshFromLiveGame();
            lock (gate)
            {
                return tables.TryGetValue(name ?? "", out var t)
                    ? (new List<string>(t.Columns), t.Rows.Select(r => new List<string>(r)).ToList())
                    : (new List<string>(), new List<List<string>>());
            }
        }

        /// <summary>
        /// Executes SQL against the live relational farm database.
        /// Supports SELECT (projections, aliases, DISTINCT, INNER/LEFT JOIN, WHERE with AND/OR/comparisons/LIKE,
        /// GROUP BY + COUNT/SUM/AVG/MIN/MAX, ORDER BY ASC/DESC, LIMIT), INSERT INTO, UPDATE, DELETE, CREATE TABLE,
        /// PRAGMA table_info(...), and /tables.
        /// </summary>
        public SqlResultSet Execute(string sql)
        {
            RefreshFromLiveGame();
            var sw = Stopwatch.StartNew();
            string trimmed = StripTrailingSemicolon(StripLineComments(sql ?? "")).Trim();
            var result = new SqlResultSet { Sql = trimmed };

            if (string.IsNullOrEmpty(trimmed))
            {
                result.Error = "Empty SQL statement.";
                return result;
            }

            lock (gate)
            {
                QueryHistory.Insert(0, trimmed);
                if (QueryHistory.Count > 25) QueryHistory.RemoveAt(QueryHistory.Count - 1);

                try
                {
                    if (trimmed.Equals("/tables", StringComparison.OrdinalIgnoreCase) ||
                        trimmed.Equals(".tables", StringComparison.OrdinalIgnoreCase))
                    {
                        result.Columns = new List<string> { "table_name", "row_count", "columns" };
                        foreach (var s in schema)
                            result.Rows.Add(new List<string> { s.Name, s.RowCount.ToString(CultureInfo.InvariantCulture), s.Columns.Count.ToString(CultureInfo.InvariantCulture) });
                    }
                    else if (trimmed.StartsWith("PRAGMA", StringComparison.OrdinalIgnoreCase))
                    {
                        ExecutePragmaLocked(trimmed, result);
                    }
                    else if (trimmed.StartsWith("CREATE", StringComparison.OrdinalIgnoreCase))
                    {
                        ExecuteCreateTableLocked(trimmed, result);
                    }
                    else if (trimmed.StartsWith("INSERT", StringComparison.OrdinalIgnoreCase))
                    {
                        ExecuteInsertLocked(trimmed, result);
                    }
                    else if (trimmed.StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase))
                    {
                        ExecuteUpdateLocked(trimmed, result);
                    }
                    else if (trimmed.StartsWith("DELETE", StringComparison.OrdinalIgnoreCase))
                    {
                        ExecuteDeleteLocked(trimmed, result);
                    }
                    else
                    {
                        ExecuteSelectLocked(trimmed, result);
                    }
                }
                catch (Exception ex)
                {
                    result.Error = ex.Message;
                }
            }

            result.ExecutionMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2);
            LastResult = result;
            QueryExecuted?.Invoke(result);
            return result;
        }

        private void ExecutePragmaLocked(string sql, SqlResultSet result)
        {
            var m = Regex.Match(sql, @"table_info\s*\(\s*['""]?([A-Za-z_]\w*)['""]?\s*\)", RegexOptions.IgnoreCase);
            if (!m.Success)
            {
                result.Error = "Supported PRAGMA: PRAGMA table_info(table_name)";
                return;
            }
            string name = m.Groups[1].Value;
            var meta = schema.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (meta == null)
            {
                result.Error = "Table '" + name + "' not found.";
                return;
            }
            result.Columns = new List<string> { "cid", "name", "type", "pk", "fk" };
            for (int i = 0; i < meta.Columns.Count; i++)
            {
                var c = meta.Columns[i];
                result.Rows.Add(new List<string> { i.ToString(CultureInfo.InvariantCulture), c.Name, c.Type, c.IsPk ? "1" : "0", c.FkTarget ?? "" });
            }
        }

        private void ExecuteCreateTableLocked(string sql, SqlResultSet result)
        {
            var viewMatch = Regex.Match(sql, @"CREATE\s+(?:OR\s+REPLACE\s+)?VIEW\s+(?:IF\s+NOT\s+EXISTS\s+)?([A-Za-z_]\w*)\s+AS\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (viewMatch.Success)
            {
                string viewName = viewMatch.Groups[1].Value;
                string viewSelect = viewMatch.Groups[2].Value.Trim();
                customViews[viewName] = "CREATE VIEW \"" + viewName + "\" AS " + viewSelect;
                result.Columns = new List<string> { "status" };
                result.Rows.Add(new List<string> { "Created view " + viewName });
                return;
            }

            var m = Regex.Match(sql, @"CREATE\s+TABLE\s+(?:IF\s+NOT\s+EXISTS\s+)?([A-Za-z_]\w*)\s*\((.+)\)", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (!m.Success) { result.Error = "Invalid CREATE TABLE / CREATE VIEW syntax."; return; }
            string name = m.Groups[1].Value;
            if (!tables.ContainsKey(name))
            {
                var cols = SplitTopLevel(m.Groups[2].Value, ',')
                    .Select(p => p.Trim().Split(new[] { ' ', '\t', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault())
                    .Where(c => !string.IsNullOrEmpty(c) && !c.Equals("PRIMARY", StringComparison.OrdinalIgnoreCase) && !c.Equals("FOREIGN", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                tables[name] = (cols, new List<List<string>>());
                RebuildSchemaMetadataLocked();
            }
            result.Columns = new List<string> { "status" };
            result.Rows.Add(new List<string> { "Created table " + name });
        }

        private void ExecuteInsertLocked(string sql, SqlResultSet result)
        {
            var m = Regex.Match(sql, @"INSERT\s+(?:OR\s+REPLACE\s+)?INTO\s+([A-Za-z_]\w*)\s*(?:\(([^)]*)\))?\s*VALUES\s*\((.+)\)", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (!m.Success) { result.Error = "Invalid INSERT INTO syntax."; return; }
            string tableName = m.Groups[1].Value;
            if (!tables.TryGetValue(tableName, out var tbl)) { result.Error = "Table '" + tableName + "' not found."; return; }

            var vals = SplitTopLevel(m.Groups[3].Value, ',').Select(Unquote).ToList();
            var row = Enumerable.Repeat("", tbl.Columns.Count).ToList();
            if (m.Groups[2].Success)
            {
                var colNames = SplitTopLevel(m.Groups[2].Value, ',').Select(c => c.Trim()).ToList();
                for (int i = 0; i < colNames.Count && i < vals.Count; i++)
                {
                    int idx = tbl.Columns.FindIndex(c => c.Equals(colNames[i], StringComparison.OrdinalIgnoreCase));
                    if (idx >= 0) row[idx] = vals[i];
                }
            }
            else
            {
                for (int i = 0; i < tbl.Columns.Count && i < vals.Count; i++) row[i] = vals[i];
            }

            tbl.Rows.Add(row);
            result.Changes = 1;
            RebuildSchemaMetadataLocked();
            result.Columns = new List<string> { "changes" };
            result.Rows.Add(new List<string> { "1" });
        }

        private void ExecuteUpdateLocked(string sql, SqlResultSet result)
        {
            var m = Regex.Match(sql, @"UPDATE\s+([A-Za-z_]\w*)\s+SET\s+(.+?)(?:\s+WHERE\s+(.+))?$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (!m.Success) { result.Error = "Invalid UPDATE syntax."; return; }
            string tableName = m.Groups[1].Value;
            if (!tables.TryGetValue(tableName, out var tbl)) { result.Error = "Table '" + tableName + "' not found."; return; }

            var assigns = SplitTopLevel(m.Groups[2].Value, ',')
                .Select(a => a.Split(new[] { '=' }, 2))
                .Where(p => p.Length == 2)
                .Select(p => (Col: p[0].Trim(), Val: Unquote(p[1])))
                .ToList();
            string whereClause = m.Groups[3].Success ? m.Groups[3].Value.Trim() : null;

            int updated = 0;
            foreach (var row in tbl.Rows)
            {
                var rowMap = BuildRowMap(tableName, tableName, tbl.Columns, row);
                if (!string.IsNullOrEmpty(whereClause) && !EvaluateWhere(whereClause, rowMap)) continue;
                foreach (var a in assigns)
                {
                    int idx = tbl.Columns.FindIndex(c => c.Equals(a.Col, StringComparison.OrdinalIgnoreCase));
                    if (idx >= 0) row[idx] = a.Val;
                }
                updated++;
            }
            result.Changes = updated;
            result.Columns = new List<string> { "changes" };
            result.Rows.Add(new List<string> { updated.ToString(CultureInfo.InvariantCulture) });
        }

        private void ExecuteDeleteLocked(string sql, SqlResultSet result)
        {
            var m = Regex.Match(sql, @"DELETE\s+FROM\s+([A-Za-z_]\w*)(?:\s+WHERE\s+(.+))?$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (!m.Success) { result.Error = "Invalid DELETE syntax."; return; }
            string tableName = m.Groups[1].Value;
            if (!tables.TryGetValue(tableName, out var tbl)) { result.Error = "Table '" + tableName + "' not found."; return; }

            string whereClause = m.Groups[2].Success ? m.Groups[2].Value.Trim() : null;
            int before = tbl.Rows.Count;
            tbl.Rows.RemoveAll(row =>
            {
                if (string.IsNullOrEmpty(whereClause)) return true;
                return EvaluateWhere(whereClause, BuildRowMap(tableName, tableName, tbl.Columns, row));
            });
            int deleted = before - tbl.Rows.Count;
            result.Changes = deleted;
            RebuildSchemaMetadataLocked();
            result.Columns = new List<string> { "changes" };
            result.Rows.Add(new List<string> { deleted.ToString(CultureInfo.InvariantCulture) });
        }

        private void ExecuteSelectLocked(
            string sql,
            SqlResultSet result,
            Dictionary<string, (List<string> Columns, List<List<string>> Rows)> cteScope = null,
            HashSet<string> resolvingViews = null)
        {
            var localScope = cteScope != null
                ? new Dictionary<string, (List<string> Columns, List<List<string>> Rows)>(cteScope, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, (List<string> Columns, List<List<string>> Rows)>(StringComparer.OrdinalIgnoreCase);

            string working = sql.Trim();
            if (working.StartsWith("WITH", StringComparison.OrdinalIgnoreCase))
            {
                if (!MaterializeCtesLocked(working, localScope, resolvingViews, out working, out string cteErr))
                {
                    result.Error = cteErr;
                    return;
                }
            }

            var selectMatch = Regex.Match(
                working,
                @"^SELECT\s+(DISTINCT\s+)?(.+?)\s+FROM\s+([A-Za-z_]\w*)(?:\s+(?:AS\s+)?([A-Za-z_]\w*))?(.*)$",
                RegexOptions.IgnoreCase | RegexOptions.Singleline);

            if (!selectMatch.Success)
            {
                result.Error = "Syntax error: expected SELECT <columns> FROM <table>.";
                return;
            }

            bool distinct = selectMatch.Groups[1].Success;
            string selectListRaw = selectMatch.Groups[2].Value.Trim();
            string baseTableName = selectMatch.Groups[3].Value;
            string baseAlias = selectMatch.Groups[4].Success && !IsSqlClauseKeyword(selectMatch.Groups[4].Value)
                ? selectMatch.Groups[4].Value
                : baseTableName;
            string rest = selectMatch.Groups[5].Value ?? "";
            if (selectMatch.Groups[4].Success && IsSqlClauseKeyword(selectMatch.Groups[4].Value))
                rest = selectMatch.Groups[4].Value + rest;

            if (!TryResolveTableOrViewLocked(baseTableName, localScope, resolvingViews, out var baseTbl, out string baseErr))
            {
                result.Error = baseErr ?? ("Table '" + baseTableName + "' not found. Run /tables to list live farm SQLite tables.");
                return;
            }

            // Build initial joined row set as list of dictionaries (qualified + unqualified column names)
            var joinedColOrder = new List<string>();
            foreach (var c in baseTbl.Columns) joinedColOrder.Add(c);
            var rows = baseTbl.Rows.Select(r => BuildRowMap(baseTableName, baseAlias, baseTbl.Columns, r)).ToList();

            // Parse sequential JOIN clauses
            var joinPattern = new Regex(
                @"^\s*(LEFT\s+(?:OUTER\s+)?|INNER\s+)?JOIN\s+([A-Za-z_]\w*)(?:\s+(?:AS\s+)?([A-Za-z_]\w*))?\s+ON\s+([A-Za-z_][\w.]*)\s*=\s*([A-Za-z_][\w.]*)",
                RegexOptions.IgnoreCase);

            while (true)
            {
                var jm = joinPattern.Match(rest);
                if (!jm.Success) break;
                bool isLeft = jm.Groups[1].Success && jm.Groups[1].Value.Trim().StartsWith("LEFT", StringComparison.OrdinalIgnoreCase);
                string joinTable = jm.Groups[2].Value;
                string joinAlias = jm.Groups[3].Success && !IsSqlClauseKeyword(jm.Groups[3].Value) ? jm.Groups[3].Value : joinTable;
                string leftKey = jm.Groups[4].Value.Trim();
                string rightKey = jm.Groups[5].Value.Trim();
                rest = rest.Substring(jm.Length);

                if (!TryResolveTableOrViewLocked(joinTable, localScope, resolvingViews, out var jt, out string joinErr))
                {
                    result.Error = joinErr ?? ("Joined table '" + joinTable + "' not found.");
                    return;
                }

                foreach (var c in jt.Columns)
                    if (!joinedColOrder.Contains(c, StringComparer.OrdinalIgnoreCase)) joinedColOrder.Add(c);

                var nextRows = new List<Dictionary<string, string>>();
                foreach (var leftRow in rows)
                {
                    bool matchedAny = false;
                    foreach (var jr in jt.Rows)
                    {
                        var rightRow = BuildRowMap(joinTable, joinAlias, jt.Columns, jr);
                        string lv = ResolveValue(leftRow, leftKey) ?? ResolveValue(rightRow, leftKey);
                        string rv = ResolveValue(rightRow, rightKey) ?? ResolveValue(leftRow, rightKey);
                        if (lv != null && rv != null && lv.Equals(rv, StringComparison.OrdinalIgnoreCase))
                        {
                            matchedAny = true;
                            var merged = new Dictionary<string, string>(leftRow, StringComparer.OrdinalIgnoreCase);
                            foreach (var kv in rightRow)
                            {
                                if (kv.Key.Contains(".") || !merged.ContainsKey(kv.Key))
                                    merged[kv.Key] = kv.Value;
                            }
                            nextRows.Add(merged);
                        }
                    }
                    if (!matchedAny && isLeft)
                    {
                        var merged = new Dictionary<string, string>(leftRow, StringComparer.OrdinalIgnoreCase);
                        foreach (var c in jt.Columns)
                        {
                            merged[joinAlias + "." + c] = "";
                            merged[joinTable + "." + c] = "";
                            if (!merged.ContainsKey(c)) merged[c] = "";
                        }
                        nextRows.Add(merged);
                    }
                }
                rows = nextRows;
            }

            // Extract WHERE, GROUP BY, ORDER BY, LIMIT clauses
            string whereClause = ExtractClause(ref rest, "WHERE", "GROUP BY", "ORDER BY", "LIMIT");
            string groupByClause = ExtractClause(ref rest, "GROUP BY", "ORDER BY", "LIMIT");
            string orderByClause = ExtractClause(ref rest, "ORDER BY", "LIMIT");
            string limitClause = ExtractClause(ref rest, "LIMIT");

            if (!string.IsNullOrEmpty(whereClause))
                rows = rows.Where(r => EvaluateWhere(whereClause, r)).ToList();

            var selectItems = ParseSelectItems(selectListRaw, joinedColOrder);
            bool hasAggregates = selectItems.Any(it => it.AggFunc != null);
            bool hasWindows = selectItems.Any(it => it.WindowFunc != null);

            List<Dictionary<string, string>> projectedRows;
            if ((!string.IsNullOrEmpty(groupByClause) || hasAggregates) && !hasWindows)
            {
                var groupCols = string.IsNullOrEmpty(groupByClause)
                    ? Array.Empty<string>()
                    : SplitTopLevel(groupByClause, ',').Select(c => c.Trim()).Where(c => c.Length > 0).ToArray();
                var groups = groupCols.Length == 0
                    ? new List<IGrouping<string, Dictionary<string, string>>> { rows.GroupBy(_ => "__all__").FirstOrDefault() }.Where(g => g != null).ToList()
                    : rows.GroupBy(
                        r => string.Join("\u001F", groupCols.Select(gc => ResolveValue(r, gc) ?? "")),
                        StringComparer.OrdinalIgnoreCase).ToList();

                projectedRows = new List<Dictionary<string, string>>();
                foreach (var g in groups)
                {
                    var outRow = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var it in selectItems)
                        outRow[it.OutputName] = EvaluateAggregateOrScalar(it, g.ToList());
                    projectedRows.Add(outRow);
                }
            }
            else
            {
                // Compute any SQL Window Functions (ROW_NUMBER, RANK, DENSE_RANK, LAG, LEAD, SUM/AVG/COUNT/MIN/MAX OVER)
                var windowOutputs = new Dictionary<SelectItem, string[]>();
                if (hasWindows)
                {
                    foreach (var it in selectItems)
                    {
                        if (it.WindowFunc != null)
                            windowOutputs[it] = EvaluateWindowFunction(it, rows);
                    }
                }

                projectedRows = new List<Dictionary<string, string>>(rows.Count);
                for (int rIdx = 0; rIdx < rows.Count; rIdx++)
                {
                    var r = rows[rIdx];
                    var outRow = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var it in selectItems)
                    {
                        if (it.WindowFunc != null && windowOutputs.TryGetValue(it, out var vals))
                            outRow[it.OutputName] = rIdx < vals.Length ? vals[rIdx] : "";
                        else
                            outRow[it.OutputName] = EvaluateExpression(it.Expr, r);
                    }
                    projectedRows.Add(outRow);
                }
            }

            if (!string.IsNullOrEmpty(orderByClause))
            {
                var om = Regex.Match(orderByClause.Trim(), @"^([A-Za-z_][\w.]*)(?:\s+(ASC|DESC))?", RegexOptions.IgnoreCase);
                if (om.Success)
                {
                    string col = om.Groups[1].Value;
                    bool desc = om.Groups[2].Success && om.Groups[2].Value.Equals("DESC", StringComparison.OrdinalIgnoreCase);
                    projectedRows.Sort((a, b) =>
                    {
                        string av = ResolveValue(a, col) ?? "";
                        string bv = ResolveValue(b, col) ?? "";
                        int cmp = (TryNum(av, out double an) && TryNum(bv, out double bn))
                            ? an.CompareTo(bn)
                            : string.Compare(av, bv, StringComparison.OrdinalIgnoreCase);
                        return desc ? -cmp : cmp;
                    });
                }
            }

            result.Columns = selectItems.Select(i => i.OutputName).ToList();
            var seen = distinct ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : null;
            int limit = int.MaxValue;
            if (!string.IsNullOrEmpty(limitClause) && int.TryParse(limitClause.Trim(), out int parsedLimit) && parsedLimit >= 0)
                limit = parsedLimit;

            foreach (var pr in projectedRows)
            {
                if (result.Rows.Count >= limit) break;
                var line = selectItems.Select(i => pr.TryGetValue(i.OutputName, out var v) ? v : "").ToList();
                if (seen != null && !seen.Add(string.Join("\u001F", line))) continue;
                result.Rows.Add(line);
            }
        }

        private bool TryResolveTableOrViewLocked(
            string name,
            Dictionary<string, (List<string> Columns, List<List<string>> Rows)> localScope,
            HashSet<string> resolvingViews,
            out (List<string> Columns, List<List<string>> Rows) tbl,
            out string error)
        {
            error = null;
            if (localScope != null && localScope.TryGetValue(name, out tbl)) return true;
            if (tables.TryGetValue(name, out tbl)) return true;
            if (customViews.TryGetValue(name, out string viewDdl))
            {
                var visited = resolvingViews != null
                    ? new HashSet<string>(resolvingViews, StringComparer.OrdinalIgnoreCase)
                    : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!visited.Add(name))
                {
                    error = "Circular view reference detected for view '" + name + "'.";
                    tbl = default;
                    return false;
                }
                var m = Regex.Match(viewDdl, @"\bAS\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                if (m.Success)
                {
                    var subRes = new SqlResultSet { Sql = m.Groups[1].Value.Trim() };
                    ExecuteSelectLocked(subRes.Sql, subRes, localScope, visited);
                    if (!string.IsNullOrEmpty(subRes.Error))
                    {
                        error = "View '" + name + "' failed: " + subRes.Error;
                        tbl = default;
                        return false;
                    }
                    tbl = (subRes.Columns, subRes.Rows);
                    return true;
                }
            }
            tbl = default;
            return false;
        }

        /// <summary>Parses and materializes one or more `WITH cte AS (SELECT ...), cte2 AS (...) SELECT ...` definitions.</summary>
        private bool MaterializeCtesLocked(
            string sql,
            Dictionary<string, (List<string> Columns, List<List<string>> Rows)> scope,
            HashSet<string> resolvingViews,
            out string mainSelect,
            out string error)
        {
            mainSelect = sql;
            error = null;
            int pos = 4; // skip "WITH"
            while (pos < sql.Length && char.IsWhiteSpace(sql[pos])) pos++;
            if (pos + 9 < sql.Length && sql.Substring(pos, 9).Equals("RECURSIVE", StringComparison.OrdinalIgnoreCase))
            {
                pos += 9;
                while (pos < sql.Length && char.IsWhiteSpace(sql[pos])) pos++;
            }

            while (pos < sql.Length)
            {
                var hdr = Regex.Match(sql.Substring(pos), @"^([A-Za-z_]\w*)\s+AS\s*\(", RegexOptions.IgnoreCase);
                if (!hdr.Success)
                {
                    error = "Invalid WITH CTE syntax near: " + sql.Substring(pos, Math.Min(30, sql.Length - pos));
                    return false;
                }
                string cteName = hdr.Groups[1].Value;
                int openParen = pos + hdr.Length - 1;
                int closeParen = FindMatchingParen(sql, openParen);
                if (closeParen < 0)
                {
                    error = "Unclosed '(' in CTE '" + cteName + "'.";
                    return false;
                }

                string cteBody = sql.Substring(openParen + 1, closeParen - openParen - 1).Trim();
                var cteRes = new SqlResultSet { Sql = cteBody };
                ExecuteSelectLocked(cteBody, cteRes, scope, resolvingViews);
                if (!string.IsNullOrEmpty(cteRes.Error))
                {
                    error = "CTE '" + cteName + "' error: " + cteRes.Error;
                    return false;
                }
                scope[cteName] = (cteRes.Columns, cteRes.Rows);

                pos = closeParen + 1;
                while (pos < sql.Length && char.IsWhiteSpace(sql[pos])) pos++;
                if (pos < sql.Length && sql[pos] == ',')
                {
                    pos++;
                    while (pos < sql.Length && char.IsWhiteSpace(sql[pos])) pos++;
                    continue;
                }
                mainSelect = sql.Substring(pos).Trim();
                return true;
            }

            error = "Missing main SELECT statement after WITH CTE.";
            return false;
        }

        private static int FindMatchingParen(string s, int openIdx)
        {
            int depth = 0;
            bool inSingle = false;
            for (int i = openIdx; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\'') inSingle = !inSingle;
                if (inSingle) continue;
                if (c == '(') depth++;
                else if (c == ')')
                {
                    depth--;
                    if (depth == 0) return i;
                }
            }
            return -1;
        }

        private static string[] EvaluateWindowFunction(SelectItem item, List<Dictionary<string, string>> rows)
        {
            var output = new string[rows.Count];
            if (rows.Count == 0) return output;

            var indexed = rows.Select((r, idx) => (Row: r, Index: idx)).ToList();
            IEnumerable<IGrouping<string, (Dictionary<string, string> Row, int Index)>> partitions;

            if (string.IsNullOrWhiteSpace(item.WindowPartitionBy))
            {
                partitions = indexed.GroupBy(_ => "__all__");
            }
            else
            {
                var partCols = item.WindowPartitionBy.Split(',').Select(c => c.Trim()).Where(c => c.Length > 0).ToArray();
                partitions = indexed.GroupBy(
                    x => string.Join("\u001F", partCols.Select(pc => ResolveValue(x.Row, pc) ?? "")),
                    StringComparer.OrdinalIgnoreCase);
            }

            string orderCol = null;
            bool orderDesc = false;
            if (!string.IsNullOrWhiteSpace(item.WindowOrderBy))
            {
                var om = Regex.Match(item.WindowOrderBy.Trim(), @"^([A-Za-z_][\w.]*)(?:\s+(ASC|DESC))?", RegexOptions.IgnoreCase);
                if (om.Success)
                {
                    orderCol = om.Groups[1].Value;
                    orderDesc = om.Groups[2].Success && om.Groups[2].Value.Equals("DESC", StringComparison.OrdinalIgnoreCase);
                }
            }

            foreach (var part in partitions)
            {
                var list = part.ToList();
                if (!string.IsNullOrEmpty(orderCol))
                {
                    list.Sort((a, b) =>
                    {
                        string av = ResolveValue(a.Row, orderCol) ?? "";
                        string bv = ResolveValue(b.Row, orderCol) ?? "";
                        int cmp = (TryNum(av, out double an) && TryNum(bv, out double bn))
                            ? an.CompareTo(bn)
                            : string.Compare(av, bv, StringComparison.OrdinalIgnoreCase);
                        return orderDesc ? -cmp : cmp;
                    });
                }

                string fn = item.WindowFunc;
                if (fn == "ROW_NUMBER")
                {
                    for (int i = 0; i < list.Count; i++)
                        output[list[i].Index] = (i + 1).ToString(CultureInfo.InvariantCulture);
                }
                else if (fn == "RANK" || fn == "DENSE_RANK")
                {
                    int rank = 1;
                    int dense = 1;
                    string prevVal = null;
                    for (int i = 0; i < list.Count; i++)
                    {
                        string curVal = !string.IsNullOrEmpty(orderCol) ? (ResolveValue(list[i].Row, orderCol) ?? "") : "";
                        bool tied = i > 0 && ((TryNum(curVal, out double cn) && TryNum(prevVal, out double pn))
                            ? Math.Abs(cn - pn) < 1e-9
                            : string.Equals(curVal, prevVal, StringComparison.OrdinalIgnoreCase));
                        if (i > 0 && !tied)
                        {
                            rank = i + 1;
                            dense++;
                        }
                        output[list[i].Index] = (fn == "RANK" ? rank : dense).ToString(CultureInfo.InvariantCulture);
                        prevVal = curVal;
                    }
                }
                else if (fn == "LAG" || fn == "LEAD")
                {
                    var argParts = SplitTopLevel(item.WindowArg ?? "", ',').Select(a => a.Trim()).ToList();
                    string colExpr = argParts.Count > 0 ? argParts[0] : "";
                    int offset = argParts.Count > 1 && int.TryParse(argParts[1], out int parsedOff) ? parsedOff : 1;
                    string defVal = argParts.Count > 2 ? Unquote(argParts[2]) : "";

                    for (int i = 0; i < list.Count; i++)
                    {
                        int target = fn == "LAG" ? i - offset : i + offset;
                        output[list[i].Index] = (target >= 0 && target < list.Count)
                            ? EvaluateExpression(colExpr, list[target].Row)
                            : defVal;
                    }
                }
                else if (fn == "SUM" || fn == "AVG" || fn == "COUNT" || fn == "MIN" || fn == "MAX")
                {
                    bool running = !string.IsNullOrEmpty(orderCol);
                    for (int i = 0; i < list.Count; i++)
                    {
                        var slice = running ? list.Take(i + 1).Select(x => x.Row).ToList() : list.Select(x => x.Row).ToList();
                        var synth = new SelectItem { AggFunc = fn, AggArg = string.IsNullOrEmpty(item.WindowArg) ? "*" : item.WindowArg };
                        output[list[i].Index] = EvaluateAggregateOrScalar(synth, slice);
                    }
                }
            }

            return output;
        }

        private sealed class SelectItem
        {
            public string Expr;
            public string OutputName;
            public string AggFunc;
            public string AggArg;
            public string WindowFunc;
            public string WindowArg;
            public string WindowPartitionBy;
            public string WindowOrderBy;
        }

        private static List<SelectItem> ParseSelectItems(string raw, List<string> allCols)
        {
            var items = new List<SelectItem>();
            foreach (var part in SplitTopLevel(raw, ','))
            {
                string p = part.Trim();
                if (p == "*")
                {
                    foreach (var c in allCols) items.Add(new SelectItem { Expr = c, OutputName = c });
                    continue;
                }
                string expr = p;
                string alias = null;
                var asMatch = Regex.Match(p, @"^(.+?)\s+AS\s+([A-Za-z_]\w*)$", RegexOptions.IgnoreCase);
                if (asMatch.Success)
                {
                    expr = asMatch.Groups[1].Value.Trim();
                    alias = asMatch.Groups[2].Value.Trim();
                }

                // Check for Window Function: FN(args) OVER (PARTITION BY ... ORDER BY ...)
                var winMatch = Regex.Match(
                    expr,
                    @"^(ROW_NUMBER|RANK|DENSE_RANK|LAG|LEAD|SUM|AVG|COUNT|MIN|MAX)\s*\(([^)]*)\)\s+OVER\s*\(([^)]*)\)$",
                    RegexOptions.IgnoreCase);
                if (winMatch.Success)
                {
                    string overBody = winMatch.Groups[3].Value.Trim();
                    string partBy = ExtractClause(ref overBody, "PARTITION BY", "ORDER BY");
                    string ordBy = ExtractClause(ref overBody, "ORDER BY");
                    items.Add(new SelectItem
                    {
                        Expr = expr,
                        WindowFunc = winMatch.Groups[1].Value.ToUpperInvariant(),
                        WindowArg = winMatch.Groups[2].Value.Trim(),
                        WindowPartitionBy = partBy,
                        WindowOrderBy = ordBy,
                        OutputName = alias ?? winMatch.Groups[1].Value.ToLowerInvariant()
                    });
                    continue;
                }

                var aggMatch = Regex.Match(expr, @"^(COUNT|SUM|AVG|MIN|MAX)\s*\(\s*([^)]+)\s*\)$", RegexOptions.IgnoreCase);
                if (aggMatch.Success)
                {
                    items.Add(new SelectItem
                    {
                        Expr = expr,
                        AggFunc = aggMatch.Groups[1].Value.ToUpperInvariant(),
                        AggArg = aggMatch.Groups[2].Value.Trim(),
                        OutputName = alias ?? expr
                    });
                }
                else
                {
                    string defaultName = expr.Contains(".") ? expr.Substring(expr.LastIndexOf('.') + 1) : expr;
                    items.Add(new SelectItem { Expr = expr, OutputName = alias ?? defaultName });
                }
            }
            return items;
        }

        private static string EvaluateAggregateOrScalar(SelectItem item, List<Dictionary<string, string>> group)
        {
            if (item.AggFunc == null)
                return group.Count > 0 ? EvaluateExpression(item.Expr, group[0]) : "";

            if (item.AggFunc == "COUNT")
            {
                if (item.AggArg == "*") return group.Count.ToString(CultureInfo.InvariantCulture);
                return group.Count(r => !string.IsNullOrEmpty(ResolveValue(r, item.AggArg))).ToString(CultureInfo.InvariantCulture);
            }

            var nums = new List<double>();
            foreach (var r in group)
                if (TryNum(EvaluateExpression(item.AggArg, r), out double v)) nums.Add(v);
            if (nums.Count == 0) return "0";

            double res = item.AggFunc == "SUM" ? nums.Sum()
                : item.AggFunc == "AVG" ? nums.Average()
                : item.AggFunc == "MIN" ? nums.Min()
                : nums.Max();
            return Math.Round(res, 4).ToString(CultureInfo.InvariantCulture);
        }

        private static string UnwrapOuterParens(string s)
        {
            string e = (s ?? "").Trim();
            while (e.Length >= 2 && e[0] == '(' && FindMatchingParen(e, 0) == e.Length - 1)
                e = e.Substring(1, e.Length - 2).Trim();
            return e;
        }

        private static string EvaluateExpression(string expr, Dictionary<string, string> row)
        {
            string e = UnwrapOuterParens(expr);

            // Simple binary arithmetic e.g. r.amount / p.cost_amount or current_yield * 2
            var mathMatch = Regex.Match(e, @"^([A-Za-z0-9_.']+)\s*([+\-*/])\s*([A-Za-z0-9_.']+)$");
            if (mathMatch.Success)
            {
                string ls = ResolveValue(row, mathMatch.Groups[1].Value) ?? Unquote(mathMatch.Groups[1].Value);
                string rs = ResolveValue(row, mathMatch.Groups[3].Value) ?? Unquote(mathMatch.Groups[3].Value);
                if (TryNum(ls, out double ln) && TryNum(rs, out double rn))
                {
                    double v = mathMatch.Groups[2].Value == "+" ? ln + rn
                        : mathMatch.Groups[2].Value == "-" ? ln - rn
                        : mathMatch.Groups[2].Value == "*" ? ln * rn
                        : (Math.Abs(rn) < 1e-9 ? 0 : ln / rn);
                    return Math.Round(v, 4).ToString(CultureInfo.InvariantCulture);
                }
            }

            if ((e.StartsWith("'") && e.EndsWith("'")) || (e.StartsWith("\"") && e.EndsWith("\"")))
                return Unquote(e);

            return ResolveValue(row, e) ?? e;
        }

        private static bool EvaluateWhere(string where, Dictionary<string, string> row)
        {
            var orParts = Regex.Split(where, @"\s+OR\s+", RegexOptions.IgnoreCase);
            foreach (var orPart in orParts)
            {
                var andParts = Regex.Split(orPart, @"\s+AND\s+", RegexOptions.IgnoreCase);
                bool allTrue = true;
                foreach (var cond in andParts)
                {
                    if (!EvaluateSinglePredicate(cond.Trim(), row)) { allTrue = false; break; }
                }
                if (allTrue) return true;
            }
            return false;
        }

        private static bool EvaluateSinglePredicate(string cond, Dictionary<string, string> row)
        {
            cond = UnwrapOuterParens(cond);
            if (string.IsNullOrWhiteSpace(cond)) return false;

            var nullMatch = Regex.Match(cond, @"^([A-Za-z_][\w.]*)\s+IS\s+(NOT\s+)?NULL$", RegexOptions.IgnoreCase);
            if (nullMatch.Success)
            {
                string val = ResolveValue(row, nullMatch.Groups[1].Value);
                bool isNull = string.IsNullOrEmpty(val);
                return nullMatch.Groups[2].Success ? !isNull : isNull;
            }

            var inMatch = Regex.Match(cond, @"^([A-Za-z_][\w.]*)\s+(NOT\s+)?IN\s*\((.+)\)$", RegexOptions.IgnoreCase);
            if (inMatch.Success)
            {
                string left = ResolveValue(row, inMatch.Groups[1].Value) ?? "";
                var candidates = SplitTopLevel(inMatch.Groups[3].Value, ',').Select(Unquote).ToList();
                bool found = candidates.Any(c => (TryNum(left, out double ln) && TryNum(c, out double cn))
                    ? Math.Abs(ln - cn) < 1e-9
                    : string.Equals(left, c, StringComparison.OrdinalIgnoreCase));
                return inMatch.Groups[2].Success ? !found : found;
            }

            var m = Regex.Match(cond, @"^([A-Za-z_][\w.]*)\s*(>=|<=|!=|<>|=|>|<|LIKE)\s*(.+)$", RegexOptions.IgnoreCase);
            if (!m.Success) return false;
            string leftVal = ResolveValue(row, m.Groups[1].Value) ?? "";
            string op = m.Groups[2].Value.ToUpperInvariant();
            string rightRaw = m.Groups[3].Value.Trim();
            string rightVal = (rightRaw.StartsWith("'") || rightRaw.StartsWith("\"")) ? Unquote(rightRaw) : (ResolveValue(row, rightRaw) ?? Unquote(rightRaw));

            if (op == "LIKE")
            {
                string pat = "^" + Regex.Escape(rightVal).Replace("%", ".*").Replace("_", ".") + "$";
                return Regex.IsMatch(leftVal, pat, RegexOptions.IgnoreCase);
            }
            if (TryNum(leftVal, out double ln2) && TryNum(rightVal, out double rn2))
            {
                switch (op)
                {
                    case "=": return Math.Abs(ln2 - rn2) < 1e-9;
                    case "!=": case "<>": return Math.Abs(ln2 - rn2) >= 1e-9;
                    case ">": return ln2 > rn2;
                    case ">=": return ln2 >= rn2;
                    case "<": return ln2 < rn2;
                    case "<=": return ln2 <= rn2;
                }
            }
            int cmp = string.Compare(leftVal, rightVal, StringComparison.OrdinalIgnoreCase);
            switch (op)
            {
                case "=": return cmp == 0;
                case "!=": case "<>": return cmp != 0;
                case ">": return cmp > 0;
                case ">=": return cmp >= 0;
                case "<": return cmp < 0;
                case "<=": return cmp <= 0;
                default: return false;
            }
        }

        private static Dictionary<string, string> BuildRowMap(string tableName, string alias, List<string> cols, List<string> row)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < cols.Count && i < row.Count; i++)
            {
                string val = row[i] ?? "";
                map[cols[i]] = val;
                map[tableName + "." + cols[i]] = val;
                if (!string.IsNullOrEmpty(alias)) map[alias + "." + cols[i]] = val;
            }
            return map;
        }

        private static string ResolveValue(Dictionary<string, string> row, string key)
        {
            if (row == null || string.IsNullOrWhiteSpace(key)) return null;
            string k = key.Trim();
            if (row.TryGetValue(k, out var direct)) return direct;
            if (k.Contains("."))
            {
                string shortKey = k.Substring(k.LastIndexOf('.') + 1);
                if (row.TryGetValue(shortKey, out var fallback)) return fallback;
            }
            return null;
        }

        private static int FindTopLevelKeywordIndex(string text, string keyword, int startAt)
        {
            bool inSingle = false;
            int depth = 0;
            for (int i = startAt; i <= text.Length - keyword.Length; i++)
            {
                char c = text[i];
                if (c == '\'')
                {
                    if (inSingle && i + 1 < text.Length && text[i + 1] == '\'') { i++; continue; }
                    inSingle = !inSingle;
                    continue;
                }
                if (inSingle) continue;
                if (c == '(') { depth++; continue; }
                if (c == ')') { depth = Math.Max(0, depth - 1); continue; }
                if (depth != 0) continue;

                if (string.Compare(text, i, keyword, 0, keyword.Length, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    bool leftOk = i == 0 || (!char.IsLetterOrDigit(text[i - 1]) && text[i - 1] != '_');
                    int after = i + keyword.Length;
                    bool rightOk = after >= text.Length || (!char.IsLetterOrDigit(text[after]) && text[after] != '_');
                    if (leftOk && rightOk) return i;
                }
            }
            return -1;
        }

        private static string ExtractClause(ref string rest, string clauseName, params string[] nextClauses)
        {
            int startIdx = FindTopLevelKeywordIndex(rest, clauseName, 0);
            if (startIdx < 0) return null;
            int contentStart = startIdx + clauseName.Length;
            int contentEnd = rest.Length;
            foreach (var next in nextClauses)
            {
                int nextIdx = FindTopLevelKeywordIndex(rest, next, contentStart);
                if (nextIdx >= 0 && nextIdx < contentEnd)
                    contentEnd = nextIdx;
            }
            string captured = rest.Substring(contentStart, contentEnd - contentStart).Trim();
            rest = rest.Substring(0, startIdx) + rest.Substring(contentEnd);
            return captured;
        }

        private static bool IsSqlClauseKeyword(string word) =>
            word.Equals("WHERE", StringComparison.OrdinalIgnoreCase) ||
            word.Equals("JOIN", StringComparison.OrdinalIgnoreCase) ||
            word.Equals("INNER", StringComparison.OrdinalIgnoreCase) ||
            word.Equals("LEFT", StringComparison.OrdinalIgnoreCase) ||
            word.Equals("GROUP", StringComparison.OrdinalIgnoreCase) ||
            word.Equals("ORDER", StringComparison.OrdinalIgnoreCase) ||
            word.Equals("LIMIT", StringComparison.OrdinalIgnoreCase);

        private static string StripLineComments(string sql)
        {
            var lines = sql.Replace("\r\n", "\n").Split('\n');
            return string.Join("\n", lines.Select(l =>
            {
                bool inSingle = false;
                for (int i = 0; i < l.Length; i++)
                {
                    if (l[i] == '\'')
                    {
                        if (inSingle && i + 1 < l.Length && l[i + 1] == '\'') { i++; continue; }
                        inSingle = !inSingle;
                    }
                    else if (!inSingle && l[i] == '-' && i + 1 < l.Length && l[i + 1] == '-')
                    {
                        return l.Substring(0, i);
                    }
                }
                return l;
            }));
        }

        private static string StripTrailingSemicolon(string s)
        {
            s = s.Trim();
            while (s.EndsWith(";")) s = s.Substring(0, s.Length - 1).Trim();
            return s;
        }

        private static string Unquote(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length >= 2 && ((s[0] == '\'' && s[s.Length - 1] == '\'') || (s[0] == '"' && s[s.Length - 1] == '"')))
                return s.Substring(1, s.Length - 2).Replace("''", "'");
            return s;
        }

        private static bool TryNum(string s, out double v) =>
            double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

        private static List<string> SplitTopLevel(string input, char sep)
        {
            var parts = new List<string>();
            int depth = 0;
            bool inSingle = false;
            int start = 0;
            for (int i = 0; i < input.Length; i++)
            {
                char c = input[i];
                if (c == '\'') inSingle = !inSingle;
                else if (!inSingle)
                {
                    if (c == '(') depth++;
                    else if (c == ')') depth = Math.Max(0, depth - 1);
                    else if (c == sep && depth == 0)
                    {
                        parts.Add(input.Substring(start, i - start));
                        start = i + 1;
                    }
                }
            }
            if (start <= input.Length) parts.Add(input.Substring(start));
            return parts;
        }
    }
}
