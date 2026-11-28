// VS Code Workspace Helpers & Editor Settings for JavaFarmer.Plugin
// Pure C# (no Unity / BepInEx dependencies) so every helper is unit-testable.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace JavaFarmer.Plugin.Editor
{
    public sealed class WorkspaceSearchMatch
    {
        public string FileName;
        public int LineNumber;
        public string LinePreview;
    }

    public sealed class VsCodeExtensionEntry
    {
        public string Id;
        public string Name;
        public string Publisher;
        public string Version;
        public string Description;
    }

    public static class EditorSettings
    {
        public const string Section = "Editor";
        public const string AutoCloseKey = "AutoClosePairs";
        public const string AutoFormatKey = "AutoFormatOnSave";

        private static Action<bool> persistAutoClose;
        private static Action<bool> persistAutoFormat;
        private static bool autoClosePairs = true;
        private static bool autoFormatOnSave = false;

        public static bool AutoClosePairs
        {
            get => autoClosePairs;
            set
            {
                autoClosePairs = value;
                try { persistAutoClose?.Invoke(value); } catch { }
            }
        }

        public static bool AutoFormatOnSave
        {
            get => autoFormatOnSave;
            set
            {
                autoFormatOnSave = value;
                try { persistAutoFormat?.Invoke(value); } catch { }
            }
        }

        public static void Initialize(bool configuredAutoClose, Action<bool> saveAutoClose)
        {
            persistAutoClose = saveAutoClose;
            autoClosePairs = configuredAutoClose;
        }

        public static void Initialize(
            bool configuredAutoClose, Action<bool> saveAutoClose,
            bool configuredAutoFormat, Action<bool> saveAutoFormat)
        {
            persistAutoClose = saveAutoClose;
            autoClosePairs = configuredAutoClose;
            persistAutoFormat = saveAutoFormat;
            autoFormatOnSave = configuredAutoFormat;
        }

        public static readonly IReadOnlyList<VsCodeExtensionEntry> BundledExtensions = new List<VsCodeExtensionEntry>
        {
            new VsCodeExtensionEntry
            {
                Id = "redhat.java",
                Name = "Language Support for Java (OOP + FarmDB)",
                Publisher = "JavaFarmer",
                Version = "1.0.0",
                Description = "Classes, constructors, interfaces, inheritance, FarmDB JDBC, and RBridge/Polyglot lowering."
            },
            new VsCodeExtensionEntry
            {
                Id = "reditorsupport.r",
                Name = "R Language & RStudio Workbench Bridge",
                Publisher = "JavaFarmer",
                Version = "1.0.0",
                Description = "Idiomatic R vectors, data.frame(), library(DBI/RSQLite), pipes |>, and live RStudio plotting."
            },
            new VsCodeExtensionEntry
            {
                Id = "beekeeper.sqlite",
                Name = "SQLite & Beekeeper Studio Integration",
                Publisher = "JavaFarmer",
                Version = "1.0.0",
                Description = "Live SQLite3 engine synced with farm inventory, tiles, drones, crops, costs, and upgrades."
            },
            new VsCodeExtensionEntry
            {
                Id = "ms-python.python",
                Name = "Python (Native Game Runtime)",
                Publisher = "TFWR",
                Version = "1.0.0",
                Description = "Native Python execution with auto-closing and auto-deleting bracket/quote pairs."
            }
        };

        public static string LineCommentPrefix(string languageId)
        {
            string lang = (languageId ?? "java").ToLowerInvariant();
            if (lang == "python" || lang == "r") return "#";
            if (lang == "sql") return "--";
            return "//";
        }

        public static string ToggleCommentLine(string code, int lineIndex, string languageId)
        {
            if (code == null) return "";
            var lines = code.Replace("\r\n", "\n").Split('\n').ToList();
            if (lineIndex < 0 || lineIndex >= lines.Count) return code;
            string prefix = LineCommentPrefix(languageId);
            string line = lines[lineIndex];
            int ws = 0;
            while (ws < line.Length && (line[ws] == ' ' || line[ws] == '\t')) ws++;
            string indent = line.Substring(0, ws);
            string rest = line.Substring(ws);

            if (rest.StartsWith(prefix + " ", StringComparison.Ordinal))
                lines[lineIndex] = indent + rest.Substring(prefix.Length + 1);
            else if (rest.StartsWith(prefix, StringComparison.Ordinal))
                lines[lineIndex] = indent + rest.Substring(prefix.Length);
            else
                lines[lineIndex] = indent + prefix + " " + rest;

            return string.Join("\n", lines);
        }

        public static string FormatCode(string code, string languageId, string indentUnit = "\t")
        {
            if (string.IsNullOrEmpty(code)) return code ?? "";
            string lang = (languageId ?? "java").ToLowerInvariant();
            string[] rawLines = code.Replace("\r\n", "\n").Split('\n');
            if (lang == "python")
                return string.Join("\n", rawLines.Select(l => l.TrimEnd()));

            var sb = new StringBuilder();
            int depth = 0;
            for (int i = 0; i < rawLines.Length; i++)
            {
                string trimmed = rawLines[i].Trim();
                if (trimmed.StartsWith("}") || trimmed.StartsWith(")") || trimmed.StartsWith("]"))
                    depth = Math.Max(0, depth - 1);

                if (trimmed.Length > 0)
                {
                    for (int d = 0; d < depth; d++) sb.Append(indentUnit);
                    sb.Append(trimmed);
                }
                if (i < rawLines.Length - 1) sb.Append('\n');

                int opens = 0, closes = 0;
                bool inStr = false;
                char quote = '\0';
                for (int c = 0; c < trimmed.Length; c++)
                {
                    char ch = trimmed[c];
                    if (inStr)
                    {
                        if (ch == quote && (c == 0 || trimmed[c - 1] != '\\')) inStr = false;
                        continue;
                    }
                    if (ch == '"' || ch == '\'') { inStr = true; quote = ch; continue; }
                    if (ch == '/' && c + 1 < trimmed.Length && trimmed[c + 1] == '/') break;
                    if (ch == '#' && lang == "r") break;
                    if (ch == '{') opens++;
                    else if (ch == '}') closes++;
                }
                int net = opens - closes;
                if (trimmed.StartsWith("}")) net++;
                depth = Math.Max(0, depth + net);
            }
            return sb.ToString();
        }

        public static List<WorkspaceSearchMatch> SearchWorkspace(IReadOnlyDictionary<string, string> files, string query, int maxResults = 60)
        {
            var results = new List<WorkspaceSearchMatch>();
            if (files == null || string.IsNullOrWhiteSpace(query)) return results;
            string needle = query.Trim();

            foreach (var kv in files.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            {
                string text = kv.Value ?? "";
                string[] lines = text.Replace("\r\n", "\n").Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    if (lines[i].IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        string preview = lines[i].Trim();
                        if (preview.Length > 84) preview = preview.Substring(0, 84) + "...";
                        results.Add(new WorkspaceSearchMatch
                        {
                            FileName = kv.Key,
                            LineNumber = i + 1,
                            LinePreview = preview
                        });
                        if (results.Count >= maxResults) return results;
                    }
                }
            }
            return results;
        }
    }
}
