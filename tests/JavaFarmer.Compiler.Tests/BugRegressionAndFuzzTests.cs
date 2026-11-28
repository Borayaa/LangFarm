using System;
using System.Text;
using JavaFarmer.Compiler;
using Xunit;

namespace JavaFarmer.Compiler.Tests
{
    public class BugRegressionAndFuzzTests
    {
        [Fact]
        public void RTidyverse_PreservesDollarColumnAccessInPipePlaceholder()
        {
            string r = "res <- df$petals |> mean(_, na.rm = TRUE)";
            string outCode = RTidyversePreprocessor.Transform(r);
            Assert.Contains("mean(df$petals, na.rm = TRUE)", outCode);
        }

        [Fact]
        public void RTidyverse_HandlesEscapedBackslashAndCommentPipes()
        {
            string r = string.Join("\n", new[]
            {
                "# keep this comment |> separate",
                "s <- \"path\\\\\" |> paste0(\"file.R\")",
                "x <- c(1, 2, 3) |>",
                "  mean()"
            });
            string outCode = RTidyversePreprocessor.Transform(r);
            Assert.Contains("# keep this comment |> separate\n", outCode);
            Assert.Contains("paste0(\"path\\\\\", \"file.R\")", outCode);
            Assert.Contains("mean(c(1, 2, 3))", outCode);
        }

        [Fact]
        public void RTidyverse_RewritesNestedParenGgplotChains()
        {
            string r = "p <- ggplot(df, aes(x = crop, y = n)) + geom_col(aes(fill = crop)) + labs(title = paste(\"Farm\", \"Yields\")) + theme_minimal()";
            string outCode = RTidyversePreprocessor.Transform(r);
            Assert.Contains("__jf_ggplot_eval(df, \"col\",", outCode);
            Assert.DoesNotContain("+ labs(", outCode);
        }

        [Fact]
        public void JavaOop_OptionalLoweringDoesNotCorruptListOrStringIsEmpty()
        {
            string java = @"
void main() {
    List<String> crops = new ArrayList<>();
    String label = """";
    Optional<String> opt = Optional.ofNullable(""Carrot"");
    if (!crops.isEmpty() && !label.isEmpty() && opt.isPresent() && !opt.isEmpty()) {
        String v = opt.orElse(getDefault(""fallback""));
        String got = opt.get();
    }
}";
            var res = JavaOopPreprocessor.Transform(java);
            Assert.Empty(res.Diagnostics);
            Assert.Contains("crops.isEmpty()", res.DesugaredSource);
            Assert.Contains("label.isEmpty()", res.DesugaredSource);
            Assert.Contains("(opt != null)", res.DesugaredSource);
            Assert.Contains("(opt == null)", res.DesugaredSource);
            Assert.Contains("(opt != null ? opt : (getDefault(\"fallback\")))", res.DesugaredSource);
        }

        [Fact]
        public void JavaOop_LowersNestedParenStringBuilderAndStreams()
        {
            string java = @"
void main() {
    StringBuilder sb = new StringBuilder(getPrefix(""A""));
    sb.append(formatCrop(""Carrot"", 42));
    List<Object> out = items.stream()
        .filter(x -> x.toString().length() > 2)
        .map(x -> x.toString().trim())
        .limit(5)
        .collect(Collectors.toList());
}";
            var res = JavaOopPreprocessor.Transform(java);
            Assert.Empty(res.Diagnostics);
            Assert.Contains("sb.add(String.valueOf(formatCrop(\"Carrot\", 42)))", res.DesugaredSource);
            Assert.Contains("__jf_stream_limit(__jf_stream_map(__jf_stream_filter(items, x -> x.toString().length() > 2), x -> x.toString().trim()), 5)", res.DesugaredSource);
        }

        [Fact]
        public void JavaOop_FindMatchingBraceIgnoresCommentsCharLiteralsAndEscapedBackslash()
        {
            string java = @"
class Tricky {
    public String work() {
        // } comment brace
        /* { block comment brace } */
        char c = '}';
        String path = ""C:\\dir\\"";
        return path;
    }
}
void main() {
    Tricky t = new Tricky();
    t.work();
}";
            var res = JavaOopPreprocessor.Transform(java);
            Assert.Empty(res.Diagnostics);
            Assert.Contains("Tricky", res.Classes);
            Assert.Contains("__jf_Tricky_work", res.DesugaredSource);
        }

        [Fact]
        public void Fuzz_PreprocessorsNeverThrowOn500RandomizedInputs()
        {
            var rng = new Random(20261128);
            const string alphabet = "abcxyz0123456789 \t\n\r(){}[]\"'\\#|%>%$_.:;,+-*/=<>";
            var sb = new StringBuilder();
            for (int iter = 0; iter < 500; iter++)
            {
                sb.Clear();
                int len = rng.Next(0, 220);
                for (int i = 0; i < len; i++)
                    sb.Append(alphabet[rng.Next(alphabet.Length)]);
                string input = sb.ToString();

                string rOut = RTidyversePreprocessor.Transform(input);
                Assert.NotNull(rOut);

                var jOut = JavaOopPreprocessor.Transform(input);
                Assert.NotNull(jOut);
                Assert.NotNull(jOut.DesugaredSource);
            }
        }
    }
}
