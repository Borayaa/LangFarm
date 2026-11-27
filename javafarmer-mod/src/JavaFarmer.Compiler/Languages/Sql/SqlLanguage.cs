// SQL (SQLite) language module for JavaFarmer (.sql file extension).
// Auto-discovered by JavaFarmer.Compiler.Languages.All via reflection (public ILanguage with parameterless ctor).
// Lowering compiles .sql files into calls to the live Farm SQLite engine builtin (sql_exec) so running a .sql
// code window executes against the game's live SQLite database and refreshes the Cloudflare D1 Studio window.
using System;
using System.Collections.Generic;
using System.Text;

namespace JavaFarmer.Compiler.Languages.Sql
{
    public sealed class SqlLanguage : LanguageBase
    {
        public override string Id => "sql";
        public override string DisplayName => "SQL (SQLite)";
        public override string FileExtension => ".sql";
        public override IReadOnlyList<string> Extensions => new[] { ".sql" };
        public override string StubFileName => "JavaFarmerSchema.sql";

        static readonly EditorRules rules = new EditorRules
        {
            IndentAfter = new[] { "(" },
            OutdentOn = new[] { ")" },
            LineComment = "--",
            BlockCommentStart = "/*",
            BlockCommentEnd = "*/",
            IndentUnit = "  ",
            Brackets = new[] { "()" },
        };

        public override EditorRules Editor => rules;

        static readonly HashSet<string> keywordSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SELECT", "FROM", "WHERE", "JOIN", "INNER", "LEFT", "RIGHT", "OUTER", "CROSS", "ON",
            "GROUP", "BY", "HAVING", "ORDER", "ASC", "DESC", "LIMIT", "OFFSET", "DISTINCT", "AS",
            "AND", "OR", "NOT", "IN", "IS", "NULL", "LIKE", "BETWEEN", "CASE", "WHEN", "THEN", "ELSE", "END",
            "WITH", "RECURSIVE", "UNION", "ALL", "EXCEPT", "INTERSECT",
            "INSERT", "INTO", "VALUES", "UPDATE", "SET", "DELETE",
            "CREATE", "TABLE", "VIEW", "INDEX", "TRIGGER", "DROP", "ALTER", "IF", "EXISTS",
            "PRIMARY", "KEY", "FOREIGN", "REFERENCES", "AUTOINCREMENT", "DEFAULT", "UNIQUE",
            "PRAGMA", "EXPLAIN", "QUERY", "PLAN", "OVER", "PARTITION", "WINDOW",
            "INTEGER", "REAL", "TEXT", "BLOB", "NUMERIC"
        };

        static readonly HashSet<string> builtinFunctions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "COUNT", "SUM", "AVG", "MIN", "MAX", "ROUND", "COALESCE", "IFNULL", "NULLIF",
            "LENGTH", "LOWER", "UPPER", "SUBSTR", "PRINTF", "ROW_NUMBER", "RANK", "DENSE_RANK",
            "LAG", "LEAD", "GROUP_CONCAT", "TOTAL", "ABS"
        };

        public override IReadOnlyCollection<string> Keywords => keywordSet;

        public override string NewFileTemplate(string fileName, out int caret)
        {
            string tmpl =
                "-- Live SQLite query against The Farmer Was Replaced game data\n" +
                "-- Carrot planting costs (2 Hay + 2 Wood) vs your live inventory:\n" +
                "SELECT c.name AS crop, p.resource_name, p.cost_amount, r.amount AS owned\n" +
                "FROM crops c\n" +
                "JOIN planting_costs p ON c.id = p.crop_id\n" +
                "JOIN player_resources r ON p.resource_name = r.resource_name\n" +
                "WHERE c.name = 'Carrot';\n";
            caret = tmpl.Length;
            return tmpl;
        }

        /// <summary>
        /// Lowers a .sql script into IR that invokes the sql_exec(script) builtin registered by
        /// LanguageMasteryExtension / FarmSqliteEngine and prints formatted results to the game output.
        /// </summary>
        protected override IrModule Frontend(string source, CompileOptions options, List<Diagnostic> errors)
        {
            source = source ?? "";
            ValidateSqlSyntax(source, errors);

            string moduleName = string.IsNullOrEmpty(options?.FileName) ? "query" : options.FileName;
            var mod = new IrModule { Name = moduleName };

            // Emit top-level call: sql_exec("<escaped sql>")
            var call = new IrCall
            {
                Target = new IrName { Name = "sql_exec" },
                Args = new List<IrExpr> { new IrLiteral { Value = source } },
            };
            mod.TopLevel.Add(new IrExprStmt { Expr = call });
            return mod;
        }

        protected override string PrintImpl(IrModule module, PrintOptions options)
        {
            return "-- Auto-generated SQL view for module " + (module?.Name ?? "query") + "\nSELECT * FROM crops;\n";
        }

        public override IReadOnlyList<(int Start, int Length, TokenKind Kind)> Highlight(string source)
        {
            var tokens = new List<(int Start, int Length, TokenKind Kind)>();
            if (string.IsNullOrEmpty(source)) return tokens;

            int i = 0;
            int n = source.Length;
            while (i < n)
            {
                char c = source[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }

                // Line comment --
                if (c == '-' && i + 1 < n && source[i + 1] == '-')
                {
                    int start = i;
                    while (i < n && source[i] != '\n') i++;
                    tokens.Add((start, i - start, TokenKind.Comment));
                    continue;
                }

                // Block comment /* ... */
                if (c == '/' && i + 1 < n && source[i + 1] == '*')
                {
                    int start = i;
                    i += 2;
                    while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/')) i++;
                    i = Math.Min(n, i + 2);
                    tokens.Add((start, i - start, TokenKind.Comment));
                    continue;
                }

                // String literal '...'
                if (c == '\'')
                {
                    int start = i++;
                    while (i < n)
                    {
                        if (source[i] == '\'' && i + 1 < n && source[i + 1] == '\'') { i += 2; continue; }
                        if (source[i] == '\'') { i++; break; }
                        i++;
                    }
                    tokens.Add((start, i - start, TokenKind.String));
                    continue;
                }

                // Number
                if (char.IsDigit(c))
                {
                    int start = i;
                    while (i < n && (char.IsDigit(source[i]) || source[i] == '.')) i++;
                    tokens.Add((start, i - start, TokenKind.Number));
                    continue;
                }

                // Identifier / keyword / function
                if (char.IsLetter(c) || c == '_')
                {
                    int start = i;
                    while (i < n && (char.IsLetterOrDigit(source[i]) || source[i] == '_')) i++;
                    string word = source.Substring(start, i - start);
                    if (keywordSet.Contains(word))
                        tokens.Add((start, i - start, TokenKind.Keyword));
                    else if (builtinFunctions.Contains(word))
                        tokens.Add((start, i - start, TokenKind.Builtin));
                    else
                        tokens.Add((start, i - start, TokenKind.Identifier));
                    continue;
                }

                i++;
            }

            return tokens;
        }

        public override string ApiStubFile(out string fileName)
        {
            fileName = StubFileName;
            var sb = new StringBuilder();
            sb.AppendLine("-- JavaFarmer Live SQLite Game Schema Reference");
            sb.AppendLine("-- Tables automatically synced with your active farm:");
            sb.AppendLine("--   crops(id, name, yield_resource, base_yield, current_yield, upgraded_yield, growth_seconds, requires_tilled)");
            sb.AppendLine("--   planting_costs(id, crop_id, resource_name, cost_amount)");
            sb.AppendLine("--   player_resources(resource_name, amount, total_harvested)");
            sb.AppendLine("--   farm_tiles(tile_id, x, y, ground_type, crop_id, growth_pct, water_level, is_ready, petals)");
            sb.AppendLine("--   upgrades(id, name, track, unlocked, level, max_level, cost_resource, cost_amount)");
            sb.AppendLine("--   harvest_log(id, tick, crop_id, resource_name, amount, tile_x, tile_y, language)");
            return sb.ToString();
        }

        private static void ValidateSqlSyntax(string source, List<Diagnostic> errors)
        {
            int depth = 0;
            bool inSingle = false;
            int singleStart = 0;

            for (int i = 0; i < source.Length; i++)
            {
                char ch = source[i];
                if (!inSingle && ch == '-' && i + 1 < source.Length && source[i + 1] == '-')
                {
                    while (i < source.Length && source[i] != '\n') i++;
                    continue;
                }
                if (ch == '\'')
                {
                    if (!inSingle) { inSingle = true; singleStart = i; }
                    else if (i + 1 < source.Length && source[i + 1] == '\'') { i++; }
                    else { inSingle = false; }
                    continue;
                }
                if (!inSingle)
                {
                    if (ch == '(') depth++;
                    else if (ch == ')')
                    {
                        depth--;
                        if (depth < 0)
                        {
                            errors.Add(new Diagnostic("SQL syntax error: unmatched closing ')'", i, i + 1));
                            return;
                        }
                    }
                }
            }

            if (inSingle)
                errors.Add(new Diagnostic("SQL syntax error: unterminated string literal", singleStart, source.Length));
            if (depth > 0)
                errors.Add(new Diagnostic("SQL syntax error: unclosed '(' in query", Math.Max(0, source.Length - 1), source.Length));
        }
    }
}
