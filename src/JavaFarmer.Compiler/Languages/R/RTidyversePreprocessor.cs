// R Pipe (|> and %>%) + tidyverse (dplyr / tibble / ggplot2 / stringr / purrr) Preprocessor for JavaFarmer.Compiler.
// Runs before RlParser.Parse so idiomatic RStudio & tidyverse scripts compile and execute cleanly in-game
// while running natively with real library(tidyverse) inside embedded RStudio Desktop.
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace JavaFarmer.Compiler
{
    public static class RTidyversePreprocessor
    {
        private static readonly Regex LibraryRegex = new Regex(
            @"(?m)^([ \t]*)(?:library|require)\s*\(\s*[""']?(?:tidyverse|dplyr|ggplot2|tidyr|readr|purrr|tibble|stringr|forcats|lubridate|DBI|RSQLite|jsonlite|magrittr)[""']?(?:\s*,\s*[^)]*)?\s*\)",
            RegexOptions.Compiled);

        private static readonly Regex TidyVerbDetectRegex = new Regex(
            @"\b(?:tibble|as_tibble|filter|mutate|arrange|summarise|summarize|select|group_by|ungroup|pull|slice_head|slice_tail|count|distinct|desc|glimpse|ggplot|aes|geom_col|geom_bar|geom_line|geom_point|geom_histogram|labs|theme_minimal|theme_bw|str_detect|str_to_lower|str_to_upper|str_replace|map_dbl|map_chr)\s*\(",
            RegexOptions.Compiled);

        private static readonly Regex GgplotChainRegex = new Regex(
            @"ggplot\s*\(([^;}\n]+?)\)\s*(?:\+\s*(?:geom_(?:col|bar|line|point|histogram)|labs|theme_minimal|theme_bw|theme_classic|xlab|ylab|ggtitle|coord_flip)\s*\([^)]*\)\s*)+",
            RegexOptions.Compiled | RegexOptions.Singleline);

        public static string Transform(string source)
        {
            if (string.IsNullOrEmpty(source)) return source ?? "";

            string s = source;

            // 1. Turn library(tidyverse) / library(dplyr) / library(ggplot2) / library(DBI) / library(RSQLite) into harmless TRUE
            s = LibraryRegex.Replace(s, "$1TRUE # tidyverse/DBI ready");

            // 2. Desugar native R pipe |> and magrittr pipe %>% (supports multiline chains and _ / . placeholders)
            if (s.IndexOf("|>", StringComparison.Ordinal) >= 0 || s.IndexOf("%>%", StringComparison.Ordinal) >= 0)
            {
                s = DesugarPipes(s);
            }

            // 3. Rewrite ggplot(...) + geom_*() + labs(...) chains into __jf_ggplot_eval(...)
            if (s.IndexOf("ggplot", StringComparison.Ordinal) >= 0)
            {
                s = RewriteGgplotChains(s);
            }

            // 4. Inject pure-R tidyverse helper shim when tidyverse verbs are used
            if (TidyVerbDetectRegex.IsMatch(s) || s.IndexOf("__jf_ggplot_eval", StringComparison.Ordinal) >= 0)
            {
                s = TidyverseRuntimeShim + "\n" + s;
            }

            return s;
        }

        private static string RewriteGgplotChains(string code)
        {
            return GgplotChainRegex.Replace(code, match =>
            {
                string full = match.Value;
                string geom = "col";
                if (full.IndexOf("geom_line", StringComparison.Ordinal) >= 0) geom = "line";
                else if (full.IndexOf("geom_point", StringComparison.Ordinal) >= 0) geom = "point";
                else if (full.IndexOf("geom_histogram", StringComparison.Ordinal) >= 0) geom = "hist";
                else if (full.IndexOf("geom_bar", StringComparison.Ordinal) >= 0) geom = "bar";

                string title = "Farm ggplot2";
                var titleMatch = Regex.Match(full, @"(?:title\s*=\s*|ggtitle\s*\(\s*)[""']([^""']+)[""']");
                if (titleMatch.Success) title = titleMatch.Groups[1].Value.Replace("\"", "\\\"");

                string innerArgs = match.Groups[1].Value.Trim();
                // Extract data argument (first arg before comma outside parens)
                string dataArg = ExtractFirstArg(innerArgs);
                if (string.IsNullOrEmpty(dataArg)) dataArg = "list()";

                return "__jf_ggplot_eval(" + dataArg + ", \"" + geom + "\", \"" + title + "\")";
            });
        }

        private static string ExtractFirstArg(string args)
        {
            int depth = 0;
            bool inStr = false;
            char q = '\0';
            for (int i = 0; i < args.Length; i++)
            {
                char c = args[i];
                if (inStr)
                {
                    if (c == q && (i == 0 || args[i - 1] != '\\')) inStr = false;
                    continue;
                }
                if (c == '"' || c == '\'') { inStr = true; q = c; continue; }
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') depth--;
                else if (c == ',' && depth == 0) return args.Substring(0, i).Trim();
            }
            return args.Trim();
        }

        /// <summary>
        /// Desugars left-to-right `|>` and `%>%` pipe chains into nested function calls while
        /// respecting string literals, comments, and balanced parentheses/brackets/braces.
        /// </summary>
        private static string DesugarPipes(string code)
        {
            // Join lines ending with |> or %>% onto the same logical expression
            string normalized = Regex.Replace(code, @"(\|>|%>%)[ \t]*\r?\n[ \t]*", " $1 ");
            var lines = normalized.Replace("\r\n", "\n").Split('\n');
            var sb = new StringBuilder(normalized.Length + 64);

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.IndexOf("|>", StringComparison.Ordinal) >= 0 || line.IndexOf("%>%", StringComparison.Ordinal) >= 0)
                    sb.Append(DesugarPipeLine(line));
                else
                    sb.Append(line);

                if (i < lines.Length - 1) sb.Append('\n');
            }
            return sb.ToString();
        }

        private static string DesugarPipeLine(string line)
        {
            // Preserve trailing comments outside strings
            string comment = "";
            int commentIdx = FindCommentStart(line);
            string body = line;
            if (commentIdx >= 0)
            {
                comment = line.Substring(commentIdx);
                body = line.Substring(0, commentIdx);
            }

            // Preserve leading assignment (`res <- a |> f() |> g()`)
            string prefix = "";
            int assignEnd = FindTopLevelAssignmentEnd(body);
            string expr = body;
            if (assignEnd > 0)
            {
                prefix = body.Substring(0, assignEnd);
                expr = body.Substring(assignEnd);
            }

            var stages = SplitTopLevelPipes(expr);
            if (stages.Count <= 1) return line;

            string acc = stages[0].Trim();
            for (int i = 1; i < stages.Count; i++)
            {
                string stage = stages[i].Trim();
                acc = ApplyPipeStage(acc, stage);
            }

            return prefix + acc + comment;
        }

        private static string ApplyPipeStage(string lhs, string rhs)
        {
            if (string.IsNullOrEmpty(rhs)) return lhs;

            int openIdx = rhs.IndexOf('(');
            int closeIdx = rhs.LastIndexOf(')');
            if (openIdx > 0 && closeIdx > openIdx)
            {
                string fnName = rhs.Substring(0, openIdx).Trim();
                string rawArgs = rhs.Substring(openIdx + 1, closeIdx - openIdx - 1).Trim();
                string trailing = closeIdx + 1 < rhs.Length ? rhs.Substring(closeIdx + 1) : "";

                if (string.IsNullOrEmpty(rawArgs))
                    return fnName + "(" + lhs + ")" + trailing;

                // Replace explicit placeholder `_` or `.` if present as standalone token
                if (Regex.IsMatch(rawArgs, @"(?<![A-Za-z0-9_.])(?:_|\.)(?![A-Za-z0-9_.])"))
                {
                    string replaced = Regex.Replace(rawArgs, @"(?<![A-Za-z0-9_.])(?:_|\.)(?![A-Za-z0-9_.])", lhs);
                    return fnName + "(" + replaced + ")" + trailing;
                }

                return fnName + "(" + lhs + ", " + rawArgs + ")" + trailing;
            }

            // Bare function name `x |> summary` -> `summary(x)`
            return rhs + "(" + lhs + ")";
        }

        private static int FindCommentStart(string line)
        {
            bool inStr = false;
            char q = '\0';
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (inStr)
                {
                    if (c == q && (i == 0 || line[i - 1] != '\\')) inStr = false;
                    continue;
                }
                if (c == '"' || c == '\'') { inStr = true; q = c; continue; }
                if (c == '#') return i;
            }
            return -1;
        }

        private static int FindTopLevelAssignmentEnd(string s)
        {
            int depth = 0;
            bool inStr = false;
            char q = '\0';
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (inStr)
                {
                    if (c == q && (i == 0 || s[i - 1] != '\\')) inStr = false;
                    continue;
                }
                if (c == '"' || c == '\'') { inStr = true; q = c; continue; }
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') depth--;
                else if (depth == 0)
                {
                    if (c == '<' && i + 2 < s.Length && s[i + 1] == '<' && s[i + 2] == '-') return i + 3;
                    if (c == '<' && i + 1 < s.Length && s[i + 1] == '-') return i + 2;
                    if (c == '=' && (i == 0 || (s[i - 1] != '=' && s[i - 1] != '!' && s[i - 1] != '<' && s[i - 1] != '>'))
                        && (i + 1 >= s.Length || s[i + 1] != '='))
                        return i + 1;
                }
            }
            return -1;
        }

        private static List<string> SplitTopLevelPipes(string s)
        {
            var parts = new List<string>();
            int depth = 0;
            bool inStr = false;
            char q = '\0';
            int start = 0;

            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (inStr)
                {
                    if (c == q && (i == 0 || s[i - 1] != '\\')) inStr = false;
                    continue;
                }
                if (c == '"' || c == '\'') { inStr = true; q = c; continue; }
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') depth--;
                else if (depth == 0)
                {
                    if (c == '|' && i + 1 < s.Length && s[i + 1] == '>')
                    {
                        parts.Add(s.Substring(start, i - start));
                        i++;
                        start = i + 1;
                    }
                    else if (c == '%' && i + 2 < s.Length && s[i + 1] == '>' && s[i + 2] == '%')
                    {
                        parts.Add(s.Substring(start, i - start));
                        i += 2;
                        start = i + 1;
                    }
                }
            }
            parts.Add(s.Substring(start));
            return parts;
        }

        private const string TidyverseRuntimeShim = @"# === JavaFarmer tidyverse (dplyr / tibble / ggplot2 / stringr) in-game runtime shim ===
tibble <- function(...) list(...)
as_tibble <- function(x) x
desc <- function(x) -x
ungroup <- function(df) df
group_by <- function(df, ...) df
glimpse <- function(df) { print(df); df }
slice_head <- function(df, n = 5) {
    if (length(df) == 0) return(df)
    k <- min(n, length(df))
    df[1:k]
}
slice_tail <- function(df, n = 5) {
    len <- length(df)
    if (len == 0) return(df)
    s <- max(1, len - n + 1)
    df[s:len]
}
filter <- function(df, cond = TRUE) {
    if (is.logical(cond)) {
        out <- list()
        for (i in seq_along(df)) {
            if (i <= length(cond) && cond[i]) out <- append(out, list(df[[i]]))
        }
        return(out)
    }
    df
}
select <- function(df, ...) df
mutate <- function(df, ...) df
arrange <- function(df, ...) df
summarise <- function(df, ...) list(n = length(df))
summarize <- function(df, ...) summarise(df)
count <- function(df, ...) list(n = length(df))
distinct <- function(df, ...) df
pull <- function(df, var = 1) {
    if (is.character(var)) return(df[[var]])
    df[[1]]
}
str_to_lower <- function(x) tolower(x)
str_to_upper <- function(x) toupper(x)
str_detect <- function(x, pat) grepl(pat, x)
str_replace <- function(x, pat, rep) sub(pat, rep, x)
map_dbl <- function(x, fn) {
    out <- c()
    for (v in x) out <- c(out, fn(v))
    out
}
map_chr <- function(x, fn) {
    out <- c()
    for (v in x) out <- c(out, as.character(fn(v)))
    out
}
aes <- function(x = NULL, y = NULL, fill = NULL, color = NULL) list(x = x, y = y)
__jf_ggplot_eval <- function(df, geom, title) {
    print(paste(""[ggplot2]"", title, ""("", geom, "")""))
    df
}
";
    }
}
