// Auto-Formatter for .java, .R, and .sql code files in JavaFarmer.Plugin.
// Pure C# (no Unity dependencies) so it can run safely inside Saver.WriteCodeFilesPrefix on save.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace JavaFarmer.Plugin.Editor
{
    public static class CodeFormatter
    {
        private static readonly string[] SqlMajorClauses =
        {
            "SELECT", "FROM", "WHERE", "INNER JOIN", "LEFT JOIN", "RIGHT JOIN", "JOIN",
            "GROUP BY", "HAVING", "ORDER BY", "LIMIT", "WITH", "UNION", "CREATE VIEW", "CREATE TABLE"
        };

        /// <summary>
        /// Formats source code cleanly according to its file extension (.java, .r/.R, .sql).
        /// Leaves Python (.py) and unsupported extensions untouched except trailing whitespace cleanup.
        /// </summary>
        public static string FormatByExtension(string code, string extension)
        {
            if (string.IsNullOrEmpty(code)) return code ?? "";
            string ext = (extension ?? "").Trim().ToLowerInvariant();
            if (ext == ".java" || ext == ".c" || ext == ".cpp" || ext == ".cs" || ext == ".rs" || ext == ".zig" || ext == ".js")
                return FormatBraceLanguage(code, ext == ".java" ? "\t" : "    ", "//");
            if (ext == ".r")
                return FormatBraceLanguage(code, "  ", "#");
            if (ext == ".sql")
                return FormatSql(code);
            return code;
        }

        private static string FormatBraceLanguage(string code, string indentUnit, string lineComment)
        {
            string[] lines = code.Replace("\r\n", "\n").Split('\n');
            var sb = new StringBuilder(code.Length + 32);
            int depth = 0;
            bool inBlockComment = false;
            bool supportsBlockComments = lineComment == "//";

            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                if (trimmed.Length == 0)
                {
                    if (i < lines.Length - 1) sb.Append('\n');
                    continue;
                }

                bool startsWithCloseBrace = !inBlockComment && trimmed[0] == '}';
                if (startsWithCloseBrace) depth = Math.Max(0, depth - 1);

                for (int d = 0; d < depth; d++) sb.Append(indentUnit);
                sb.Append(trimmed);
                if (i < lines.Length - 1) sb.Append('\n');

                int opens = 0, closes = 0;
                bool inStr = false;
                char quote = '\0';
                for (int c = 0; c < trimmed.Length; c++)
                {
                    char ch = trimmed[c];
                    if (inBlockComment)
                    {
                        if (ch == '*' && c + 1 < trimmed.Length && trimmed[c + 1] == '/')
                        {
                            inBlockComment = false;
                            c++;
                        }
                        continue;
                    }
                    if (inStr)
                    {
                        if (ch == '\\') { c++; continue; }
                        if (ch == quote) inStr = false;
                        continue;
                    }
                    if (supportsBlockComments && ch == '/' && c + 1 < trimmed.Length && trimmed[c + 1] == '*')
                    {
                        inBlockComment = true;
                        c++;
                        continue;
                    }
                    if (ch == '"' || ch == '\'') { inStr = true; quote = ch; continue; }
                    if (lineComment == "//" && ch == '/' && c + 1 < trimmed.Length && trimmed[c + 1] == '/') break;
                    if (lineComment == "#" && ch == '#') break;
                    if (ch == '{') opens++;
                    else if (ch == '}') closes++;
                }

                int net = opens - closes;
                if (startsWithCloseBrace) net++;
                depth = Math.Max(0, depth + net);
            }

            return sb.ToString();
        }

        private static string FormatSql(string code)
        {
            string[] rawLines = code.Replace("\r\n", "\n").Split('\n');
            var outLines = new List<string>(rawLines.Length);
            int parenDepth = 0;
            bool inBlockComment = false;

            foreach (var raw in rawLines)
            {
                string t = raw.Trim();
                if (t.Length == 0) { outLines.Add(""); continue; }
                if (!inBlockComment && t.StartsWith("--", StringComparison.Ordinal))
                {
                    outLines.Add(new string(' ', parenDepth * 2) + t);
                    continue;
                }

                if (!inBlockComment)
                {
                    // Uppercase leading SQL major clause keyword cleanly
                    foreach (var kw in SqlMajorClauses)
                    {
                        if (t.StartsWith(kw + " ", StringComparison.OrdinalIgnoreCase) ||
                            t.Equals(kw, StringComparison.OrdinalIgnoreCase))
                        {
                            t = kw + t.Substring(kw.Length);
                            break;
                        }
                    }
                }

                bool startsWithClose = !inBlockComment && t[0] == ')';
                if (startsWithClose) parenDepth = Math.Max(0, parenDepth - 1);
                outLines.Add(new string(' ', parenDepth * 2) + t);

                bool inStr = false;
                int opens = 0, closes = 0;
                for (int i = 0; i < t.Length; i++)
                {
                    char c = t[i];
                    if (inBlockComment)
                    {
                        if (c == '*' && i + 1 < t.Length && t[i + 1] == '/')
                        {
                            inBlockComment = false;
                            i++;
                        }
                        continue;
                    }
                    if (inStr)
                    {
                        if (c == '\'')
                        {
                            if (i + 1 < t.Length && t[i + 1] == '\'') { i++; continue; }
                            inStr = false;
                        }
                        continue;
                    }
                    if (c == '/' && i + 1 < t.Length && t[i + 1] == '*')
                    {
                        inBlockComment = true;
                        i++;
                        continue;
                    }
                    if (c == '\'') { inStr = true; continue; }
                    if (c == '-' && i + 1 < t.Length && t[i + 1] == '-') break;
                    if (c == '(') opens++;
                    else if (c == ')') closes++;
                }
                int net = opens - closes;
                if (startsWithClose) net++;
                parenDepth = Math.Max(0, parenDepth + net);
            }

            return string.Join("\n", outLines);
        }
    }
}
