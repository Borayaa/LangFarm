using System;
using System.IO;
using System.Linq;
using System.Text;
using JavaFarmer.Plugin.Editor;
using JavaFarmer.Plugin.NativeUI;
using JavaFarmer.Plugin.Sql;
using Xunit;

namespace JavaFarmer.Plugin.Tests
{
    public class SqlFormatterAndBridgeTests
    {
        [Fact]
        public void CodeFormatter_PreservesDepthAcrossMultilineParensBlockCommentsAndEscapedBackslash()
        {
            string java = string.Join("\n", new[]
            {
                "void main() {",
                "/* {",
                "   comment brace ignored",
                "} */",
                "String p = \"C:\\\\folder\\\\\";",
                "call(",
                "1,",
                "2",
                ");",
                "harvest();",
                "}"
            });

            string formatted = CodeFormatter.FormatByExtension(java, ".java");
            var lines = formatted.Split('\n');
            Assert.Equal("\tharvest();", lines[lines.Length - 2]);
            Assert.Equal("}", lines[lines.Length - 1]);
        }

        [Fact]
        public void CodeFormatter_SqlHandlesEscapedQuotesAndBlockComments()
        {
            string sql = "select *\n/* ( ignored */\nfrom crops\nwhere name = 'O''Brien -- not comment'";
            string formatted = CodeFormatter.FormatByExtension(sql, ".sql");
            Assert.Contains("SELECT *", formatted);
            Assert.Contains("FROM crops", formatted);
            Assert.Contains("WHERE name = 'O''Brien -- not comment'", formatted);
        }

        [Fact]
        public void StudioBridge_CsvJsonAndPathConfinementHandleEdgeCases()
        {
            var csv = StudioBridgeService.ParseCsvLine("\"r\",\"crops\",\"Carrot, \"\"Gold\"\"\",rstudio");
            Assert.Equal(4, csv.Count);
            Assert.Equal("r", csv[0]);
            Assert.Equal("crops", csv[1]);
            Assert.Equal("Carrot, \"Gold\"", csv[2]);
            Assert.Equal("rstudio", csv[3]);

            string rawJson = "[{\"channel\":\"r\",\"key\":\"k1\",\"value\":\"line1\\n{brace}\\u0021\",\"source\":\"rstudio\"}]";
            var objs = StudioBridgeService.ExtractTopLevelJsonObjects(rawJson);
            Assert.Single(objs);
            Assert.Equal("line1\n{brace}!", StudioBridgeService.ExtractJsonString(objs[0], "value"));

            string root = Path.Combine(Path.GetTempPath(), "jf_confinement_root");
            Assert.True(StudioBridgeService.IsPathWithinDirectory(Path.Combine(root, "main.java"), root));
            Assert.False(StudioBridgeService.IsPathWithinDirectory(Path.Combine(root, "..", "outside.java"), root));
        }

        [Fact]
        public void FarmSqliteEngine_RejectsCircularViewsAndSupportsCtesWindowsMultiGroupAndStringLiterals()
        {
            var db = FarmSqliteEngine.Instance;
            db.Execute("CREATE TABLE test_scores (team TEXT, grp TEXT, score INTEGER, tag TEXT);");
            db.Execute("DELETE FROM test_scores;");
            db.Execute("INSERT INTO test_scores VALUES ('A', 'X', 10, 'order by -- safe');");
            db.Execute("INSERT INTO test_scores VALUES ('A', 'X', 10.0, 'plain');");
            db.Execute("INSERT INTO test_scores VALUES ('A', 'Y', 5, '');");
            db.Execute("INSERT INTO test_scores VALUES ('B', 'X', 4, 'other');");

            // 1. Circular view detection must return an error instead of stack-overflowing
            db.Execute("CREATE OR REPLACE VIEW v_cycle_a AS SELECT * FROM v_cycle_b;");
            db.Execute("CREATE OR REPLACE VIEW v_cycle_b AS SELECT * FROM v_cycle_a;");
            var cyc = db.Execute("SELECT * FROM v_cycle_a;");
            Assert.False(string.IsNullOrEmpty(cyc.Error));
            Assert.Contains("Circular view", cyc.Error);

            // 2. `--` and `ORDER BY` inside string literals must NOT corrupt the query
            var lit = db.Execute("SELECT team, tag FROM test_scores WHERE tag = 'order by -- safe';");
            Assert.True(string.IsNullOrEmpty(lit.Error), lit.Error);
            Assert.Single(lit.Rows);
            Assert.Equal("order by -- safe", lit.Rows[0][1]);

            // 3. Multi-column GROUP BY preserves both group keys
            var grp = db.Execute("SELECT team, grp, COUNT(*) AS cnt FROM test_scores GROUP BY team, grp;");
            Assert.True(string.IsNullOrEmpty(grp.Error), grp.Error);
            Assert.Equal(3, grp.Rows.Count);

            // 4. Floating-point division (5 / 2 = 2.5, not floor 2)
            var div = db.Execute("SELECT score / 2 AS half FROM test_scores WHERE score = 5;");
            Assert.True(string.IsNullOrEmpty(div.Error), div.Error);
            Assert.Equal("2.5", div.Rows[0][0]);

            // 5. IS NULL / IN predicates
            var isNull = db.Execute("SELECT score FROM test_scores WHERE tag IS NULL;");
            Assert.Single(isNull.Rows);
            Assert.Equal("5", isNull.Rows[0][0]);

            var inRes = db.Execute("SELECT score FROM test_scores WHERE score IN (4, 5);");
            Assert.Equal(2, inRes.Rows.Count);

            // 6. Numeric tie equality in RANK() / DENSE_RANK() ("10" == "10.0")
            var win = db.Execute("SELECT score, RANK() OVER (ORDER BY score DESC) AS rnk, DENSE_RANK() OVER (ORDER BY score DESC) AS drnk FROM test_scores ORDER BY score DESC;");
            Assert.True(string.IsNullOrEmpty(win.Error), win.Error);
            Assert.Equal("1", win.Rows[0][1]);
            Assert.Equal("1", win.Rows[1][1]);
            Assert.Equal("3", win.Rows[2][1]);
            Assert.Equal("2", win.Rows[2][2]);
        }

        [Fact]
        public void Fuzz_FormatterCsvJsonAndSqlEngineNeverCrashOn300RandomInputs()
        {
            var rng = new Random(987654);
            const string chars = "SELECT FROM WHERE ()[]{}\"'\\,;--/*\n\t 0123456789abcxyz";
            var sb = new StringBuilder();
            var db = FarmSqliteEngine.Instance;

            for (int i = 0; i < 300; i++)
            {
                sb.Clear();
                int len = rng.Next(0, 160);
                for (int j = 0; j < len; j++) sb.Append(chars[rng.Next(chars.Length)]);
                string s = sb.ToString();

                Assert.NotNull(CodeFormatter.FormatByExtension(s, ".java"));
                Assert.NotNull(CodeFormatter.FormatByExtension(s, ".r"));
                Assert.NotNull(CodeFormatter.FormatByExtension(s, ".sql"));
                Assert.NotNull(StudioBridgeService.ParseCsvLine(s));
                Assert.NotNull(StudioBridgeService.ExtractTopLevelJsonObjects(s));
                Assert.NotNull(StudioBridgeService.UnescapeJsonString(s));
                Assert.NotNull(db.Execute(s));
            }
        }

        [Fact]
        public void StudioLogos_RendersValidBrandColoredRgbaBuffersForAllThreeStudios()
        {
            const int size = 64;
            byte[] vs = StudioLogos.RenderLogoRgba32(StudioScreenKind.VSCode, size);
            byte[] rs = StudioLogos.RenderLogoRgba32(StudioScreenKind.RStudio, size);
            byte[] bk = StudioLogos.RenderLogoRgba32(StudioScreenKind.Beekeeper, size);

            Assert.Equal(size * size * 4, vs.Length);
            Assert.Equal(size * size * 4, rs.Length);
            Assert.Equal(size * size * 4, bk.Length);

            int vsBluePixels = 0, rsWhitePixels = 0, bkGoldPixels = 0;
            for (int i = 0; i < size * size * 4; i += 4)
            {
                if (vs[i + 3] > 200 && vs[i + 2] > vs[i] + 60) vsBluePixels++;
                if (rs[i + 3] > 200 && rs[i] > 230 && rs[i + 1] > 230 && rs[i + 2] > 230) rsWhitePixels++;
                if (bk[i + 3] > 200 && bk[i] > 200 && bk[i + 1] > 130 && bk[i + 2] < 100) bkGoldPixels++;
            }

            Assert.True(vsBluePixels > 200, "VS Code logo must render blue ribbon pixels");
            Assert.True(rsWhitePixels > 120, "RStudio logo must render crisp white R pixels inside blue disc");
            Assert.True(bkGoldPixels > 400, "Beekeeper Studio logo must render golden hexagon pixels");
        }

        [Fact]
        public void Win32StudioEmbedder_GeometryStylesDriftAndCandidateScoringAreExact()
        {
            // 1. Docked rect aligns flush below 36px top bar with zero horizontal offset
            var rect = Win32StudioEmbedder.ComputeDockedRect(100, 50, 1920, 1080, 1080, 36f, 1f, nativeChild: false);
            Assert.Equal(100, rect.x);
            Assert.Equal(86, rect.y);
            Assert.Equal(1920, rect.width);
            Assert.Equal(1044, rect.height);

            // 2. Non-PopOut modes force DockedOverlay so Electron never breaks under cross-process SetParent
            Assert.Equal(StudioEmbedMode.DockedOverlay, Win32StudioEmbedder.EffectiveEmbedMode(StudioScreenKind.VSCode, StudioEmbedMode.NativeChild));
            Assert.Equal(StudioEmbedMode.PopOut, Win32StudioEmbedder.EffectiveEmbedMode(StudioScreenKind.VSCode, StudioEmbedMode.PopOut));

            // 3. StripFrameStyle & StripFrameExStyle strip caption/thickframe/maximize/appwindow and set toolwindow
            long cleanStyle = Win32StudioEmbedder.StripFrameStyle(0x16CF0000L | 0x01000000L, StudioEmbedMode.DockedOverlay);
            long cleanEx = Win32StudioEmbedder.StripFrameExStyle(0x00040100L, StudioEmbedMode.DockedOverlay);
            Assert.False(Win32StudioEmbedder.HasStyleOrRectDrifted(100, 86, 1920, 1044, 100, 86, 1920, 1044, cleanStyle, cleanEx, ownerMatchesGame: true, isZoomed: false));

            // 4. Electron restoring WS_CAPTION, maximizing, drifting by 8px, or losing owner triggers immediate snap-back
            Assert.True(Win32StudioEmbedder.HasStyleOrRectDrifted(108, 86, 1920, 1044, 100, 86, 1920, 1044, cleanStyle, cleanEx, ownerMatchesGame: true, isZoomed: false));
            Assert.True(Win32StudioEmbedder.HasStyleOrRectDrifted(100, 86, 1920, 1044, 100, 86, 1920, 1044, cleanStyle | 0x00C00000L, cleanEx, ownerMatchesGame: true, isZoomed: false));
            Assert.True(Win32StudioEmbedder.HasStyleOrRectDrifted(100, 86, 1920, 1044, 100, 86, 1920, 1044, cleanStyle, cleanEx, ownerMatchesGame: false, isZoomed: false));
            Assert.True(Win32StudioEmbedder.HasStyleOrRectDrifted(100, 86, 1920, 1044, 100, 86, 1920, 1044, cleanStyle, cleanEx, ownerMatchesGame: true, isZoomed: true));

            // 5. Candidate scorer rejects BepInEx console & Unity window, prefers real Chrome_WidgetWin_1 VS Code & Beekeeper
            Assert.Equal(0, Win32StudioEmbedder.ScoreCandidateWindow(StudioScreenKind.VSCode, "Code.exe", "Save0", "TheFarmerWasReplaced.exe", "BepInEx", "ConsoleWindowClass", 900, 600, false, true));
            int mainVs = Win32StudioEmbedder.ScoreCandidateWindow(StudioScreenKind.VSCode, "Code.exe", "Save0", "Code.exe", "Save0 - Visual Studio Code", "Chrome_WidgetWin_1", 1280, 800, false, true);
            int helperVs = Win32StudioEmbedder.ScoreCandidateWindow(StudioScreenKind.VSCode, "Code.exe", "Save0", "Code.exe", "", "Chrome_WidgetWin_0", 400, 300, false, true);
            Assert.True(mainVs > helperVs && mainVs > 800);

            int bkByTitle = Win32StudioEmbedder.ScoreCandidateWindow(StudioScreenKind.Beekeeper, "Beekeeper_Studio_5.1.5_portable.exe", "Save0", "electron.exe", "Beekeeper Studio - farm.sqlite", "Chrome_WidgetWin_1", 1200, 760, false, true);
            Assert.True(bkByTitle > 700);
        }

        [Fact]
        public void StudioWorkspaceSync_MergesVsCodeUserSettingsWithoutClobberingExistingKeys()
        {
            string fresh = StudioWorkspaceSync.MergeVsCodeUserSettingsJson("");
            Assert.Contains("\"window.restoreWindows\": \"none\"", fresh);
            Assert.Contains("\"workbench.startupEditor\": \"none\"", fresh);
            Assert.Contains("\"security.workspace.trust.enabled\": false", fresh);

            string existing = "{\n  \"editor.fontSize\": 16\n}\n";
            string merged = StudioWorkspaceSync.MergeVsCodeUserSettingsJson(existing);
            Assert.Contains("\"editor.fontSize\": 16", merged);
            Assert.Contains("\"window.restoreWindows\": \"none\"", merged);
            Assert.Equal(merged, StudioWorkspaceSync.MergeVsCodeUserSettingsJson(merged));
        }

        [Fact]
        public void StudioMemoryPreloader_PrioritizesCoreBinariesRespectsBudgetAndPreloadsFiles()
        {
            // Budget reserves 1.5 GB safety headroom and respects cap
            long gb = 1024L * 1024L * 1024L;
            Assert.Equal(0L, StudioMemoryPreloader.ComputePreloadBudgetBytes(1L * gb));
            Assert.Equal(2L * gb, StudioMemoryPreloader.ComputePreloadBudgetBytes(8L * gb, 2L * gb));
            Assert.Equal(512L * 1024L * 1024L, StudioMemoryPreloader.ComputePreloadBudgetBytes(2L * gb, 2L * gb));

            // Binary asset classification and startup priority ordering
            Assert.True(StudioMemoryPreloader.IsCoreBinaryAsset("Code.exe"));
            Assert.True(StudioMemoryPreloader.IsCoreBinaryAsset("app.asar"));
            Assert.True(StudioMemoryPreloader.IsCoreBinaryAsset("dplyr.rdb"));
            Assert.False(StudioMemoryPreloader.IsCoreBinaryAsset("README.md"));
            Assert.True(StudioMemoryPreloader.IsPreloadableAsset("extension.wasm", includeExtended: true));
            Assert.True(StudioMemoryPreloader.IsPreloadableAsset("jdtls.jar", includeExtended: true));
            Assert.Equal("Unlimited", StudioMemoryPreloader.FormatBudgetLabel(StudioMemoryPreloader.BudgetUnlimitedMB));
            Assert.Equal("Off", StudioMemoryPreloader.FormatBudgetLabel(StudioMemoryPreloader.BudgetOffMB));
            Assert.Equal("8 GB", StudioMemoryPreloader.FormatBudgetLabel(8192));
            Assert.Equal(4096, StudioMemoryPreloader.NextBudgetPresetMB(StudioMemoryPreloader.BudgetUnlimitedMB));
            Assert.Equal(StudioMemoryPreloader.BudgetOffMB, StudioMemoryPreloader.NextBudgetPresetMB(32768));
            Assert.Equal(StudioMemoryPreloader.BudgetUnlimitedMB, StudioMemoryPreloader.NextBudgetPresetMB(StudioMemoryPreloader.BudgetOffMB));
            Assert.True(StudioMemoryPreloader.ComputePreloadBudgetBytes(32L * 1024 * 1024 * 1024, long.MaxValue) > 30L * 1024 * 1024 * 1024);
            Assert.True(StudioMemoryPreloader.ComputeAssetPriority("Code.exe") > StudioMemoryPreloader.ComputeAssetPriority("helper.dll"));
            Assert.True(StudioMemoryPreloader.ComputeAssetPriority("app.asar") > StudioMemoryPreloader.ComputeAssetPriority("dplyr.rdb"));

            string tempRoot = Path.Combine(Path.GetTempPath(), "jf_ram_preload_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(tempRoot, "vscode"));
                Directory.CreateDirectory(Path.Combine(tempRoot, "rstudio"));
                Directory.CreateDirectory(Path.Combine(tempRoot, "beekeeper"));
                File.WriteAllBytes(Path.Combine(tempRoot, "vscode", "Code.exe"), new byte[4096]);
                File.WriteAllBytes(Path.Combine(tempRoot, "rstudio", "rstudio.exe"), new byte[2048]);
                File.WriteAllBytes(Path.Combine(tempRoot, "beekeeper", "app.asar"), new byte[1024]);
                File.WriteAllBytes(Path.Combine(tempRoot, "vscode", "bundle.js"), new byte[512]);
                File.WriteAllText(Path.Combine(tempRoot, "vscode", "notes.txt"), "ignored");

                var assetsCore = StudioMemoryPreloader.DiscoverCoreBinaryAssets(tempRoot, includeExtended: false);
                Assert.Equal(3, assetsCore.Count);
                Assert.EndsWith("Code.exe", assetsCore[0]);

                var assetsAll = StudioMemoryPreloader.DiscoverCoreBinaryAssets(tempRoot, includeExtended: true);
                Assert.Equal(4, assetsAll.Count);

                var report = StudioMemoryPreloader.PreloadAssetsIntoRam(assetsAll, 1024 * 1024, System.Threading.CancellationToken.None);
                Assert.Equal(4, report.FilesLoaded);
                Assert.Equal(4096 + 2048 + 1024 + 512, report.BytesLoaded);
            }
            finally
            {
                try { Directory.Delete(tempRoot, true); } catch { }
            }
        }

        [Fact]
        public void VsCodeSettingsSanitization_AndWineBeekeeperLaunchArgs_WorkCleanly()
        {
            Assert.Contains("REditorSupport.r-syntax", StudioWorkspaceSync.AllVsCodeExtensions);

            string dirtyWorkspace = "{\n  \"files.autoSave\": \"afterDelay\",\n  \"extensions.autoUpdate\": false,\n  \"extensions.autoCheckUpdates\": false,\n  \"update.mode\": \"none\",\n  \"telemetry.telemetryLevel\": \"off\",\n  \"window.titleBarStyle\": \"custom\"\n}\n";
            string cleaned = StudioWorkspaceSync.StripApplicationScopeSettingsFromWorkspaceJson(dirtyWorkspace);
            Assert.Contains("files.autoSave", cleaned);
            Assert.DoesNotContain("extensions.autoUpdate", cleaned);
            Assert.DoesNotContain("window.titleBarStyle", cleaned);

            string userNoR = StudioWorkspaceSync.MergeVsCodeUserSettingsJson("{}", null, false);
            Assert.Contains("\"r.lsp.enabled\": false", userNoR);
            Assert.Contains("\"extensions.autoUpdate\": false", userNoR);

            string userWithRAndPy = StudioWorkspaceSync.MergeVsCodeUserSettingsJson(userNoR, @"C:\studios\r\bin\x64\R.exe", true, @"C:\studios\python\python.exe");
            Assert.Contains("\"r.lsp.enabled\": true", userWithRAndPy);
            Assert.Contains("C:\\\\studios\\\\r\\\\bin\\\\x64\\\\R.exe", userWithRAndPy);
            Assert.Contains("\"python.defaultInterpreterPath\": \"C:\\\\studios\\\\python\\\\python.exe\"", userWithRAndPy);
            Assert.Contains("\"terminal.integrated.windowsUseConptyDll\": true", userWithRAndPy);
            Assert.Contains("\"terminal.integrated.defaultProfile.windows\": \"Command Prompt\"", userWithRAndPy);
            Assert.Contains("\"java.diagnostic.filter\": [\"**/*.java\"]", userWithRAndPy);
            Assert.Contains("\"java.debug.settings.enableRunDebugCodeLens\": false", userWithRAndPy);
            Assert.Contains("\"debug.openDebug\": \"neverOpen\"", userWithRAndPy);
            Assert.Contains("\"debug.internalConsoleOptions\": \"neverOpen\"", userWithRAndPy);
            Assert.Contains("\"csharp.suppressDotnetInstallWarning\": true", userWithRAndPy);
            Assert.Contains("\"dotnetAcquisitionExtension.suppressNotifications\": true", userWithRAndPy);
            Assert.Equal(userWithRAndPy, StudioWorkspaceSync.MergeVsCodeUserSettingsJson(userWithRAndPy, @"C:\studios\r\bin\x64\R.exe", true, @"C:\studios\python\python.exe"));

            string rPrefs = StudioWorkspaceSync.MergeRStudioPrefsJson("{\"check_for_updates\": true, \"editor_theme\": \"Tomorrow Night\"}");
            Assert.Contains("\"check_for_updates\": false", rPrefs);
            Assert.Contains("\"editor_theme\": \"Tomorrow Night\"", rPrefs);
            Assert.Equal(rPrefs, StudioWorkspaceSync.MergeRStudioPrefsJson(rPrefs));

            string upgradedWs = StudioWorkspaceSync.MergeVsCodeWorkspaceSettingsJson(dirtyWorkspace);
            Assert.Contains("\"files.eol\": \"\\n\"", upgradedWs);
            Assert.Contains("\"java.project.sourcePaths\"", upgradedWs);
            Assert.Contains("\"java.completion.favoriteStaticMembers\"", upgradedWs);
            Assert.Contains("\"java.diagnostic.filter\": [\"**/*.java\"]", upgradedWs);
            Assert.Contains("\"java.debug.settings.enableRunDebugCodeLens\": false", upgradedWs);
            Assert.Contains("\"python.analysis.extraPaths\"", upgradedWs);
            Assert.DoesNotContain("extensions.autoUpdate", upgradedWs);
            Assert.Equal(upgradedWs, StudioWorkspaceSync.MergeVsCodeWorkspaceSettingsJson(upgradedWs));

            string tempExtRoot = Path.Combine(Path.GetTempPath(), "jf_ext_test_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tempExtRoot);
                Directory.CreateDirectory(Path.Combine(tempExtRoot, "javafarmer.javafarmer-lsp-0.2.1"));
                File.WriteAllText(Path.Combine(tempExtRoot, "extensions.json"), "[\n  {\"identifier\":{\"id\":\"redhat.java\"}}\n]\n");
                StudioWorkspaceSync.EnsureJavaFarmerVsCodeExtension(tempExtRoot);
                string extDir = Path.Combine(tempExtRoot, "javafarmer.javafarmer-lsp-0.2.2");
                Assert.False(Directory.Exists(Path.Combine(tempExtRoot, "javafarmer.javafarmer-lsp-0.2.1")));
                Assert.True(File.Exists(Path.Combine(extDir, "package.json")));
                Assert.True(File.Exists(Path.Combine(extDir, "farm-icon.svg")));
                string pkgJson = File.ReadAllText(Path.Combine(extDir, "package.json"));
                Assert.Contains("javafarmer-panel", pkgJson);
                Assert.Contains("javafarmer.farmTerminalView", pkgJson);
                Assert.Contains("\"editor/title/run\"", pkgJson);
                Assert.Contains("\"ctrl+alt+r\"", pkgJson);
                Assert.Contains("\"onDebugResolve:java\"", pkgJson);
                Assert.Contains("\"type\": \"javafarmer\"", pkgJson);
                string extJs = File.ReadAllText(Path.Combine(extDir, "extension.js"));
                Assert.Contains("harvest", extJs);
                Assert.Contains("diagnostics.json", extJs);
                Assert.Contains("FarmTerminalViewProvider", extJs);
                Assert.Contains("FarmDebugAdapter", extJs);
                Assert.Contains("registerDebugConfigurationProvider('java'", extJs);
                Assert.Contains("toggleMaximizedPanel", extJs);
                Assert.Contains("type: 'ready'", extJs);
                string manifest = File.ReadAllText(Path.Combine(tempExtRoot, "extensions.json"));
                Assert.Contains("javafarmer.javafarmer-lsp-0.2.2", manifest);
                Assert.Contains("\"path\": \"/", manifest);

                // launch.json auto-upgrades broken "type": "java" debug configs to "type": "javafarmer"
                string vscodeDir = Path.Combine(tempExtRoot, ".vscode");
                Directory.CreateDirectory(vscodeDir);
                File.WriteAllText(Path.Combine(vscodeDir, "launch.json"), "{\"version\":\"0.2.0\",\"configurations\":[{\"type\":\"java\",\"request\":\"launch\",\"name\":\"Current File\"}]}");
                StudioWorkspaceSync.EnsureVsCodeLaunchJson(vscodeDir);
                string launchJson = File.ReadAllText(Path.Combine(vscodeDir, "launch.json"));
                Assert.Contains("\"type\": \"javafarmer\"", launchJson);
                Assert.Contains("Run in The Farmer Was Replaced", launchJson);

                // Conditional C# stub is deleted when save has no user .cs files (prevents .NET 10 install errors)
                string stubsDir = Path.Combine(tempExtRoot, ".javafarmer", "stubs");
                Directory.CreateDirectory(stubsDir);
                string staleCs = Path.Combine(stubsDir, "FarmBuiltins.cs");
                File.WriteAllText(staleCs, "// stale");
                StudioWorkspaceSync.EnsureConditionalStub(tempExtRoot, stubsDir, "FarmBuiltins.cs", new[] { "*.cs" }, "// stub");
                Assert.False(File.Exists(staleCs));
                File.WriteAllText(Path.Combine(tempExtRoot, "bot.cs"), "void main() {}");
                StudioWorkspaceSync.EnsureConditionalStub(tempExtRoot, stubsDir, "FarmBuiltins.cs", new[] { "*.cs" }, "// stub");
                Assert.True(File.Exists(staleCs));
            }
            finally
            {
                try { Directory.Delete(tempExtRoot, true); } catch { }
            }

            Assert.Equal(typeof(string), OfflineNetworkGuard.FindTypeSilent("System.String"));
            Assert.Null(OfflineNetworkGuard.FindTypeSilent("JavaFarmer.DefinitelyMissing.TypeName"));

            Assert.False(FileLanguages.IsCodeFile("C:/Saves/Save0/farm_queries.sql"));
            Assert.False(FileLanguages.IsCodeFile("farm_schema.sql"));
            Assert.True(FileLanguages.IsCodeFile("my_analytics.sql"));

            string flatSql = JavaFarmer.Compiler.SqlLanguage.FlattenSqlForSingleLine(
                "-- header comment\nSELECT name, 'a -- b'\nFROM sqlite_master /* block */\nWHERE type = 'table';\n");
            Assert.DoesNotContain("\n", flatSql);
            Assert.DoesNotContain("\r", flatSql);
            Assert.Contains("SELECT name, 'a -- b' FROM sqlite_master WHERE type = 'table';", flatSql);

            string bkWineNsis = Win32StudioEmbedder.BuildLaunchArguments(StudioScreenKind.Beekeeper, "Beekeeper Studio.exe", "/save", isWine: true, isUnpackedBeekeeper: false);
            Assert.Contains("--no-sandbox", bkWineNsis);
            Assert.Contains("--disable-gpu", bkWineNsis);
            Assert.Contains("--disable-gpu-compositing", bkWineNsis);
            Assert.DoesNotContain("--user-data-dir", bkWineNsis);

            string bkNativeUnpacked = Win32StudioEmbedder.BuildLaunchArguments(StudioScreenKind.Beekeeper, "Beekeeper Studio.exe", "/save", isWine: false, isUnpackedBeekeeper: true);
            Assert.DoesNotContain("--no-sandbox", bkNativeUnpacked);
            Assert.DoesNotContain("--disable-gpu", bkNativeUnpacked);
            Assert.Contains("--user-data-dir", bkNativeUnpacked);

            string bkRetryGpu = Win32StudioEmbedder.BuildLaunchArguments(StudioScreenKind.VSCode, "Code.exe", "/save", isWine: false, isUnpackedBeekeeper: true, forceSoftwareGpu: true);
            Assert.Contains("--disable-gpu --disable-gpu-compositing", bkRetryGpu);
            Assert.Contains("--disable-extension vscjava.vscode-java-debug", bkRetryGpu);

            Assert.False(Win32StudioEmbedder.ShouldUseLayeredCloak(isWine: true));
            Assert.True(Win32StudioEmbedder.ShouldUseLayeredCloak(isWine: false));

            string tasksJson = StudioWorkspaceSync.BuildVsCodeTasksJson();
            Assert.Contains("cmd.exe", tasksJson);
            Assert.DoesNotContain("powershell", tasksJson, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void SaveFiles_SkipsRedundantOrNewerExternalDiskWrites_AndLiveFarmBridgeParsesRequestsSecurely()
        {
            // 1. SaveFiles conflict guard: identical normalized LF/CRLF content skips touching disk mtime
            Assert.True(SaveFiles.ShouldSkipDiskRewrite("void main() {\r\n    harvest();\r\n}", "void main() {\n    harvest();\n}"));
            Assert.False(SaveFiles.ShouldSkipDiskRewrite("void main() {\n    harvest();\n}", "void main() {\n    plant(Entities.Carrot);\n}", externalEditorActive: false));

            // When VS Code is active and saved a newer file than the game's last write, do not clobber it
            DateTime t0 = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
            Assert.True(SaveFiles.ShouldSkipDiskRewrite("new vscode edit", "stale window text", externalEditorActive: true, diskMtimeUtc: t0.AddSeconds(2), lastGameWriteUtc: t0));
            Assert.False(SaveFiles.ShouldSkipDiskRewrite("older disk text", "newer game text", externalEditorActive: true, diskMtimeUtc: t0, lastGameWriteUtc: t0));

            // When SaveFiles skips overwriting an identical save file, it still creates missing backup files without bumping save mtime
            string tmpSave = Path.Combine(Path.GetTempPath(), "jf_save_skip_" + Guid.NewGuid().ToString("N"));
            string tmpBackup = Path.Combine(Path.GetTempPath(), "jf_backup_skip_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tmpSave);
                Directory.CreateDirectory(tmpBackup);
                string mainPath = Path.Combine(tmpSave, "main.java");
                File.WriteAllText(mainPath, "void main() {\n    harvest();\n}");
                DateTime oldMtime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                File.SetLastWriteTimeUtc(mainPath, oldMtime);

                bool writeSafelyCalled = false;
                SaveFiles.WriteCodeFiles(
                    new List<SaveFiles.CodeFile> { new SaveFiles.CodeFile("main", ".java", "void main() {\r\n    harvest();\r\n}") },
                    new[] { "main" },
                    tmpSave,
                    tmpBackup,
                    (b, d, txt) => { writeSafelyCalled = true; },
                    externalEditorActive: true);

                Assert.False(writeSafelyCalled);
                Assert.Equal(oldMtime, File.GetLastWriteTimeUtc(mainPath));
                Assert.True(File.Exists(Path.Combine(tmpBackup, "main.java")));
            }
            finally
            {
                try { Directory.Delete(tmpSave, true); } catch { }
                try { Directory.Delete(tmpBackup, true); } catch { }
            }

            // 2. LiveFarmBridgeServer pure HTTP parsing, constant-time auth, clamping, and JSON state formatting
            string tok = LiveFarmBridgeServer.GenerateSessionToken();
            Assert.Equal(64, tok.Length);
            Assert.True(LiveFarmBridgeServer.ConstantTimeEquals(tok, tok));
            Assert.False(LiveFarmBridgeServer.ConstantTimeEquals(tok, tok.Substring(0, 63) + (tok[63] == '0' ? '1' : '0')));
            Assert.False(LiveFarmBridgeServer.ConstantTimeEquals("", tok));

            var req = LiveFarmBridgeServer.ParseHttpRequest(
                "POST /cmd?token=abc HTTP/1.1\r\nHost: 127.0.0.1\r\nX-JavaFarmer-Token: secret123\r\nContent-Length: 27\r\n\r\n{\"action\":\"run\",\"file\":\"main.java\"}");
            Assert.NotNull(req);
            Assert.Equal("POST", req.Method);
            Assert.Equal("/cmd", req.Path);
            Assert.Equal("abc", req.Query["token"]);
            Assert.Equal("secret123", req.Headers["X-JavaFarmer-Token"]);
            Assert.Contains("\"action\":\"run\"", req.Body);

            var dimsLow = LiveFarmBridgeServer.ClampFrameDimensions(100, 50);
            Assert.Equal(320, dimsLow.Width);
            Assert.Equal(180, dimsLow.Height);
            var dimsHigh = LiveFarmBridgeServer.ClampFrameDimensions(3840, 2160);
            Assert.Equal(960, dimsHigh.Width);
            Assert.Equal(540, dimsHigh.Height);

            byte[] respBytes = LiveFarmBridgeServer.BuildHttpResponse(200, "OK", "application/json", Encoding.UTF8.GetBytes("{\"ok\":true}"));
            string respText = Encoding.UTF8.GetString(respBytes);
            Assert.Contains("HTTP/1.1 200 OK", respText);
            Assert.Contains("Cache-Control: no-store", respText);
            Assert.Contains("X-Content-Type-Options: nosniff", respText);
            Assert.DoesNotContain("Access-Control-Allow-Origin: *", respText);

            string stateJson = LiveFarmBridgeServer.FormatStateJson(
                isRunning: true,
                stepMode: false,
                activeFile: "main.java",
                saveName: "Save0",
                worldSize: 6,
                droneX: 2,
                droneY: 4,
                droneCount: 1,
                resources: new System.Collections.Generic.Dictionary<string, double> { ["hay"] = 42, ["wood"] = 17 },
                liveOutput: "hello \"farm\"\nline2",
                events: new[] { "[run] main.java" },
                diagnostics: Array.Empty<string>());
            Assert.Contains("\"running\":true", stateJson);
            Assert.Contains("\"activeFile\":\"main.java\"", stateJson);
            Assert.Contains("\"hay\":42", stateJson);
            Assert.Contains("hello \\\"farm\\\"\\nline2", stateJson);
        }
    }
}
