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
        public void FarmSqliteEngine_SupportsJoinGroupByOrderByInsertAndLiveSnapshot()
        {
            var engine = new FarmSqliteEngine();

            var carrotCosts = engine.Execute("SELECT * FROM planting_costs WHERE crop_id = 'Carrot'");
            Assert.Null(carrotCosts.Error);
            Assert.Equal(2, carrotCosts.Rows.Count);
            Assert.Contains(carrotCosts.Rows, r => r[2] == "Hay" && r[3] == "2");
            Assert.Contains(carrotCosts.Rows, r => r[2] == "Wood" && r[3] == "2");

            // JOIN + ORDER BY + LIMIT
            var joined = engine.Execute(
                "SELECT c.id, c.current_yield, p.resource, p.amount " +
                "FROM crops c JOIN planting_costs p ON c.id = p.crop_id " +
                "WHERE c.id = 'Carrot' ORDER BY p.resource ASC");
            Assert.Null(joined.Error);
            Assert.Equal(2, joined.Rows.Count);
            Assert.Equal("Hay", joined.Rows[0][2]);
            Assert.Equal("Wood", joined.Rows[1][2]);

            // GROUP BY + COUNT / SUM
            var grouped = engine.Execute(
                "SELECT crop_id, COUNT(*) AS parts, SUM(amount) AS total_cost " +
                "FROM planting_costs GROUP BY crop_id ORDER BY total_cost DESC");
            Assert.Null(grouped.Error);
            Assert.NotEmpty(grouped.Rows);

            // Grass yields 1 Hay base, 10 Hay once grass upgrade unlocked
            var before = engine.Execute("SELECT * FROM crops WHERE id = 'Grass'");
            Assert.Single(before.Rows);
            Assert.Equal("1", before.Rows[0][4]);

            engine.SyncFromSnapshot(new FarmSnapshot
            {
                UpgradeLevels = new Dictionary<string, int> { ["grass"] = 1 },
                Resources = new Dictionary<string, double> { ["Hay"] = 120, ["Wood"] = 95 }
            });
            var after = engine.Execute("SELECT * FROM crops WHERE id = 'Grass'");
            Assert.Single(after.Rows);
            Assert.Equal("10", after.Rows[0][4]);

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
        public void InfoLanguagePicker_OverridesDocsLanguageIndependently()
        {
            InfoLanguagePicker.SetDocsLanguage(null);
            Assert.Equal("java", InfoLanguagePicker.EffectiveLanguage("java"));

            InfoLanguagePicker.SetDocsLanguage("sql");
            Assert.Equal("sql", InfoLanguagePicker.EffectiveLanguage("java"));

            InfoLanguagePicker.SetDocsLanguage("r");
            Assert.Equal("r", InfoLanguagePicker.EffectiveLanguage("python"));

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
        public void EditorSupport_AutoClosePair_ClosesAndSkipsBracketsAndQuotes()
        {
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
        }

        [Fact]
        public void IdeEditorProfile_SwitchesPresetsExpandsLiveTemplatesAndRunsLazyVimCommands()
        {
            IdeEditorProfile.Set(IdePreset.IntelliJ);
            Assert.Equal("intellij", IdeEditorProfile.ActiveId);
            Assert.Equal("VS Code", IdeEditorProfile.GetDescriptor(IdeEditorProfile.Cycle()).DisplayName);
            Assert.Equal("LazyVim", IdeEditorProfile.GetDescriptor(IdeEditorProfile.Cycle()).DisplayName);
            Assert.Equal("IntelliJ IDEA", IdeEditorProfile.GetDescriptor(IdeEditorProfile.Cycle()).DisplayName);

            // IntelliJ Live Templates
            Assert.True(IdeEditorProfile.TryExpandLiveTemplate("    sout", 8, out var expanded, out _, out var key));
            Assert.Equal("sout", key);
            Assert.Contains("System.out.println", expanded);

            // Structure Outline
            var outline = IdeEditorProfile.ExtractStructureOutline("class Drone {\n  void harvestAll() {}\n}", "java");
            Assert.Contains(outline, o => o.Kind == "class" && o.Name == "Drone");
            Assert.Contains(outline, o => o.Kind == "method" && o.Name == "harvestAll()");

            // LazyVim modal session
            var vim = new IdeEditorProfile.LazyVimSession();
            Assert.Equal(LazyVimMode.Normal, vim.Mode);
            var r1 = vim.HandleNormalKey("<Space>", "int x = 1;", 0, "java");
            Assert.True(r1.Handled);
            var r2 = vim.HandleNormalKey("e", "int x = 1;", 0, "java");
            Assert.Equal("toggle_explorer", r2.Action);

            var r3 = vim.HandleNormalKey("g", "int x = 1;", 0, "java");
            var r4 = vim.HandleNormalKey("c", "int x = 1;", 0, "java");
            var r5 = vim.HandleNormalKey("c", "int x = 1;", 0, "java");
            Assert.Equal("// int x = 1;", r5.NewCode);

            var ex = vim.ExecuteExCommand(":run", "int x = 1;", "java");
            Assert.Equal("run", ex.Action);
        }
    }
}
