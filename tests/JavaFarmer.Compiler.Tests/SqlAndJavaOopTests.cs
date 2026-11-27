using System.Linq;
using JavaFarmer.Compiler;
using JavaFarmer.Compiler.Languages.Java;
using JavaFarmer.Compiler.Languages.Sql;
using Xunit;

namespace JavaFarmer.Compiler.Tests
{
    public class SqlAndJavaOopTests
    {
        [Fact]
        public void SqlLanguage_IsDiscoveredAndCompilesToSqlExec()
        {
            var sqlLang = Languages.Get("sql");
            Assert.NotNull(sqlLang);
            Assert.Equal(".sql", sqlLang.FileExtension);

            var res = sqlLang.Compile("SELECT * FROM planting_costs WHERE crop_id = 'Carrot';", new CompileOptions { FileName = "economy" });
            Assert.True(res.Success);
            Assert.Contains("sql_exec", res.Python);
        }

        [Fact]
        public void SqlLanguage_DetectsUnterminatedStringAndUnbalancedParens()
        {
            var sqlLang = new SqlLanguage();
            var badString = sqlLang.Compile("SELECT * FROM crops WHERE name = 'Carrot;", new CompileOptions { FileName = "bad1" });
            Assert.False(badString.Success);
            Assert.NotEmpty(badString.Errors);

            var badParen = sqlLang.Compile("SELECT COUNT(*) FROM crops);", new CompileOptions { FileName = "bad2" });
            Assert.False(badParen.Success);
            Assert.NotEmpty(badParen.Errors);
        }

        [Fact]
        public void JavaOopPreprocessor_ValidatesInterfaceContractsAndLowersInstanceDispatchAndSuper()
        {
            string validSource = @"
interface Harvester {
    void work();
}
class BaseBot {
    String tag;
    public BaseBot(String tag) {
        this.tag = tag;
    }
}
class CarrotBot extends BaseBot implements Harvester {
    public CarrotBot(String tag) {
        super(tag);
    }
    public void work() {
        harvest();
    }
}
void main() {
    Harvester bot = new CarrotBot(""Alpha"");
    bot.work();
}";
            var ok = JavaOopPreprocessor.Transform(validSource);
            Assert.Empty(ok.Diagnostics);
            Assert.Contains("Harvester", ok.Interfaces);
            Assert.Contains("CarrotBot", ok.Classes);
            Assert.Contains("__jf_new_CarrotBot", ok.DesugaredSource);
            Assert.Contains("__jf_init_BaseBot", ok.DesugaredSource);
            Assert.Contains("__jf_dispatch_Harvester_work", ok.DesugaredSource);

            string brokenSource = @"
interface Policy {
    void requiredStep();
}
class BrokenBot implements Policy {
    public BrokenBot() {}
}
void main() {
    Policy p = new BrokenBot();
}";
            var bad = JavaOopPreprocessor.Transform(brokenSource);
            Assert.NotEmpty(bad.Diagnostics);
        }

        [Fact]
        public void JavaOopPreprocessor_LowersFarmDbJdbcRBridgeAndPolyglotCalls()
        {
            string javaSql = @"
void main() {
    Connection conn = DriverManager.getConnection(""jdbc:sqlite:farm.db"");
    Statement stmt = conn.createStatement();
    ResultSet rs = stmt.executeQuery(""SELECT * FROM planting_costs WHERE crop_id = 'Carrot'"");
    double grassYield = FarmDB.scalarNumber(""SELECT current_yield FROM crops WHERE id = 'Grass'"");
    Polyglot.publish(""farm"", ""grass_yield"", ""10"");
    RBridge.sqlPlot(""Crop Yields"", ""SELECT id, current_yield FROM crops ORDER BY current_yield DESC"");
}";
            var res = JavaOopPreprocessor.Transform(javaSql);
            Assert.Empty(res.Diagnostics);
            Assert.Contains("javaSqlQuery(", res.DesugaredSource);
            Assert.Contains("javaSqlScalarNum(", res.DesugaredSource);
            Assert.Contains("polyglotPublish(", res.DesugaredSource);
            Assert.Contains("polyglotSqlPlot(", res.DesugaredSource);
        }

        [Fact]
        public void RLanguage_SupportsIdiomaticLibraryDataFrameDbiAndPolyglotAliases()
        {
            var rLang = Languages.Get("r");
            Assert.NotNull(rLang);
            string rCode = @"
library(DBI)
library(RSQLite)
df <- data.frame(crop = c(""Grass"", ""Carrot""), yield = c(10, 1))
con <- DBI::dbConnect(RSQLite::SQLite(), "":memory:"")
java_publish(""farm"", ""top_crop"", ""Grass"")
sql_plot(""Live Yields"", ""SELECT id, current_yield FROM crops"")
";
            var res = rLang.Compile(rCode, new CompileOptions { FileName = "polyglot_r" });
            Assert.True(res.Success, string.Join("; ", res.Errors.Select(e => e.Message)));
            Assert.Contains("r_db_connect", res.Python);
            Assert.Contains("polyglot_publish", res.Python);
            Assert.Contains("polyglot_sql_plot", res.Python);
        }
    }
}
