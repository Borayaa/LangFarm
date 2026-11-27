// Code Editor Profile & Pure IDE Engine (IntelliJ IDEA / VS Code / LazyVim)
// Pure C# (no Unity / BepInEx dependencies) so every profile rule, Live Template,
// structure outline parser, code formatter, and LazyVim modal command is unit-testable.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace JavaFarmer.Plugin.Editor
{
    public enum IdePreset
    {
        IntelliJ = 0,
        VSCode = 1,
        LazyVim = 2
    }

    public enum LazyVimMode
    {
        Normal = 0,
        Insert = 1,
        Visual = 2,
        Command = 3
    }

    public sealed class IdeProfileDescriptor
    {
        public IdePreset Preset;
        public string Id;
        public string DisplayName;
        public string ShortBadge;
        public string ExplorerLabel;
        public string ExplorerShortcut;
        public string QuickOpenLabel;
        public string QuickOpenShortcut;
        public string FormatShortcut;
        public string CommentShortcut;
        public string RunShortcut;
        public string StructureShortcut;
        public string Summary;
    }

    public sealed class OutlineItem
    {
        public string Kind; // class, interface, method, function, table, query
        public string Name;
        public int LineNumber; // 1-based
    }

    public sealed class LazyVimCommandResult
    {
        public bool Handled;
        public string Action; // save, run, quit, toggle_explorer, quick_open, format, open_rstudio, open_sql, set_preset, status
        public string Argument;
        public string StatusMessage;
        public string NewCode;
        public int NewLineIndex = -1;
    }

    /// <summary>
    /// Persistent editor preset setting (IntelliJ / VS Code / LazyVim) + Auto-Close Pairs toggle
    /// + pure IDE helpers (IntelliJ Live Templates, Structure Outline, Reformat, Comment Toggle, LazyVim modal engine).
    /// </summary>
    public static class IdeEditorProfile
    {
        public const string Section = "Editor";
        public const string PresetKey = "CodeEditorPreset";
        public const string AutoCloseKey = "AutoClosePairs";
        public const string DefaultPresetId = "intellij";

        private static Action<string> persistPreset;
        private static Action<bool> persistAutoClose;
        private static IdePreset activePreset = IdePreset.IntelliJ;
        private static bool autoClosePairs = true;

        public static event Action<IdePreset, IdePreset> Changed;

        public static IdePreset ActivePreset => activePreset;
        public static string ActiveId => ToId(activePreset);
        public static bool AutoClosePairs
        {
            get => autoClosePairs;
            set
            {
                autoClosePairs = value;
                try { persistAutoClose?.Invoke(value); } catch { }
            }
        }

        public static readonly IReadOnlyList<IdeProfileDescriptor> Profiles = new List<IdeProfileDescriptor>
        {
            new IdeProfileDescriptor
            {
                Preset = IdePreset.IntelliJ,
                Id = "intellij",
                DisplayName = "IntelliJ IDEA",
                ShortBadge = "IJ",
                ExplorerLabel = "Project",
                ExplorerShortcut = "Alt+1",
                QuickOpenLabel = "Search Everywhere",
                QuickOpenShortcut = "Shift+Shift",
                FormatShortcut = "Ctrl+Alt+L",
                CommentShortcut = "Ctrl+/",
                RunShortcut = "Ctrl+Shift+F10",
                StructureShortcut = "Ctrl+F12",
                Summary = "Darcula theme, Project Tool Window (Alt+1), Structure View (Ctrl+F12), Live Templates (psvm, sout, fori, FarmDB, RBridge)."
            },
            new IdeProfileDescriptor
            {
                Preset = IdePreset.VSCode,
                Id = "vscode",
                DisplayName = "VS Code",
                ShortBadge = "VSC",
                ExplorerLabel = "EXPLORER",
                ExplorerShortcut = "Ctrl+B",
                QuickOpenLabel = "Quick Open",
                QuickOpenShortcut = "Ctrl+P",
                FormatShortcut = "Alt+Shift+F",
                CommentShortcut = "Ctrl+/",
                RunShortcut = "F5",
                StructureShortcut = "Ctrl+Shift+O",
                Summary = "Dark+ theme, Explorer sidebar (Ctrl+B), Quick Open (Ctrl+P), Command Palette (Ctrl+Shift+P), auto-close pairs."
            },
            new IdeProfileDescriptor
            {
                Preset = IdePreset.LazyVim,
                Id = "lazyvim",
                DisplayName = "LazyVim",
                ShortBadge = "NVIM",
                ExplorerLabel = "Neo-tree",
                ExplorerShortcut = "<Space>e",
                QuickOpenLabel = "Telescope",
                QuickOpenShortcut = "<Space>ff",
                FormatShortcut = "<Space>cf",
                CommentShortcut = "gcc",
                RunShortcut = "<Space>r / :run",
                StructureShortcut = "<Space>cs",
                Summary = "TokyoNight theme, modal NORMAL/INSERT/COMMAND editing, Neo-tree (<Space>e), Telescope (<Space>ff), lualine statusbar, :w/:run/:r/:sql."
            }
        };

        public static IdeProfileDescriptor Current => GetDescriptor(activePreset);

        public static IdeProfileDescriptor GetDescriptor(IdePreset preset)
        {
            foreach (var p in Profiles)
                if (p.Preset == preset) return p;
            return Profiles[0];
        }

        public static string ToId(IdePreset preset) => GetDescriptor(preset).Id;

        public static IdePreset ParsePreset(string id)
        {
            string s = (id ?? "").Trim().ToLowerInvariant();
            if (s == "vscode" || s == "vs code" || s == "code") return IdePreset.VSCode;
            if (s == "lazyvim" || s == "nvim" || s == "neovim" || s == "vim") return IdePreset.LazyVim;
            return IdePreset.IntelliJ;
        }

        public static void Initialize(string configuredPreset, Action<string> savePreset, bool configuredAutoClose, Action<bool> saveAutoClose)
        {
            persistPreset = savePreset;
            persistAutoClose = saveAutoClose;
            activePreset = ParsePreset(configuredPreset);
            autoClosePairs = configuredAutoClose;
        }

        public static void Set(IdePreset preset)
        {
            var old = activePreset;
            activePreset = preset;
            try { persistPreset?.Invoke(ToId(preset)); } catch { }
            if (old != preset)
            {
                try { Changed?.Invoke(old, preset); } catch { }
            }
        }

        public static void SetById(string id) => Set(ParsePreset(id));

        public static IdePreset Cycle()
        {
            var next = (IdePreset)(((int)activePreset + 1) % 3);
            Set(next);
            return next;
        }

        // ------------------------------------------------------------------ IntelliJ Live Templates

        public static readonly Dictionary<string, string> LiveTemplates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["psvm"] = "void main() {\n\t\n}",
            ["main"] = "void main() {\n\t\n}",
            ["sout"] = "System.out.println(\"\");",
            ["fori"] = "for (int i = 0; i < getWorldSize(); i++) {\n\t\n}",
            ["class"] = "class FarmDrone {\n\tint x;\n\tint y;\n\tFarmDrone(int x, int y) {\n\t\tthis.x = x;\n\t\tthis.y = y;\n\t}\n}",
            ["iface"] = "interface Harvester {\n\tint score();\n}",
            ["farmdb"] = "int rs = FarmDB.query(\"SELECT id, current_yield FROM crops ORDER BY current_yield DESC\");\nint n = FarmDB.rowCount(rs);",
            ["rbridge"] = "RBridge.sqlPlot(\"Crop Yields\", \"SELECT id, current_yield FROM crops ORDER BY current_yield DESC\");",
            ["polyglot"] = "Polyglot.publish(\"farm\", \"target\", \"Carrot\");\nRBridge.sqlPlot(\"Live Yields\", \"SELECT id, current_yield FROM crops\");",
            ["rplot"] = "library(DBI)\ncon <- dbConnect(SQLite(), \":memory:\")\nsql_plot(\"Live Crop Yields\", \"SELECT id, current_yield FROM crops ORDER BY current_yield DESC\")",
            ["sqlq"] = "SELECT c.id, c.current_yield, p.resource, p.amount\nFROM crops c\nJOIN planting_costs p ON c.id = p.crop_id\nORDER BY c.current_yield DESC;"
        };

        /// <summary>
        /// If the token right before caret matches a Live Template abbreviation (e.g. sout, psvm, fori, farmdb, rbridge),
        /// replaces it with the expanded snippet (preserving line indentation).
        /// </summary>
        public static bool TryExpandLiveTemplate(string code, int caret, out string newCode, out int newCaret, out string matchedKey)
        {
            newCode = code;
            newCaret = caret;
            matchedKey = null;
            if (string.IsNullOrEmpty(code) || caret <= 0 || caret > code.Length) return false;

            int wordStart = caret;
            while (wordStart > 0 && (char.IsLetterOrDigit(code[wordStart - 1]) || code[wordStart - 1] == '_'))
                wordStart--;
            if (wordStart == caret) return false;

            string token = code.Substring(wordStart, caret - wordStart);
            if (!LiveTemplates.TryGetValue(token, out string snippet)) return false;

            int lineStart = code.LastIndexOf('\n', Math.Max(0, wordStart - 1)) + 1;
            int indentEnd = lineStart;
            while (indentEnd < wordStart && (code[indentEnd] == ' ' || code[indentEnd] == '\t')) indentEnd++;
            string indent = code.Substring(lineStart, indentEnd - lineStart);

            string indentedSnippet = snippet.Replace("\n", "\n" + indent);
            newCode = code.Substring(0, wordStart) + indentedSnippet + code.Substring(caret);
            newCaret = wordStart + indentedSnippet.Length;
            matchedKey = token;
            return true;
        }

        // ------------------------------------------------------------------ Structure Outline (IntelliJ Ctrl+F12 / VSCode Ctrl+Shift+O / LazyVim <Space>cs)

        private static readonly Regex JavaClassRx = new Regex(@"^\s*(?:public\s+|private\s+|protected\s+)?(?:abstract\s+|final\s+)?(class|interface)\s+([A-Za-z_]\w*)", RegexOptions.Compiled);
        private static readonly Regex JavaMethodRx = new Regex(@"^\s*(?:public\s+|private\s+|protected\s+|static\s+|final\s+)*[A-Za-z_][\w<>\[\]]*\s+([A-Za-z_]\w*)\s*\([^;]*\)\s*\{?", RegexOptions.Compiled);
        private static readonly Regex RFuncRx = new Regex(@"^\s*([A-Za-z_][\w.]*)\s*(?:<-|=)\s*function\s*\(", RegexOptions.Compiled);
        private static readonly Regex PyDefRx = new Regex(@"^\s*(def|class)\s+([A-Za-z_]\w*)", RegexOptions.Compiled);
        private static readonly Regex SqlStmtRx = new Regex(@"^\s*(SELECT|CREATE\s+TABLE|INSERT\s+INTO|UPDATE|DELETE|WITH)\b(.*)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static List<OutlineItem> ExtractStructureOutline(string code, string languageId)
        {
            var items = new List<OutlineItem>();
            if (string.IsNullOrEmpty(code)) return items;
            string lang = (languageId ?? "java").ToLowerInvariant();
            string[] lines = code.Replace("\r\n", "\n").Split('\n');

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (string.IsNullOrWhiteSpace(line)) continue;

                if (lang == "r")
                {
                    var rm = RFuncRx.Match(line);
                    if (rm.Success)
                        items.Add(new OutlineItem { Kind = "fn", Name = rm.Groups[1].Value + "()", LineNumber = i + 1 });
                }
                else if (lang == "sql")
                {
                    var sm = SqlStmtRx.Match(line);
                    if (sm.Success)
                    {
                        string label = (sm.Groups[1].Value.ToUpperInvariant() + " " + sm.Groups[2].Value.Trim()).Trim();
                        if (label.Length > 34) label = label.Substring(0, 34) + "...";
                        items.Add(new OutlineItem { Kind = "sql", Name = label, LineNumber = i + 1 });
                    }
                }
                else if (lang == "python")
                {
                    var pm = PyDefRx.Match(line);
                    if (pm.Success)
                        items.Add(new OutlineItem { Kind = pm.Groups[1].Value, Name = pm.Groups[2].Value, LineNumber = i + 1 });
                }
                else
                {
                    var cm = JavaClassRx.Match(line);
                    if (cm.Success)
                    {
                        items.Add(new OutlineItem { Kind = cm.Groups[1].Value, Name = cm.Groups[2].Value, LineNumber = i + 1 });
                        continue;
                    }
                    string trimmed = line.TrimStart();
                    if (trimmed.StartsWith("if") || trimmed.StartsWith("for") || trimmed.StartsWith("while") || trimmed.StartsWith("switch") || trimmed.StartsWith("catch") || trimmed.StartsWith("//"))
                        continue;
                    var mm = JavaMethodRx.Match(line);
                    if (mm.Success)
                    {
                        string name = mm.Groups[1].Value;
                        if (name != "if" && name != "for" && name != "while" && name != "switch" && name != "new")
                            items.Add(new OutlineItem { Kind = "method", Name = name + "()", LineNumber = i + 1 });
                    }
                }
            }
            return items;
        }

        // ------------------------------------------------------------------ Code Actions (Format, Comment, Duplicate)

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

        public static string DuplicateLine(string code, int lineIndex)
        {
            if (code == null) return "";
            var lines = code.Replace("\r\n", "\n").Split('\n').ToList();
            if (lineIndex < 0 || lineIndex >= lines.Count) return code;
            lines.Insert(lineIndex + 1, lines[lineIndex]);
            return string.Join("\n", lines);
        }

        public static string DeleteLine(string code, int lineIndex, out string deletedLine)
        {
            deletedLine = "";
            if (code == null) return "";
            var lines = code.Replace("\r\n", "\n").Split('\n').ToList();
            if (lineIndex < 0 || lineIndex >= lines.Count) return code;
            deletedLine = lines[lineIndex];
            lines.RemoveAt(lineIndex);
            if (lines.Count == 0) lines.Add("");
            return string.Join("\n", lines);
        }

        /// <summary>Re-indents brace-delimited code (Java/R/C/JS) cleanly; trims trailing whitespace on all languages.</summary>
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

        // ------------------------------------------------------------------ LazyVim Modal Engine

        public sealed class LazyVimSession
        {
            public LazyVimMode Mode { get; private set; } = LazyVimMode.Normal;
            public string PendingKeys { get; private set; } = "";
            public string YankRegister { get; private set; } = "";
            public string CommandBuffer { get; set; } = "";

            public void SetMode(LazyVimMode mode)
            {
                Mode = mode;
                PendingKeys = "";
                if (mode == LazyVimMode.Command) CommandBuffer = "";
            }

            public LazyVimCommandResult HandleNormalKey(string key, string code, int currentLine, string languageId)
            {
                if (string.IsNullOrEmpty(key)) return new LazyVimCommandResult { Handled = false };

                // Escape resets pending sequence & returns to NORMAL
                if (key == "Escape")
                {
                    PendingKeys = "";
                    Mode = LazyVimMode.Normal;
                    return new LazyVimCommandResult { Handled = true, StatusMessage = "-- NORMAL --" };
                }

                // Leader sequences (<Space>...)
                if (PendingKeys == "<Space>")
                {
                    PendingKeys = "";
                    if (key == "e" || key == "E")
                        return new LazyVimCommandResult { Handled = true, Action = "toggle_explorer", StatusMessage = "Neo-tree toggled (<Space>e)" };
                    if (key == "f")
                    {
                        PendingKeys = "<Space>f";
                        return new LazyVimCommandResult { Handled = true, StatusMessage = "which-key: <Space>f -> [f] Find Files (Telescope)  [e] Neo-tree" };
                    }
                    if (key == "c")
                    {
                        PendingKeys = "<Space>c";
                        return new LazyVimCommandResult { Handled = true, StatusMessage = "which-key: <Space>c -> [f] Format  [s] Structure Symbols" };
                    }
                    if (key == "w")
                        return new LazyVimCommandResult { Handled = true, Action = "save", StatusMessage = "Saved buffer to game window (<Space>w)" };
                    if (key == "r")
                        return new LazyVimCommandResult { Handled = true, Action = "run", StatusMessage = "Running active file (<Space>r)" };
                    if (key == "s")
                        return new LazyVimCommandResult { Handled = true, Action = "open_sql", StatusMessage = "Opened Cloudflare D1 SQL Studio" };
                    return new LazyVimCommandResult { Handled = true, StatusMessage = "Unmapped leader sequence <Space>" + key };
                }

                if (PendingKeys == "<Space>f")
                {
                    PendingKeys = "";
                    if (key == "f" || key == "F")
                        return new LazyVimCommandResult { Handled = true, Action = "quick_open", StatusMessage = "Telescope Find Files (<Space>ff)" };
                    if (key == "e" || key == "E")
                        return new LazyVimCommandResult { Handled = true, Action = "toggle_explorer", StatusMessage = "Neo-tree toggled (<Space>fe)" };
                    return new LazyVimCommandResult { Handled = true, StatusMessage = "" };
                }

                if (PendingKeys == "<Space>c")
                {
                    PendingKeys = "";
                    if (key == "f")
                        return new LazyVimCommandResult { Handled = true, Action = "format", NewCode = FormatCode(code, languageId), StatusMessage = "Formatted buffer (<Space>cf)" };
                    if (key == "s")
                        return new LazyVimCommandResult { Handled = true, Action = "toggle_structure", StatusMessage = "Toggled Symbols Outline (<Space>cs)" };
                    return new LazyVimCommandResult { Handled = true, StatusMessage = "" };
                }

                // Multi-key Normal operators: dd, yy, gg, gcc
                if (PendingKeys == "d")
                {
                    PendingKeys = "";
                    if (key == "d")
                    {
                        string next = DeleteLine(code, currentLine, out string del);
                        YankRegister = del;
                        return new LazyVimCommandResult { Handled = true, NewCode = next, NewLineIndex = Math.Max(0, currentLine - 1), StatusMessage = "Deleted line (dd)" };
                    }
                    return new LazyVimCommandResult { Handled = true };
                }

                if (PendingKeys == "y")
                {
                    PendingKeys = "";
                    if (key == "y")
                    {
                        var lines = (code ?? "").Replace("\r\n", "\n").Split('\n');
                        if (currentLine >= 0 && currentLine < lines.Length) YankRegister = lines[currentLine];
                        return new LazyVimCommandResult { Handled = true, StatusMessage = "Yanked line (yy)" };
                    }
                    return new LazyVimCommandResult { Handled = true };
                }

                if (PendingKeys == "g")
                {
                    if (key == "g")
                    {
                        PendingKeys = "";
                        return new LazyVimCommandResult { Handled = true, NewLineIndex = 0, StatusMessage = "Top of file (gg)" };
                    }
                    if (key == "c")
                    {
                        PendingKeys = "gc";
                        return new LazyVimCommandResult { Handled = true, StatusMessage = "gc... press c to toggle line comment (gcc)" };
                    }
                    PendingKeys = "";
                    return new LazyVimCommandResult { Handled = true };
                }

                if (PendingKeys == "gc")
                {
                    PendingKeys = "";
                    if (key == "c")
                    {
                        return new LazyVimCommandResult
                        {
                            Handled = true,
                            NewCode = ToggleCommentLine(code, currentLine, languageId),
                            StatusMessage = "Toggled comment (gcc)"
                        };
                    }
                    return new LazyVimCommandResult { Handled = true };
                }

                // Single-key Normal commands
                switch (key)
                {
                    case " ":
                    case "<Space>":
                        PendingKeys = "<Space>";
                        return new LazyVimCommandResult { Handled = true, StatusMessage = "which-key: [e] Neo-tree  [ff] Telescope  [w] Save  [r] Run  [cf] Format  [cs] Symbols  [s] SQL Studio" };
                    case "i":
                    case "a":
                        Mode = LazyVimMode.Insert;
                        return new LazyVimCommandResult { Handled = true, StatusMessage = "-- INSERT --" };
                    case "o":
                    {
                        var lines = (code ?? "").Replace("\r\n", "\n").Split('\n').ToList();
                        int at = Math.Max(0, Math.Min(lines.Count, currentLine + 1));
                        lines.Insert(at, "");
                        Mode = LazyVimMode.Insert;
                        return new LazyVimCommandResult { Handled = true, NewCode = string.Join("\n", lines), NewLineIndex = at, StatusMessage = "-- INSERT --" };
                    }
                    case "O":
                    {
                        var lines = (code ?? "").Replace("\r\n", "\n").Split('\n').ToList();
                        int at = Math.Max(0, Math.Min(lines.Count, currentLine));
                        lines.Insert(at, "");
                        Mode = LazyVimMode.Insert;
                        return new LazyVimCommandResult { Handled = true, NewCode = string.Join("\n", lines), NewLineIndex = at, StatusMessage = "-- INSERT --" };
                    }
                    case "v":
                    case "V":
                        Mode = LazyVimMode.Visual;
                        return new LazyVimCommandResult { Handled = true, StatusMessage = "-- VISUAL --" };
                    case ":":
                        Mode = LazyVimMode.Command;
                        CommandBuffer = "";
                        return new LazyVimCommandResult { Handled = true, StatusMessage = ":" };
                    case "j":
                    {
                        int max = Math.Max(0, (code ?? "").Replace("\r\n", "\n").Split('\n').Length - 1);
                        return new LazyVimCommandResult { Handled = true, NewLineIndex = Math.Min(max, currentLine + 1) };
                    }
                    case "k":
                        return new LazyVimCommandResult { Handled = true, NewLineIndex = Math.Max(0, currentLine - 1) };
                    case "G":
                    {
                        int max = Math.Max(0, (code ?? "").Replace("\r\n", "\n").Split('\n').Length - 1);
                        return new LazyVimCommandResult { Handled = true, NewLineIndex = max, StatusMessage = "End of file (G)" };
                    }
                    case "d":
                    case "y":
                    case "g":
                        PendingKeys = key;
                        return new LazyVimCommandResult { Handled = true, StatusMessage = key + "..." };
                    case "p":
                    {
                        var lines = (code ?? "").Replace("\r\n", "\n").Split('\n').ToList();
                        int at = Math.Max(0, Math.Min(lines.Count, currentLine + 1));
                        lines.Insert(at, YankRegister ?? "");
                        return new LazyVimCommandResult { Handled = true, NewCode = string.Join("\n", lines), NewLineIndex = at, StatusMessage = "Pasted line (p)" };
                    }
                }
                return new LazyVimCommandResult { Handled = false };
            }

            public LazyVimCommandResult ExecuteExCommand(string rawCommand, string code, string languageId)
            {
                string cmd = (rawCommand ?? "").Trim().TrimStart(':').Trim();
                Mode = LazyVimMode.Normal;
                CommandBuffer = "";
                if (string.IsNullOrEmpty(cmd)) return new LazyVimCommandResult { Handled = true };

                if (cmd == "w" || cmd == "write")
                    return new LazyVimCommandResult { Handled = true, Action = "save", StatusMessage = "Written to game code window (:w)" };
                if (cmd == "q" || cmd == "quit")
                    return new LazyVimCommandResult { Handled = true, Action = "quit", StatusMessage = "Closed workbench (:q)" };
                if (cmd == "wq" || cmd == "x")
                    return new LazyVimCommandResult { Handled = true, Action = "save_and_quit", StatusMessage = "Saved and closed (:wq)" };
                if (cmd == "run" || cmd == "Run")
                    return new LazyVimCommandResult { Handled = true, Action = "run", StatusMessage = "Executing active file (:run)" };
                if (cmd == "r" || cmd == "rstudio")
                    return new LazyVimCommandResult { Handled = true, Action = "open_rstudio", StatusMessage = "Opened RStudio Workbench (:r)" };
                if (cmd == "sql" || cmd == "d1")
                    return new LazyVimCommandResult { Handled = true, Action = "open_sql", StatusMessage = "Opened Cloudflare D1 SQL Studio (:sql)" };
                if (cmd == "fmt" || cmd == "format")
                    return new LazyVimCommandResult { Handled = true, Action = "format", NewCode = FormatCode(code, languageId), StatusMessage = "Formatted buffer (:fmt)" };
                if (cmd.StartsWith("set ", StringComparison.OrdinalIgnoreCase))
                {
                    string arg = cmd.Substring(4).Trim();
                    return new LazyVimCommandResult { Handled = true, Action = "set_preset", Argument = arg, StatusMessage = "Switched editor profile to " + arg };
                }

                return new LazyVimCommandResult { Handled = true, StatusMessage = "Unknown Ex command :" + cmd + " (try :w, :q, :run, :fmt, :r, :sql, :set intellij|vscode|lazyvim)" };
            }
        }
    }
}
