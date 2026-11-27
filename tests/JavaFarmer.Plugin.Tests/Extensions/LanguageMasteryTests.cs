using System.Collections.Generic;
using System.Linq;
using JavaFarmer.Plugin;
using JavaFarmer.Plugin.Editor;
using JavaFarmer.Plugin.Extensions.LanguageMastery;
using JavaFarmer.Plugin.RStudio;
using JavaFarmer.Plugin.Sql;
using Xunit;

namespace JavaFarmer.Plugin.Tests.Extensions
{
    public class LanguageMasteryTests
    {
        [Fact]
        public void FarmSqliteEngine_SupportsAllTwelveGameTablesJoinsAndLiveSnapshot()
        {
            var engine = new FarmSqliteEngine();

            // Verify all 12 game-representative tables exist in schema
            var tableNames = engine.GetSchema().Select(t => t.Name).ToHashSet();
            foreach (var expected in new[]
            {
                "world_state", "drones", "crops", "planting_costs", "grounds",
                "polyculture_rules", "hats", "player_resources", "farm_tiles",
                "upgrades", "polyglot_bus", "harvest_log"
            })
            {
                Assert.Contains(expected, tableNames);
            }

            var carrotCosts = engine.Execute("SELECT * FROM planting_costs WHERE crop_id = 'Carrot'");
            Assert.Null(carrotCosts.Error);
            Assert.Equal(2, carrotCosts.Rows.Count);
            Assert.Contains(carrotCosts.Rows, r => r[2] == "Hay" && r[3] == "2");
            Assert.Contains(carrotCosts.Rows, r => r[2] == "Wood" && r[3] == "2");

            // JOIN + ORDER BY + LIMIT
            var joined = engine.Execute(
                "SELECT c.id, c.current_yield, p.resource_name, p.cost_amount " +
                "FROM crops c JOIN planting_costs p ON c.id = p.crop_id " +
                "WHERE c.id = 'Carrot' ORDER BY p.resource_name ASC");
            Assert.Null(joined.Error);
            Assert.Equal(2, joined.Rows.Count);
            Assert.Equal("Hay", joined.Rows[0][2]);
            Assert.Equal("Wood", joined.Rows[1][2]);

            // GROUP BY + COUNT / SUM
            var grouped = engine.Execute(
                "SELECT crop_id, COUNT(*) AS parts, SUM(cost_amount) AS total_cost " +
                "FROM planting_costs GROUP BY crop_id ORDER BY total_cost DESC");
            Assert.Null(grouped.Error);
            Assert.NotEmpty(grouped.Rows);

            // Grass yields 1 Hay base, 10 Hay once grass upgrade unlocked
            var before = engine.Execute("SELECT * FROM crops WHERE id = 'Grass'");
            Assert.Single(before.Rows);
            Assert.Equal("1", before.Rows[0][4]);

            engine.SyncFromSnapshot(new FarmSnapshot
            {
                SaveName = "TestFarm",
                WorldSize = 6,
                SpeedFactor = 2.25,
                UpgradeLevels = new Dictionary<string, int> { ["grass"] = 1, ["hats"] = 1 },
                Resources = new Dictionary<string, double> { ["Hay"] = 120, ["Wood"] = 95 },
                Drones = new List<(int DroneId, int X, int Y, string Hat, string ActiveFile, bool IsRunning)>
                {
                    (0, 2, 3, "Wizard_Hat", "main.java", true)
                }
            });

            var after = engine.Execute("SELECT * FROM crops WHERE id = 'Grass'");
            Assert.Single(after.Rows);
            Assert.Equal("10", after.Rows[0][4]);

            var worldSave = engine.Execute("SELECT value FROM world_state WHERE metric = 'save_name'");
            Assert.Single(worldSave.Rows);
            Assert.Equal("TestFarm", worldSave.Rows[0][0]);

            var worldSize = engine.Execute("SELECT value FROM world_state WHERE metric = 'world_size'");
            Assert.Single(worldSize.Rows);
            Assert.Equal("6", worldSize.Rows[0][0]);

            var drones = engine.Execute("SELECT pos_x, pos_y, hat, active_file FROM drones");
            Assert.Single(drones.Rows);
            Assert.Equal("2", drones.Rows[0][0]);
            Assert.Equal("3", drones.Rows[0][1]);
            Assert.Equal("Wizard_Hat", drones.Rows[0][2]);
            Assert.Equal("main.java", drones.Rows[0][3]);

            // Custom CREATE TABLE + INSERT + SELECT
            var create = engine.Execute("CREATE TABLE drone_notes (id INTEGER PRIMARY KEY, note TEXT)");
            Assert.Null(create.Error);
            var ins = engine.Execute("INSERT INTO drone_notes (id, note) VALUES (1, 'harvested')");
            Assert.Null(ins.Error);
            var noteRes = engine.Execute("SELECT note FROM drone_notes WHERE id = 1");
            Assert.Single(noteRes.Rows);
            Assert.Equal("harvested", noteRes.Rows[0][0]);
        }

        [Fact]
        public void FarmSqlBridge_ServesPolyglotJavaRSqlPipeline()
        {
            int handle = FarmSqlBridge.Instance.QueryHandle("SELECT * FROM planting_costs WHERE crop_id = 'Carrot'");
            Assert.Equal(2, FarmSqlBridge.Instance.RowCount(handle));
            Assert.Equal("Carrot", FarmSqlBridge.Instance.GetCell(handle, 0, "crop_id"));

            int rRows = FarmSqlBridge.Instance.QueryIntoRDataFrame("r_carrot_costs", "SELECT * FROM planting_costs WHERE crop_id = 'Carrot'");
            Assert.Equal(2, rRows);
            Assert.Contains(RStudioPlotRuntime.Instance.GetDataFrames(), df => df.Name == "r_carrot_costs");

            // Shared Java <-> R <-> SQL Polyglot Bus
            FarmSqlBridge.Instance.PolyglotPublish("farm", "target_crop", "Pumpkin", "java");
            FarmSqlBridge.Instance.PolyglotPublish("farm", "water_level", "0.75", "r");
            Assert.Equal("Pumpkin", FarmSqlBridge.Instance.PolyglotFetch("farm", "target_crop"));
            Assert.Equal(0.75, FarmSqlBridge.Instance.PolyglotFetchNumber("farm", "water_level"), 4);

            // Direct SQL -> RStudio barplot
            int plotCount = FarmSqlBridge.Instance.QueryAndPlotInRStudio("Crop Yields", "SELECT id, current_yield FROM crops ORDER BY current_yield DESC");
            Assert.True(plotCount >= 1);
        }

        [Fact]
        public void RStudioPlotRuntime_CapturesPlotsSummaryAndLinearModel()
        {
            var rt = new RStudioPlotRuntime();
            var plot = rt.AddBarPlot("Grass Yield", "Base,Upgraded", "1,10", "Hay");
            Assert.NotNull(plot);
            Assert.Equal(2, plot.Values.Count);

            string summary = rt.ComputeSummary("1,2,5,10");
            Assert.Contains("Min: 1.00", summary);
            Assert.Contains("Max: 10.00", summary);

            var lm = rt.FitLinearModel("1,2,3,4", "2,4,6,8");
            Assert.Equal(2.0, lm.Slope, 4);
            Assert.Equal(1.0, lm.RSquared, 4);
        }

        [Fact]
        public void InfoLanguagePicker_OverridesAndCyclesDocsLanguageIndependently()
        {
            InfoLanguagePicker.SetDocsLanguage(null);
            Assert.Equal("java", InfoLanguagePicker.EffectiveLanguage("java"));
            Assert.StartsWith("Auto (", InfoLanguagePicker.CurrentButtonLabel());

            InfoLanguagePicker.SetDocsLanguage("sql");
            Assert.Equal("sql", InfoLanguagePicker.EffectiveLanguage("java"));
            Assert.Equal("SQL", InfoLanguagePicker.CurrentButtonLabel());

            InfoLanguagePicker.SetDocsLanguage("r");
            Assert.Equal("r", InfoLanguagePicker.EffectiveLanguage("python"));

            // Cycling from Auto picks first language; resetToAuto restores Auto
            InfoLanguagePicker.CycleDocsLanguage(resetToAuto: true);
            Assert.Null(InfoLanguagePicker.SelectedDocsLanguageId);
            InfoLanguagePicker.CycleDocsLanguage();
            Assert.NotNull(InfoLanguagePicker.SelectedDocsLanguageId);
            InfoLanguagePicker.CycleDocsLanguage(resetToAuto: true);
            Assert.Null(InfoLanguagePicker.SelectedDocsLanguageId);

            var prev = LanguageContext.EnterDocs(ActiveLanguage.Resolve("python"));
            try
            {
                Assert.Equal("python", LanguageContext.DocsLanguage?.Id);
                Assert.Equal("python", LanguageContext.ForUi?.Id);
            }
            finally
            {
                LanguageContext.Restore(prev);
            }
            Assert.Null(LanguageContext.DocsLanguage);

            InfoLanguagePicker.SetDocsLanguage(null);
        }

        [Fact]
        public void LanguageMasteryExtension_LinksAllUnlocksPowerCostsAndPolyglotCapstone()
        {
            var ext = new LanguageMasteryExtension();
            Assert.NotEmpty(ext.Unlocks);
            Assert.NotEmpty(ext.Builtins);

            var oopRoot = ext.Unlocks.Single(u => u.Name == "java_oop_classes");
            Assert.Equal("variables", oopRoot.Parent);

            var polyglot = ext.Unlocks.Single(u => u.Name == "polyglot_java_r_sql");
            Assert.Equal("java_jdbc_sql", polyglot.Parent);
            Assert.Contains("power", polyglot.Cost.Select(kv => kv.Key));

            Assert.Contains(ext.Unlocks, u => u.Name == "java_oop_interfaces");
            Assert.Contains(ext.Unlocks, u => u.Name == "java_oop_inheritance" && u.Cost.Any(kv => kv.Key == "power"));
            Assert.Contains(ext.Unlocks, u => u.Name == "r_studio_plots");
            Assert.Contains(ext.Unlocks, u => u.Name == "r_studio_stats_lm" && u.Cost.Any(kv => kv.Key == "power"));
            Assert.Contains(ext.Unlocks, u => u.Name == "r_studio_dbi_sql");
            Assert.Contains(ext.Unlocks, u => u.Name == "sql_sqlite_core");
            Assert.Contains(ext.Unlocks, u => u.Name == "sql_views_cte" && u.Cost.Any(kv => kv.Key == "power"));
            Assert.All(ext.Builtins, b => Assert.False(string.IsNullOrWhiteSpace(b.Unlock)));
        }

        [Fact]
        public void OfflineNetworkGuard_BlocksExternalUrlsAndLeaderboards()
        {
            Assert.True(OfflineNetworkGuard.IsBlockedExternalUrl("https://steamcommunity.com/stats"));
            Assert.True(OfflineNetworkGuard.IsBlockedExternalUrl("http://example.com/telemetry"));
            Assert.True(OfflineNetworkGuard.IsBlockedExternalUrl("wss://socket.example.com"));
            Assert.False(OfflineNetworkGuard.IsBlockedExternalUrl("file:///C:/Saves/Save0"));
            Assert.False(OfflineNetworkGuard.IsBlockedExternalUrl("C:\\Users\\Farmer\\Saves"));

            int score = 9999;
            bool allowOriginal = GamePatches.LoadLeaderboardPrefix("hay", ref score);
            Assert.False(allowOriginal);
            Assert.Equal(0, score);
        }

        [Fact]
        public void EditorSupport_AutoCloseAndAutoDeletePairs_WorkForAllBracketsAndQuotes()
        {
            // Auto-close
            Assert.True(EditorSupport.AutoClosePair("foo(", 4, "(", out var t1, out var c1));
            Assert.Equal("foo()", t1);
            Assert.Equal(4, c1);

            Assert.True(EditorSupport.AutoClosePair("void main() {", 13, "{", out var t2, out var c2));
            Assert.Equal("void main() {}", t2);
            Assert.Equal(13, c2);

            Assert.True(EditorSupport.AutoClosePair("arr[", 4, "[", out var t3, out var c3));
            Assert.Equal("arr[]", t3);
            Assert.Equal(4, c3);

            Assert.True(EditorSupport.AutoClosePair("s = \"", 5, "\"", out var t4, out var c4));
            Assert.Equal("s = \"\"", t4);
            Assert.Equal(5, c4);

            // Skip-over duplicate closing paren when user types ')' right before existing ')'
            Assert.True(EditorSupport.AutoClosePair("foo())", 5, ")", out var t5, out var c5));
            Assert.Equal("foo()", t5);
            Assert.Equal(5, c5);

            // Auto-delete matching closer when deleting opening (, {, [, ", '
            Assert.True(EditorSupport.AutoDeletePair("foo()", "foo)", 3, out var d1, out var dc1));
            Assert.Equal("foo", d1);
            Assert.Equal(3, dc1);

            Assert.True(EditorSupport.AutoDeletePair("void f() {}", "void f() }", 9, out var d2, out var dc2));
            Assert.Equal("void f() ", d2);
            Assert.Equal(9, dc2);

            Assert.True(EditorSupport.AutoDeletePair("arr[]", "arr]", 3, out var d3, out var dc3));
            Assert.Equal("arr", d3);
            Assert.Equal(3, dc3);

            Assert.True(EditorSupport.AutoDeletePair("s = \"\"", "s = \"", 4, out var d4, out var dc4));
            Assert.Equal("s = ", d4);
            Assert.Equal(4, dc4);

            Assert.True(EditorSupport.AutoDeletePair("c = ''", "c = '", 4, out var d5, out var dc5));
            Assert.Equal("c = ", d5);
            Assert.Equal(4, dc5);

            // Nested pair deletion
            Assert.True(EditorSupport.AutoDeletePair("foo(())", "foo())", 4, out var d6, out var dc6));
            Assert.Equal("foo()", d6);
            Assert.Equal(4, dc6);

            // Must NOT delete unrelated next char when non-empty pair or normal char is deleted
            Assert.False(EditorSupport.AutoDeletePair("foo(x)", "foox)", 3, out _, out _));
            Assert.False(EditorSupport.AutoDeletePair("abc", "ab", 2, out _, out _));
        }

        [Fact]
        public void EditorSettings_ProvidesVsCodeExtensionsFormattingCommentsAndSearch()
        {
            Assert.True(EditorSettings.BundledExtensions.Count >= 4);
            Assert.Contains(EditorSettings.BundledExtensions, e => e.Id == "redhat.java");
            Assert.Contains(EditorSettings.BundledExtensions, e => e.Id == "reditorsupport.r");
            Assert.Contains(EditorSettings.BundledExtensions, e => e.Id == "beekeeper.sqlite");

            Assert.Equal("// int x = 1;", EditorSettings.ToggleCommentLine("int x = 1;", 0, "java"));
            Assert.Equal("int x = 1;", EditorSettings.ToggleCommentLine("// int x = 1;", 0, "java"));
            Assert.Equal("# x <- 1", EditorSettings.ToggleCommentLine("x <- 1", 0, "r"));
            Assert.Equal("-- SELECT 1", EditorSettings.ToggleCommentLine("SELECT 1", 0, "sql"));

            string formatted = EditorSettings.FormatCode("void main() {\nharvest();\n}", "java", "  ");
            Assert.Equal("void main() {\n  harvest();\n}", formatted);

            var matches = EditorSettings.SearchWorkspace(new Dictionary<string, string>
            {
                ["main.java"] = "harvest();\nFarmDB.query(\"SELECT * FROM crops\");",
                ["plot.r"] = "sql_plot(\"Yields\", \"SELECT * FROM crops\")"
            }, "crops");
            Assert.Equal(2, matches.Count);
        }
    }
}
