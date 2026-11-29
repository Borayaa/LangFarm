// RStudio Runtime for JavaFarmer.Plugin
// Captures R plots (barplot, plot/line/scatter, hist, boxplot, ggplot2), Environment bindings,
// Data Frames (for View(df)), statistical summaries (summary, lm), and interactive R Console history
// invoked from .R scripts via LanguageMasteryExtension builtins.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace JavaFarmer.Plugin.RStudio
{
    public enum RPlotKind
    {
        Bar,
        Scatter,
        Line,
        Histogram,
        BoxPlot,
        Ggplot
    }

    public sealed class RPlotSpec
    {
        public string Id = Guid.NewGuid().ToString("N").Substring(0, 8);
        public RPlotKind Kind = RPlotKind.Bar;
        public string Title = "Farm Plot";
        public string XLabel = "x";
        public string YLabel = "y";
        public List<string> Labels = new List<string>();
        public List<double> Values = new List<double>();
        public List<double> XValues = new List<double>();
        public List<double> SecondaryValues = new List<double>();
        public DateTime CreatedUtc = DateTime.UtcNow;
    }

    public sealed class RDataFrame
    {
        public string Name;
        public List<string> Columns = new List<string>();
        public List<List<string>> Rows = new List<List<string>>();
    }

    public sealed class REnvEntry
    {
        public string Name;
        public string TypeLabel;
        public string Preview;
    }

    public sealed class RLinearModelResult
    {
        public double Slope;
        public double Intercept;
        public double RSquared;
        public int N;

        public string FormatSummary()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "lm(y ~ x): slope={0:F4}, intercept={1:F4}, R^2={2:F4} (n={3})",
                Slope, Intercept, RSquared, N);
        }
    }

    /// <summary>
    /// Thread-safe singleton bridge between R script builtins and the Unity RStudioFloatingWindow.
    /// </summary>
    public sealed class RStudioPlotRuntime
    {
        public static readonly RStudioPlotRuntime Instance = new RStudioPlotRuntime();

        private readonly object gate = new object();
        private readonly List<RPlotSpec> plots = new List<RPlotSpec>();
        private readonly List<string> consoleLines = new List<string>();
        private readonly Dictionary<string, REnvEntry> environment =
            new Dictionary<string, REnvEntry>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, RDataFrame> dataFrames =
            new Dictionary<string, RDataFrame>(StringComparer.OrdinalIgnoreCase);

        public event Action<RPlotSpec> PlotAdded;
        public event Action ConsoleUpdated;

        public RStudioPlotRuntime()
        {
            SeedDefaultEnvironment();
        }

        private void SeedDefaultEnvironment()
        {
            var cropsDf = new RDataFrame
            {
                Name = "crops_df",
                Columns = new List<string> { "crop", "yield_resource", "base_yield", "upgraded_yield", "growth_s" },
                Rows = new List<List<string>>
                {
                    new List<string> { "Grass", "Hay", "1", "10", "0.5" },
                    new List<string> { "Bush", "Wood", "2", "8", "2.0" },
                    new List<string> { "Tree", "Wood", "5", "20", "5.0" },
                    new List<string> { "Carrot", "Carrot", "1", "6", "3.0" },
                    new List<string> { "Pumpkin", "Pumpkin", "2", "12", "6.0" },
                    new List<string> { "Sunflower", "Power", "5", "25", "4.0" },
                    new List<string> { "Cactus", "Cactus", "3", "18", "5.0" },
                }
            };
            SetDataFrame(cropsDf);

            var costsDf = new RDataFrame
            {
                Name = "planting_costs_df",
                Columns = new List<string> { "crop", "resource", "amount" },
                Rows = new List<List<string>>
                {
                    new List<string> { "Carrot", "Hay", "2" },
                    new List<string> { "Carrot", "Wood", "2" },
                    new List<string> { "Pumpkin", "Carrot", "4" },
                    new List<string> { "Sunflower", "Carrot", "2" },
                    new List<string> { "Cactus", "Pumpkin", "4" },
                }
            };
            SetDataFrame(costsDf);

            LogConsole("R version 4.4.1 (JavaFarmer RStudio Runtime)");
            LogConsole("Loaded packages: base, stats, graphics, ggplot2, dplyr, DBI, RSQLite");
        }

        public RPlotSpec AddPlot(RPlotSpec spec)
        {
            if (spec == null) return null;
            lock (gate)
            {
                plots.Add(spec);
                if (plots.Count > 32) plots.RemoveAt(0);
                consoleLines.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "[plot:{0}] {1} ({2} points)",
                    spec.Kind, spec.Title, Math.Max(spec.Values.Count, spec.XValues.Count)));
            }
            PlotAdded?.Invoke(spec);
            ConsoleUpdated?.Invoke();
            return spec;
        }

        public RPlotSpec AddBarPlot(string title, string labelsCsv, string valuesCsv, string yLabel = "Yield")
        {
            var labels = SplitStrings(labelsCsv);
            var values = SplitDoubles(valuesCsv);
            while (labels.Count < values.Count) labels.Add("#" + (labels.Count + 1));
            return AddPlot(new RPlotSpec
            {
                Kind = RPlotKind.Bar,
                Title = string.IsNullOrWhiteSpace(title) ? "Crop Yield Barplot" : title,
                XLabel = "Category",
                YLabel = string.IsNullOrWhiteSpace(yLabel) ? "Value" : yLabel,
                Labels = labels,
                Values = values
            });
        }

        public RPlotSpec AddXYPlot(RPlotKind kind, string title, string xCsv, string yCsv, string xLabel = "x", string yLabel = "y")
        {
            var xs = SplitDoubles(xCsv);
            var ys = SplitDoubles(yCsv);
            int n = Math.Min(xs.Count, ys.Count);
            return AddPlot(new RPlotSpec
            {
                Kind = kind,
                Title = string.IsNullOrWhiteSpace(title) ? "Scatter / Line Plot" : title,
                XLabel = string.IsNullOrWhiteSpace(xLabel) ? "x" : xLabel,
                YLabel = string.IsNullOrWhiteSpace(yLabel) ? "y" : yLabel,
                XValues = xs.Take(n).ToList(),
                Values = ys.Take(n).ToList()
            });
        }

        public RPlotSpec AddHistogram(string title, string valuesCsv, int bins = 6)
        {
            var values = SplitDoubles(valuesCsv);
            var spec = new RPlotSpec
            {
                Kind = RPlotKind.Histogram,
                Title = string.IsNullOrWhiteSpace(title) ? "Distribution Histogram" : title,
                XLabel = "Bins",
                YLabel = "Frequency"
            };
            if (values.Count > 0)
            {
                int bucketCount = Math.Max(2, Math.Min(12, bins));
                double min = values.Min();
                double max = values.Max();
                double span = Math.Max(1e-6, max - min);
                var counts = new int[bucketCount];
                foreach (double v in values)
                {
                    int idx = (int)Math.Floor(((v - min) / span) * bucketCount);
                    if (idx >= bucketCount) idx = bucketCount - 1;
                    if (idx < 0) idx = 0;
                    counts[idx]++;
                }
                for (int i = 0; i < bucketCount; i++)
                {
                    double lo = min + (span * i / bucketCount);
                    double hi = min + (span * (i + 1) / bucketCount);
                    spec.Labels.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.#}-{1:0.#}", lo, hi));
                    spec.Values.Add(counts[i]);
                }
            }
            return AddPlot(spec);
        }

        public RPlotSpec AddBoxPlot(string title, string valuesCsv)
        {
            var values = SplitDoubles(valuesCsv);
            values.Sort();
            return AddPlot(new RPlotSpec
            {
                Kind = RPlotKind.BoxPlot,
                Title = string.IsNullOrWhiteSpace(title) ? "Boxplot Summary" : title,
                XLabel = "Series",
                YLabel = "Value",
                Labels = new List<string> { "values" },
                Values = values
            });
        }

        public string ComputeSummary(string valuesCsv)
        {
            var values = SplitDoubles(valuesCsv);
            if (values.Count == 0) return "Min: 0 | Median: 0 | Mean: 0 | Max: 0";
            values.Sort();
            double min = values[0];
            double max = values[values.Count - 1];
            double mean = values.Average();
            double q1 = Quantile(values, 0.25);
            double median = Quantile(values, 0.50);
            double q3 = Quantile(values, 0.75);
            string summary = string.Format(
                CultureInfo.InvariantCulture,
                "Min: {0:F2} | 1st Qu: {1:F2} | Median: {2:F2} | Mean: {3:F2} | 3rd Qu: {4:F2} | Max: {5:F2}",
                min, q1, median, mean, q3, max);
            LogConsole("> summary(...) -> " + summary);
            return summary;
        }

        public RLinearModelResult FitLinearModel(string xCsv, string yCsv)
        {
            var xs = SplitDoubles(xCsv);
            var ys = SplitDoubles(yCsv);
            int n = Math.Min(xs.Count, ys.Count);
            if (n < 2)
                return new RLinearModelResult { N = n, Slope = 0, Intercept = n == 1 ? ys[0] : 0, RSquared = 0 };

            double mx = xs.Take(n).Average();
            double my = ys.Take(n).Average();
            double sxx = 0, sxy = 0, ssTot = 0, ssRes = 0;
            for (int i = 0; i < n; i++)
            {
                double dx = xs[i] - mx;
                double dy = ys[i] - my;
                sxx += dx * dx;
                sxy += dx * dy;
            }
            double slope = Math.Abs(sxx) < 1e-12 ? 0 : sxy / sxx;
            double intercept = my - slope * mx;
            for (int i = 0; i < n; i++)
            {
                double pred = slope * xs[i] + intercept;
                double err = ys[i] - pred;
                ssRes += err * err;
                ssTot += (ys[i] - my) * (ys[i] - my);
            }
            double r2 = ssTot < 1e-12 ? 1.0 : Math.Max(0.0, 1.0 - ssRes / ssTot);

            var res = new RLinearModelResult
            {
                Slope = slope,
                Intercept = intercept,
                RSquared = r2,
                N = n
            };
            SetBinding("last_lm", "lm", res.FormatSummary());
            LogConsole("> " + res.FormatSummary());
            return res;
        }

        public void SetBinding(string name, string typeLabel, string preview)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            lock (gate)
            {
                environment[name] = new REnvEntry { Name = name, TypeLabel = typeLabel ?? "value", Preview = preview ?? "" };
            }
        }

        public void SetDataFrame(RDataFrame df)
        {
            if (df == null || string.IsNullOrWhiteSpace(df.Name)) return;
            lock (gate)
            {
                dataFrames[df.Name] = df;
                environment[df.Name] = new REnvEntry
                {
                    Name = df.Name,
                    TypeLabel = "data.frame",
                    Preview = string.Format("{0} obs. of {1} variables", df.Rows.Count, df.Columns.Count)
                };
            }
        }

        public void LogConsole(string line)
        {
            lock (gate)
            {
                consoleLines.Add(line ?? "");
                if (consoleLines.Count > 200) consoleLines.RemoveAt(0);
            }
            ConsoleUpdated?.Invoke();
        }

        public List<RPlotSpec> GetPlots()
        {
            lock (gate) return new List<RPlotSpec>(plots);
        }

        public List<REnvEntry> GetEnvironment()
        {
            lock (gate) return environment.Values.OrderBy(e => e.Name).ToList();
        }

        public List<RDataFrame> GetDataFrames()
        {
            lock (gate) return dataFrames.Values.OrderBy(d => d.Name).ToList();
        }

        public List<string> GetConsoleLines()
        {
            lock (gate) return new List<string>(consoleLines);
        }

        public void ClearPlots()
        {
            lock (gate) plots.Clear();
            ConsoleUpdated?.Invoke();
        }

        public static double Quantile(List<double> sorted, double p)
        {
            if (sorted == null || sorted.Count == 0) return 0;
            if (sorted.Count == 1) return sorted[0];
            double pos = p * (sorted.Count - 1);
            int lo = (int)Math.Floor(pos);
            int hi = Math.Min(sorted.Count - 1, lo + 1);
            double frac = pos - lo;
            return sorted[lo] + frac * (sorted[hi] - sorted[lo]);
        }

        public static List<string> SplitStrings(string csv)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(csv)) return list;
            foreach (var part in csv.Split(','))
            {
                string s = part.Trim().Trim('"', '\'');
                if (s.Length > 0) list.Add(s);
            }
            return list;
        }

        public static List<double> SplitDoubles(string csv)
        {
            var list = new List<double>();
            if (string.IsNullOrWhiteSpace(csv)) return list;
            foreach (var part in csv.Split(','))
            {
                if (double.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                    list.Add(v);
            }
            return list;
        }
    }
}
