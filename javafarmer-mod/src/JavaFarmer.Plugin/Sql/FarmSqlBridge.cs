// Shared SQLite Bridge for Java (FarmDB / JDBC) and R (DBI / RSQLite) inside JavaFarmer.Plugin.
// Stores query result handles so both Java loops and R data.frame loaders can inspect live game tables
// (crops, planting_costs, player_resources, farm_tiles, upgrades) with zero allocations on the sim thread.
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
        /// Executes SQL from R (DBI::dbGetQuery / farm_sql) and pushes the result into RStudio Data Viewer.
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
    }
}
