// Shared Polyglot SQL + Java + R Bridge inside JavaFarmer.Plugin.
// Connects Java (FarmDB / JDBC / RBridge / Polyglot), R (DBI / RSQLite / RStudio), and live SQLite
// so all three languages share query handles, data frames, plots, linear models, and the polyglot_bus table.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using JavaFarmer.Plugin.RStudio;

namespace JavaFarmer.Plugin.Sql
{
    public sealed class FarmSqlBridge
    {
        public static readonly FarmSqlBridge Instance = new FarmSqlBridge();

        private readonly object gate = new object();
        private readonly Dictionary<int, SqlResultSet> handles = new Dictionary<int, SqlResultSet>();
        private int nextHandle = 1;

        public int QueryHandle(string sql)
        {
            var res = FarmSqliteEngine.Instance.Execute(sql);
            if (!string.IsNullOrEmpty(res.Error))
                throw new InvalidOperationException("SQLException: " + res.Error);

            lock (gate)
            {
                int id = nextHandle++;
                handles[id] = res;
                if (handles.Count > 64)
                {
                    int oldest = handles.Keys.Min();
                    handles.Remove(oldest);
                }
                return id;
            }
        }

        public int RowCount(int handleId)
        {
            lock (gate)
            {
                return handles.TryGetValue(handleId, out var res) ? res.Rows.Count : 0;
            }
        }

        public string GetCell(int handleId, int rowIndex, string columnName)
        {
            lock (gate)
            {
                if (!handles.TryGetValue(handleId, out var res))
                    throw new InvalidOperationException("SQLException: Invalid ResultSet handle " + handleId);
                if (rowIndex < 0 || rowIndex >= res.Rows.Count)
                    return "";
                int colIdx = res.Columns.FindIndex(c => c.Equals(columnName, StringComparison.OrdinalIgnoreCase));
                if (colIdx < 0)
                    throw new InvalidOperationException("SQLException: Column '" + columnName + "' not found.");
                var row = res.Rows[rowIndex];
                return colIdx < row.Count ? row[colIdx] : "";
            }
        }

        public string Scalar(string sql)
        {
            var res = FarmSqliteEngine.Instance.Execute(sql);
            if (!string.IsNullOrEmpty(res.Error))
                throw new InvalidOperationException("SQLException: " + res.Error);
            if (res.Rows.Count == 0 || res.Rows[0].Count == 0) return "";
            return res.Rows[0][0] ?? "";
        }

        public double ScalarNumber(string sql)
        {
            string raw = Scalar(sql);
            return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0.0;
        }

        public string ListTablesCsv()
        {
            return string.Join(",", FarmSqliteEngine.Instance.GetSchema().Select(t => t.Name));
        }

        /// <summary>
        /// Publishes a key-value entry to BOTH the live SQLite polyglot_bus table AND the RStudio Global Environment,
        /// enabling instant Java <-> R <-> SQL data exchange.
        /// </summary>
        public string PolyglotPublish(string channel, string key, string value, string sourceLang = "polyglot")
        {
            FarmSqliteEngine.Instance.PublishPolyglot(channel, key, value, sourceLang);
            string envKey = string.IsNullOrWhiteSpace(channel) ? key : (channel + "$" + key);
            RStudioPlotRuntime.Instance.SetBinding(envKey, "polyglot", value ?? "");
            RStudioPlotRuntime.Instance.LogConsole("[" + sourceLang + " -> polyglot_bus] " + envKey + " <- " + (value ?? ""));
            return value ?? "";
        }

        public string PolyglotFetch(string channel, string key)
        {
            return FarmSqliteEngine.Instance.FetchPolyglot(channel, key);
        }

        public double PolyglotFetchNumber(string channel, string key)
        {
            string raw = PolyglotFetch(channel, key);
            return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0.0;
        }

        /// <summary>
        /// Executes SQL from Java or R and pushes the result table into RStudio's Data Viewer.
        /// </summary>
        public int QueryIntoRDataFrame(string dfName, string sql)
        {
            var res = FarmSqliteEngine.Instance.Execute(sql);
            if (!string.IsNullOrEmpty(res.Error))
                throw new InvalidOperationException("DBI SQL Error: " + res.Error);

            RStudioPlotRuntime.Instance.SetDataFrame(new RDataFrame
            {
                Name = string.IsNullOrWhiteSpace(dfName) ? "sql_result_df" : dfName,
                Columns = new List<string>(res.Columns),
                Rows = res.Rows.Select(r => new List<string>(r)).ToList()
            });
            return res.Rows.Count;
        }

        /// <summary>
        /// Runs a SQLite query (from Java, R, or D1 Studio), pushes it to RStudio Data Viewer, and
        /// plots the first label column vs first numeric column directly in RStudio's Plots pane.
        /// </summary>
        public int QueryAndPlotInRStudio(string title, string sql)
        {
            var res = FarmSqliteEngine.Instance.Execute(sql);
            if (!string.IsNullOrEmpty(res.Error))
                throw new InvalidOperationException("SQL Plot Error: " + res.Error);
            return PlotResultSetInRStudio(title, res);
        }

        public int PlotResultSetInRStudio(string title, SqlResultSet res)
        {
            if (res == null || res.Rows.Count == 0 || res.Columns.Count == 0) return 0;

            RStudioPlotRuntime.Instance.SetDataFrame(new RDataFrame
            {
                Name = "sql_plot_df",
                Columns = new List<string>(res.Columns),
                Rows = res.Rows.Select(r => new List<string>(r)).ToList()
            });

            int numCol = -1;
            int labelCol = -1;
            for (int c = 0; c < res.Columns.Count; c++)
            {
                bool allNum = res.Rows.All(r => c < r.Count && double.TryParse(r[c], NumberStyles.Float, CultureInfo.InvariantCulture, out _));
                if (allNum && numCol < 0) numCol = c;
                else if (!allNum && labelCol < 0) labelCol = c;
            }
            if (numCol < 0) numCol = res.Columns.Count - 1;
            if (labelCol < 0) labelCol = 0;

            var labels = new List<string>();
            var values = new List<string>();
            for (int i = 0; i < res.Rows.Count; i++)
            {
                var row = res.Rows[i];
                labels.Add(labelCol < row.Count ? row[labelCol] : ("Row " + (i + 1)));
                values.Add(numCol < row.Count && double.TryParse(row[numCol], NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                    ? v.ToString(CultureInfo.InvariantCulture)
                    : "0");
            }

            string plotTitle = string.IsNullOrWhiteSpace(title) ? "SQL -> RStudio Plot" : title;
            string yLabel = numCol < res.Columns.Count ? res.Columns[numCol] : "Value";
            RStudioPlotRuntime.Instance.AddBarPlot(plotTitle, string.Join(",", labels), string.Join(",", values), yLabel);
            return res.Rows.Count;
        }

        /// <summary>
        /// Runs a 2-column numeric SQL query, fits OLS lm(y ~ x) in RStudio, logs summary, and returns R-squared.
        /// </summary>
        public double QueryAndFitLinearModelInRStudio(string sql)
        {
            var res = FarmSqliteEngine.Instance.Execute(sql);
            if (!string.IsNullOrEmpty(res.Error))
                throw new InvalidOperationException("SQL LM Error: " + res.Error);
            if (res.Rows.Count < 2 || res.Columns.Count < 2) return 0.0;

            var xs = new List<string>();
            var ys = new List<string>();
            foreach (var r in res.Rows)
            {
                if (r.Count >= 2 &&
                    double.TryParse(r[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double xv) &&
                    double.TryParse(r[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double yv))
                {
                    xs.Add(xv.ToString(CultureInfo.InvariantCulture));
                    ys.Add(yv.ToString(CultureInfo.InvariantCulture));
                }
            }
            if (xs.Count < 2) return 0.0;

            var lm = RStudioPlotRuntime.Instance.FitLinearModel(string.Join(",", xs), string.Join(",", ys));
            RStudioPlotRuntime.Instance.AddXYPlot(RPlotKind.Scatter, "SQL lm(" + res.Columns[1] + " ~ " + res.Columns[0] + ")",
                string.Join(",", xs), string.Join(",", ys), res.Columns[0], res.Columns[1]);
            return lm.RSquared;
        }
    }
}
