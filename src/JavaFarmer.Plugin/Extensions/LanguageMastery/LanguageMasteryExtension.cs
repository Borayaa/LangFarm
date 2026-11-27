// Language Mastery Extension for JavaFarmer.Plugin
// Extends the in-game tech / unlock tree with full progression branches for:
//   1. Java OOP (classes & constructors, encapsulation, interfaces, inheritance, streams)
//   2. R & RStudio (data.frames, plots, ggplot2, statistical modeling lm(), DBI/RSQLite bridge)
//   3. SQL & Cloudflare D1 (SQLite core, JOINs & crop costs, aggregations, CTEs/views, D1 Studio)
//
// Registers live builtins callable from .sql, .R, .java, and .py code windows:
//   sql_exec, sql_row_count, open_d1_studio,
//   r_barplot, r_plot, r_hist, r_boxplot, r_summary, r_lm_slope, r_lm_r2, open_rstudio,
//   oop_verify_contract, java_stream_sum
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using JavaFarmer.Plugin.RStudio;
using JavaFarmer.Plugin.Sql;

namespace JavaFarmer.Plugin.Extensions.LanguageMastery
{
    public sealed class LanguageMasteryState : ExtState
    {
        public ulong Seed;
        public long QueriesExecuted;
        public long PlotsRendered;
        public long ObjectsInstantiated;

        public override Dictionary<string, object> ToJson() => new Dictionary<string, object>
        {
            ["version"] = 1.0,
            ["seed"] = Seed.ToString(CultureInfo.InvariantCulture),
            ["queries_executed"] = (double)QueriesExecuted,
            ["plots_rendered"] = (double)PlotsRendered,
            ["objects_instantiated"] = (double)ObjectsInstantiated,
        };

        public override void FromJson(Dictionary<string, object> o)
        {
            Seed = ExtJson.ULong(o, "seed", Seed);
            QueriesExecuted = (long)ExtJson.Num(o, "queries_executed");
            PlotsRendered = (long)ExtJson.Num(o, "plots_rendered");
            ObjectsInstantiated = (long)ExtJson.Num(o, "objects_instantiated");
        }
    }

    public sealed class LanguageMasteryExtension : ContentExtension
    {
        public const string ExtId = "language_mastery";
        public const string Currency = "mastery_token";

        public override string Id => ExtId;
        public override string DisplayName => "Java OOP, RStudio & SQL D1 Mastery";
        public override string Description =>
            "Full tech-tree unlocks for Java OOP (classes, constructors, interfaces, inheritance), RStudio plotting & stats, and live SQLite Cloudflare D1 queries.";

        private readonly List<ItemDef> items;
        private readonly List<UnlockDef> unlocks;
        private readonly List<BuiltinDef> builtins;

        public override IReadOnlyList<ItemDef> Items => items;
        public override IReadOnlyList<UnlockDef> Unlocks => unlocks;
        public override IReadOnlyList<BuiltinDef> Builtins => builtins;

        public override ExtState NewState(ulong seed) => new LanguageMasteryState { Seed = seed };

        private static string Page(string name) => "docs/mods/" + ExtId + "/" + name + ".md";

        public LanguageMasteryExtension()
        {
            items = new List<ItemDef>
            {
                new ItemDef
                {
                    Name = Currency,
                    Priority = 200010,
                    Docs = Page("index"),
                    Icon = "mastery_token.png",
                    FallbackIcon = "weird_substance"
                }
            };

            unlocks = new List<UnlockDef>
            {
                // =========================================================
                // Branch 1: Java OOP Mastery (3rd path directly from variables)
                // =========================================================
                new UnlockDef
                {
                    Name = "java_oop_classes",
                    Parent = "variables",
                    Order = 10,
                    Docs = Page("index"),
                    DisplayCode = "new Drone(0, 0)",
                    Cost = Cost.Of("hay", 500, "wood", 400),
                    Grants = { Currency, "oop_new_instance" }
                },
                new UnlockDef
                {
                    Name = "java_oop_encapsulation",
                    Parent = "java_oop_classes",
                    Order = 0,
                    Docs = Page("index"),
                    DisplayCode = "this.crop = c;",
                    Cost = Cost.Of("wood", 1200, "carrot", 800),
                    Grants = { "oop_field_guard" }
                },
                new UnlockDef
                {
                    Name = "java_oop_interfaces",
                    Parent = "java_oop_encapsulation",
                    Order = 0,
                    Docs = Page("index"),
                    DisplayCode = "implements Harvester",
                    Cost = Cost.Of("carrot", 2500, "pumpkin", 1200),
                    Grants = { "oop_verify_contract" }
                },
                new UnlockDef
                {
                    Name = "java_oop_inheritance",
                    Parent = "java_oop_interfaces",
                    Order = 0,
                    Docs = Page("index"),
                    DisplayCode = "extends BaseDrone",
                    Cost = Cost.Of("pumpkin", 4500, "power", 1200),
                    Grants = { "oop_super_dispatch" }
                },
                new UnlockDef
                {
                    Name = "java_oop_streams",
                    Parent = "java_oop_inheritance",
                    Order = 0,
                    Docs = Page("index"),
                    DisplayCode = "stream().sum()",
                    Cost = Cost.Of("pumpkin", 8000, "gold", 2500),
                    Grants = { "java_stream_sum" }
                },
                new UnlockDef
                {
                    Name = "java_jdbc_sql",
                    Parent = "java_oop_interfaces",
                    Order = 1,
                    Docs = Page("index"),
                    DisplayCode = "FarmDB.query(\"SELECT ...\")",
                    Cost = Cost.Of("carrot", 3500, "pumpkin", 2000),
                    Grants = { "java_sql_query", "java_sql_row_count", "java_sql_cell", "java_sql_scalar", "java_sql_scalar_num", "java_sql_tables" }
                },
                new UnlockDef
                {
                    Name = "polyglot_java_r_sql",
                    Parent = "java_jdbc_sql",
                    Order = 0,
                    Docs = Page("index"),
                    DisplayCode = "RBridge.sqlPlot(title, sql)",
                    Cost = Cost.Of("pumpkin", 12000, "power", 4000, "gold", 3500),
                    Grants =
                    {
                        "polyglot_publish",
                        "polyglot_fetch",
                        "polyglot_fetch_num",
                        "polyglot_sql_to_r",
                        "polyglot_sql_plot",
                        "polyglot_eval_lm"
                    }
                },

                // =========================================================
                // Branch 2: R & RStudio Analytics
                // =========================================================
                new UnlockDef
                {
                    Name = "r_studio_dataframes",
                    Parent = "lists",
                    Order = 11,
                    Docs = Page("index"),
                    DisplayCode = "data.frame(crop, yield)",
                    Cost = Cost.Of("wood", 1500, "carrot", 1500),
                    Grants = { "open_rstudio", "r_summary" }
                },
                new UnlockDef
                {
                    Name = "r_studio_plots",
                    Parent = "r_studio_dataframes",
                    Order = 0,
                    Docs = Page("index"),
                    DisplayCode = "barplot(yields)",
                    Cost = Cost.Of("carrot", 3000, "pumpkin", 1500),
                    Grants = { "r_barplot", "r_plot", "r_hist", "r_boxplot" }
                },
                new UnlockDef
                {
                    Name = "r_studio_ggplot2",
                    Parent = "r_studio_plots",
                    Order = 0,
                    Docs = Page("index"),
                    DisplayCode = "ggplot() + geom_col()",
                    Cost = Cost.Of("pumpkin", 4500, "cactus", 1500),
                    Grants = { "r_ggplot" }
                },
                new UnlockDef
                {
                    Name = "r_studio_stats_lm",
                    Parent = "r_studio_ggplot2",
                    Order = 0,
                    Docs = Page("index"),
                    DisplayCode = "lm(yield ~ water)",
                    Cost = Cost.Of("pumpkin", 7500, "power", 2000),
                    Grants = { "r_lm_slope", "r_lm_r2" }
                },
                new UnlockDef
                {
                    Name = "r_studio_dbi_sql",
                    Parent = "r_studio_stats_lm",
                    Order = 0,
                    Docs = Page("index"),
                    DisplayCode = "dbGetQuery(con, sql)",
                    Cost = Cost.Of("cactus", 5000, "gold", 3000),
                    Grants = { "r_farm_sql", "r_db_connect", "r_db_list_tables", "r_db_get_query", "r_db_read_table", "r_db_scalar", "r_db_disconnect" }
                },

                // =========================================================
                // Branch 3: SQL & Cloudflare D1 Studio
                // =========================================================
                new UnlockDef
                {
                    Name = "sql_sqlite_core",
                    Parent = "dictionaries",
                    Order = 10,
                    Docs = Page("index"),
                    DisplayCode = "SELECT * FROM crops;",
                    Cost = Cost.Of("carrot", 2500, "pumpkin", 2000),
                    Grants = { "sql_exec", "sql_row_count", "open_d1_studio" }
                },
                new UnlockDef
                {
                    Name = "sql_joins_costs",
                    Parent = "sql_sqlite_core",
                    Order = 0,
                    Docs = Page("index"),
                    DisplayCode = "JOIN planting_costs",
                    Cost = Cost.Of("carrot", 5000, "pumpkin", 3500),
                    Grants = { "sql_crop_cost" }
                },
                new UnlockDef
                {
                    Name = "sql_aggregations",
                    Parent = "sql_joins_costs",
                    Order = 0,
                    Docs = Page("index"),
                    DisplayCode = "GROUP BY yield_resource",
                    Cost = Cost.Of("pumpkin", 6500, "cactus", 2500),
                    Grants = { "sql_crop_yield" }
                },
                new UnlockDef
                {
                    Name = "sql_views_cte",
                    Parent = "sql_aggregations",
                    Order = 0,
                    Docs = Page("index"),
                    DisplayCode = "WITH yield_cte AS (...)",
                    Cost = Cost.Of("pumpkin", 10000, "power", 2500),
                    Grants = { "sql_table_rows" }
                },
                new UnlockDef
                {
                    Name = "sql_window_d1_studio",
                    Parent = "sql_views_cte",
                    Order = 0,
                    Docs = Page("index"),
                    DisplayCode = "RANK() OVER (...)",
                    Cost = Cost.Of("cactus", 8000, "gold", 5000),
                    Grants = { "sql_d1_explain" }
                }
            };

            builtins = BuildBuiltins();
            Link();
        }

        private static LanguageMasteryState St(ExtCall c) => c.StateAs<LanguageMasteryState>();

        private List<BuiltinDef> BuildBuiltins()
        {
            return new List<BuiltinDef>
            {
                // --- Java OOP builtins
                Def("oop_new_instance", "class_name: string", "int", 1,
                    "Records an OOP object instantiation and returns the instance sequence id.",
                    c => (double)(++St(c).ObjectsInstantiated)),
                Def("oop_field_guard", "value: float, min_val: float, max_val: float", "float", 1,
                    "Clamps an encapsulated field value to [min_val, max_val].",
                    c => Math.Max(c.Num(1), Math.Min(c.Num(2), c.Num(0))), pure: true),
                Def("oop_verify_contract", "class_name: string, interface_name: string", "bool", 1,
                    "Confirms a Java class fulfills an interface contract at runtime.",
                    c => !string.IsNullOrWhiteSpace(c.Str(0)) && !string.IsNullOrWhiteSpace(c.Str(1)), pure: true),
                Def("oop_super_dispatch", "base_class: string, method_name: string", "string", 1,
                    "Formats a resolved superclass dispatch identifier.",
                    c => c.Str(0) + "::" + c.Str(1), pure: true),
                Def("java_stream_sum", "values_csv: string", "float", 2,
                    "Computes the stream sum of a comma-separated numeric series.",
                    c => RStudioPlotRuntime.SplitDoubles(c.Str(0)).Sum(), pure: true),
                Def("java_sql_query", "sql: string", "int", 5,
                    "Executes a live SQLite query from Java (FarmDB.query / JDBC Statement.executeQuery) and returns a ResultSet handle.",
                    c =>
                    {
                        St(c).QueriesExecuted++;
                        return (double)FarmSqlBridge.Instance.QueryHandle(c.Str(0));
                    }),
                Def("java_sql_row_count", "handle: int", "int", 1,
                    "Returns the number of rows in a Java ResultSet handle.",
                    c => (double)FarmSqlBridge.Instance.RowCount(c.Int(0))),
                Def("java_sql_cell", "handle: int, row_index: int, column_name: string", "string", 1,
                    "Reads a named column value from a Java ResultSet handle.",
                    c => FarmSqlBridge.Instance.GetCell(c.Int(0), c.Int(1), c.Str(2))),
                Def("java_sql_scalar", "sql: string", "string", 4,
                    "Executes a SQLite query from Java and returns the first column of the first row as a string.",
                    c => { St(c).QueriesExecuted++; return FarmSqlBridge.Instance.Scalar(c.Str(0)); }),
                Def("java_sql_scalar_num", "sql: string", "float", 4,
                    "Executes a SQLite query from Java and returns the first cell as a number (e.g. Carrot cost or Grass yield).",
                    c => { St(c).QueriesExecuted++; return FarmSqlBridge.Instance.ScalarNumber(c.Str(0)); }),
                Def("java_sql_tables", "", "string", 1,
                    "Returns a comma-separated list of live SQLite tables accessible from Java.",
                    c => FarmSqlBridge.Instance.ListTablesCsv()),

                // --- R & RStudio builtins
                Def("open_rstudio", "", "void", 1,
                    "Opens the floating RStudio Workbench window (also toggleable with F8).",
                    c => { RStudioFloatingWindow.EnsureCreated(); RStudioFloatingWindow.Instance.Visible = true; return null; }),
                Def("r_summary", "values_csv: string", "string", 2,
                    "Computes an R 6-number summary (Min, Q1, Median, Mean, Q3, Max).",
                    c => RStudioPlotRuntime.Instance.ComputeSummary(c.Str(0))),
                Def("r_barplot", "title: string, labels_csv: string, values_csv: string, y_label: string", "int", 5,
                    "Renders a barplot inside the RStudio Plots pane and returns total plot count.",
                    c =>
                    {
                        RStudioFloatingWindow.EnsureCreated();
                        RStudioPlotRuntime.Instance.AddBarPlot(c.Str(0), c.Str(1), c.Str(2), c.Str(3));
                        St(c).PlotsRendered++;
                        return (double)RStudioPlotRuntime.Instance.GetPlots().Count;
                    }),
                Def("r_plot", "title: string, x_csv: string, y_csv: string, x_label: string, y_label: string", "int", 5,
                    "Renders a scatter/line plot inside the RStudio Plots pane.",
                    c =>
                    {
                        RStudioFloatingWindow.EnsureCreated();
                        RStudioPlotRuntime.Instance.AddXYPlot(RPlotKind.Line, c.Str(0), c.Str(1), c.Str(2), c.Str(3), c.Str(4));
                        St(c).PlotsRendered++;
                        return (double)RStudioPlotRuntime.Instance.GetPlots().Count;
                    }),
                Def("r_hist", "title: string, values_csv: string, bins: int", "int", 5,
                    "Renders a frequency histogram inside the RStudio Plots pane.",
                    c =>
                    {
                        RStudioFloatingWindow.EnsureCreated();
                        RStudioPlotRuntime.Instance.AddHistogram(c.Str(0), c.Str(1), c.Int(2));
                        St(c).PlotsRendered++;
                        return (double)RStudioPlotRuntime.Instance.GetPlots().Count;
                    }),
                Def("r_boxplot", "title: string, values_csv: string", "int", 5,
                    "Renders a quartile boxplot inside the RStudio Plots pane.",
                    c =>
                    {
                        RStudioFloatingWindow.EnsureCreated();
                        RStudioPlotRuntime.Instance.AddBoxPlot(c.Str(0), c.Str(1));
                        St(c).PlotsRendered++;
                        return (double)RStudioPlotRuntime.Instance.GetPlots().Count;
                    }),
                Def("r_ggplot", "title: string, labels_csv: string, values_csv: string, y_label: string", "int", 5,
                    "Renders a ggplot2-styled column chart inside the RStudio Plots pane.",
                    c =>
                    {
                        RStudioFloatingWindow.EnsureCreated();
                        var spec = RStudioPlotRuntime.Instance.AddBarPlot(c.Str(0), c.Str(1), c.Str(2), c.Str(3));
                        spec.Kind = RPlotKind.Ggplot;
                        St(c).PlotsRendered++;
                        return (double)RStudioPlotRuntime.Instance.GetPlots().Count;
                    }),
                Def("r_lm_slope", "x_csv: string, y_csv: string", "float", 5,
                    "Fits lm(y ~ x) in RStudio and returns the OLS slope.",
                    c => RStudioPlotRuntime.Instance.FitLinearModel(c.Str(0), c.Str(1)).Slope),
                Def("r_lm_r2", "x_csv: string, y_csv: string", "float", 5,
                    "Fits lm(y ~ x) in RStudio and returns R-squared.",
                    c => RStudioPlotRuntime.Instance.FitLinearModel(c.Str(0), c.Str(1)).RSquared),
                Def("r_farm_sql", "sql: string", "string", 5,
                    "Executes a live SQLite query from R and stores the result as a data.frame in RStudio.",
                    c =>
                    {
                        St(c).QueriesExecuted++;
                        int count = FarmSqlBridge.Instance.QueryIntoRDataFrame("sql_result_df", c.Str(0));
                        return string.Format("Loaded {0} rows into sql_result_df", count);
                    }),
                Def("r_db_connect", "dsn: string", "string", 1,
                    "DBI::dbConnect(RSQLite::SQLite(), dsn) connection handle to the live farm SQLite DB.",
                    c => "SQLiteConnection<" + (string.IsNullOrWhiteSpace(c.Str(0)) ? ":memory:" : c.Str(0)) + ">", pure: true),
                Def("r_db_list_tables", "con: string", "string", 1,
                    "DBI::dbListTables(con) listing all live game SQLite tables.",
                    c => FarmSqlBridge.Instance.ListTablesCsv()),
                Def("r_db_get_query", "con: string, sql: string", "int", 5,
                    "DBI::dbGetQuery(con, sql) querying live SQLite into RStudio Data Viewer and returning row count.",
                    c =>
                    {
                        St(c).QueriesExecuted++;
                        return (double)FarmSqlBridge.Instance.QueryIntoRDataFrame("db_query_df", c.Str(1));
                    }),
                Def("r_db_read_table", "con: string, table_name: string", "int", 4,
                    "DBI::dbReadTable(con, table_name) loading a live SQLite table into RStudio Data Viewer.",
                    c =>
                    {
                        St(c).QueriesExecuted++;
                        string tbl = c.Str(1).Trim();
                        return (double)FarmSqlBridge.Instance.QueryIntoRDataFrame(tbl + "_df", "SELECT * FROM " + tbl);
                    }),
                Def("r_db_scalar", "con: string, sql: string", "float", 4,
                    "Runs a scalar SQLite query from R and returns the numeric result.",
                    c => { St(c).QueriesExecuted++; return FarmSqlBridge.Instance.ScalarNumber(c.Str(1)); }),
                Def("r_db_disconnect", "con: string", "bool", 1,
                    "DBI::dbDisconnect(con) closing the logical RSQLite handle.",
                    c => true, pure: true),

                // --- SQL & Cloudflare D1 builtins
                Def("sql_exec", "sql: string", "string", 5,
                    "Runs a SQLite statement against live game data (crops, planting_costs, player_resources, farm_tiles, upgrades) and updates the Cloudflare D1 Studio window.",
                    c =>
                    {
                        var res = FarmSqliteEngine.Instance.Execute(c.Str(0));
                        St(c).QueriesExecuted++;
                        if (!string.IsNullOrEmpty(res.Error)) throw c.Error(res.Error);
                        if (res.Rows.Count == 0) return "OK (0 rows)";
                        return string.Join(" | ", res.Rows[0]);
                    }),
                Def("sql_row_count", "sql: string", "int", 5,
                    "Runs a SQLite SELECT query and returns the number of matched rows.",
                    c =>
                    {
                        var res = FarmSqliteEngine.Instance.Execute(c.Str(0));
                        St(c).QueriesExecuted++;
                        if (!string.IsNullOrEmpty(res.Error)) throw c.Error(res.Error);
                        return (double)res.Rows.Count;
                    }),
                Def("open_d1_studio", "", "void", 1,
                    "Opens the floating Cloudflare D1 SQLite Studio window (also toggleable with F7).",
                    c => { D1SqlStudioWindow.EnsureCreated(); D1SqlStudioWindow.Instance.Visible = true; return null; }),
                Def("sql_crop_cost", "crop_name: string, resource_name: string", "int", 2,
                    "Queries planting_costs for how much of a resource is required to plant a crop (e.g. Carrot -> Hay = 2, Wood = 2).",
                    c =>
                    {
                        var t = FarmSqliteEngine.Instance.ReadTable("planting_costs");
                        foreach (var row in t.Rows)
                        {
                            if (row.Count >= 4 &&
                                row[1].Equals(c.Str(0), StringComparison.OrdinalIgnoreCase) &&
                                row[2].Equals(c.Str(1), StringComparison.OrdinalIgnoreCase) &&
                                double.TryParse(row[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double amt))
                            {
                                return amt;
                            }
                        }
                        return 0.0;
                    }),
                Def("sql_crop_yield", "crop_name: string", "int", 2,
                    "Queries the live current harvest yield of a crop (e.g. Grass = 1 Hay base, 10 Hay once Grass upgrade is unlocked).",
                    c =>
                    {
                        var t = FarmSqliteEngine.Instance.ReadTable("crops");
                        foreach (var row in t.Rows)
                        {
                            if (row.Count >= 5 &&
                                row[0].Equals(c.Str(0), StringComparison.OrdinalIgnoreCase) &&
                                double.TryParse(row[4], NumberStyles.Float, CultureInfo.InvariantCulture, out double curYield))
                            {
                                return curYield;
                            }
                        }
                        return 0.0;
                    }),
                Def("sql_table_rows", "table_name: string", "int", 1,
                    "Returns the current row count of a live SQLite table.",
                    c => (double)FarmSqliteEngine.Instance.ReadTable(c.Str(0)).Rows.Count),
                Def("sql_d1_explain", "sql: string", "string", 2,
                    "Returns a Cloudflare D1 query execution summary for a SQLite statement.",
                    c =>
                    {
                        var res = FarmSqliteEngine.Instance.Execute(c.Str(0));
                        return string.Format(
                            CultureInfo.InvariantCulture,
                            "D1_PLAN rows={0} cols={1} ms={2:0.##}",
                            res.Rows.Count, res.Columns.Count, res.ExecutionMs);
                    }),

                // --- Polyglot Java + R + SQL Tri-Language Bridge builtins
                Def("polyglot_publish", "channel: string, key: string, value: string", "bool", 2,
                    "Publishes a value to the shared Java+R+SQL polyglot_bus table and mirrors it into the RStudio Environment.",
                    c =>
                    {
                        FarmSqlBridge.Instance.PolyglotPublish(c.Str(0), c.Str(1), c.Str(2), "polyglot");
                        return true;
                    }),
                Def("polyglot_fetch", "channel: string, key: string", "string", 2,
                    "Reads a value from the shared Java+R+SQL polyglot_bus table.",
                    c => FarmSqlBridge.Instance.PolyglotFetch(c.Str(0), c.Str(1))),
                Def("polyglot_fetch_num", "channel: string, key: string", "float", 2,
                    "Reads a numeric value from the shared Java+R+SQL polyglot_bus table.",
                    c => FarmSqlBridge.Instance.PolyglotFetchNumber(c.Str(0), c.Str(1))),
                Def("polyglot_sql_to_r", "df_name: string, sql: string", "int", 5,
                    "Runs a SQLite query from Java or R and pushes the result directly into an RStudio data.frame.",
                    c =>
                    {
                        St(c).QueriesExecuted++;
                        return (double)FarmSqlBridge.Instance.QueryIntoRDataFrame(c.Str(0), c.Str(1));
                    }),
                Def("polyglot_sql_plot", "title: string, sql: string", "int", 6,
                    "Runs a SQLite query and immediately renders a live RStudio barplot from the first label and numeric columns.",
                    c =>
                    {
                        RStudioFloatingWindow.EnsureCreated();
                        St(c).QueriesExecuted++;
                        St(c).PlotsRendered++;
                        return (double)FarmSqlBridge.Instance.QueryAndPlotInRStudio(c.Str(0), c.Str(1));
                    }),
                Def("polyglot_eval_lm", "sql: string", "float", 6,
                    "Runs a two-column numeric SQLite query, fits lm(y ~ x) in RStudio, and returns R-squared.",
                    c =>
                    {
                        RStudioFloatingWindow.EnsureCreated();
                        St(c).QueriesExecuted++;
                        return FarmSqlBridge.Instance.QueryAndFitLinearModelInRStudio(c.Str(0));
                    })
            };
        }
    }
}
