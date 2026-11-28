// Full Java OOP + RStudio Bridge + SQL/JDBC Preprocessor for JavaFarmer.Compiler.Languages.Java.
// Adds support for:
//   - interface declarations + compile-time `implements` contract verification
//   - class declarations with fields, public/private/protected modifiers, constructors, `this.` field/method access
//   - `extends` single inheritance + `super(...)` constructor chaining
//   - `new ClassName(args...)` instantiation + automatic `obj.method(args)` / `iface.method(args)` dispatch
//   - Live SQL integration via `FarmDB.*` and JDBC `DriverManager` / `Connection` / `Statement` / `ResultSet`
//   - Live RStudio & Polyglot integration via `RBridge.*`, `RStudio.*`, and `Polyglot.*`
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace JavaFarmer.Compiler
{
    public sealed class JavaOopResult
    {
        public string DesugaredSource;
        public List<Diagnostic> Diagnostics = new List<Diagnostic>();
        public List<string> Interfaces = new List<string>();
        public List<string> Classes = new List<string>();
    }

    public sealed class JavaInterfaceInfo
    {
        public string Name;
        public int Start;
        public List<(string ReturnType, string Name, int Arity)> Methods = new List<(string, string, int)>();
    }

    public sealed class JavaClassInfo
    {
        public string Name;
        public string SuperClass;
        public List<string> Interfaces = new List<string>();
        public int Start;
        public List<(string Type, string Name, string Init)> Fields = new List<(string, string, string)>();
        public List<(List<(string Type, string Name)> Params, string Body)> Constructors = new List<(List<(string, string)>, string)>();
        public List<(string ReturnType, string Name, List<(string Type, string Name)> Params, string Body, bool IsStatic)> Methods =
            new List<(string, string, List<(string, string)>, string, bool)>();
    }

    public static class JavaOopPreprocessor
    {
        private static readonly Regex InterfaceRegex = new Regex(
            @"(?:public\s+)?interface\s+([A-Za-z_]\w*)\s*\{([^{}]*)\}",
            RegexOptions.Compiled | RegexOptions.Singleline);

        private static readonly Regex ClassHeaderRegex = new Regex(
            @"(?:public\s+)?(?:abstract\s+)?class\s+([A-Za-z_]\w*)(?:\s+extends\s+([A-Za-z_]\w*))?(?:\s+implements\s+([A-Za-z_,\s\w]+))?\s*\{",
            RegexOptions.Compiled);

        private static readonly Regex InterfaceMethodRegex = new Regex(
            @"(?:public\s+|abstract\s+)*([A-Za-z_][\w<>\[\]]*)\s+([A-Za-z_]\w*)\s*\(([^)]*)\)\s*;",
            RegexOptions.Compiled);

        public static bool UsesOopFeatures(string source)
        {
            if (string.IsNullOrEmpty(source)) return false;
            return Regex.IsMatch(source, @"\b(interface|implements|extends|new\s+[A-Z]\w*\s*\()", RegexOptions.Singleline)
                || Regex.Matches(source, @"\bclass\s+[A-Za-z_]\w*").Count > 1;
        }

        public static bool UsesSqlFeatures(string source)
        {
            if (string.IsNullOrEmpty(source)) return false;
            return source.IndexOf("FarmDB.", StringComparison.Ordinal) >= 0
                || source.IndexOf("DriverManager.", StringComparison.Ordinal) >= 0;
        }

        public static bool UsesRBridgeFeatures(string source)
        {
            if (string.IsNullOrEmpty(source)) return false;
            return source.IndexOf("RBridge.", StringComparison.Ordinal) >= 0
                || source.IndexOf("RStudio.", StringComparison.Ordinal) >= 0
                || source.IndexOf("Polyglot.", StringComparison.Ordinal) >= 0;
        }

        public static bool UsesStdlibFeatures(string source)
        {
            if (string.IsNullOrEmpty(source)) return false;
            return source.IndexOf("Optional", StringComparison.Ordinal) >= 0
                || source.IndexOf("StringBuilder", StringComparison.Ordinal) >= 0
                || source.IndexOf("Comparator.comparing", StringComparison.Ordinal) >= 0
                || source.IndexOf("Map.Entry", StringComparison.Ordinal) >= 0
                || source.IndexOf(".stream()", StringComparison.Ordinal) >= 0
                || source.IndexOf("::", StringComparison.Ordinal) >= 0;
        }

        /// <summary>
        /// Validates all interface contracts and lowers classes, constructors, inheritance, instance/interface
        /// method calls, Java stdlib (Optional, StringBuilder, Streams, Comparator, Map.Entry, method refs),
        /// Java SQL (FarmDB / JDBC), and Java <-> R (RBridge / RStudio / Polyglot) calls.
        /// </summary>
        public static JavaOopResult Transform(string source)
        {
            var result = new JavaOopResult { DesugaredSource = source ?? "" };
            bool hasOop = UsesOopFeatures(source);
            bool hasSql = UsesSqlFeatures(source);
            bool hasRBridge = UsesRBridgeFeatures(source);
            bool hasStdlib = UsesStdlibFeatures(source);
            if (!hasOop && !hasSql && !hasRBridge && !hasStdlib) return result;

            if (!hasOop)
            {
                string rewrittenSimple = RewriteJavaStdlib(result.DesugaredSource);
                result.DesugaredSource = RewriteJavaBridgeCalls(rewrittenSimple);
                return result;
            }

            var interfaces = new Dictionary<string, JavaInterfaceInfo>(StringComparer.Ordinal);
            var classes = new Dictionary<string, JavaClassInfo>(StringComparer.Ordinal);

            // 1. Extract interfaces
            string working = InterfaceRegex.Replace(source, match =>
            {
                var info = new JavaInterfaceInfo
                {
                    Name = match.Groups[1].Value,
                    Start = match.Index,
                };
                foreach (Match mm in InterfaceMethodRegex.Matches(match.Groups[2].Value))
                {
                    string ret = mm.Groups[1].Value.Trim();
                    string mName = mm.Groups[2].Value.Trim();
                    int arity = ParseParams(mm.Groups[3].Value).Count;
                    info.Methods.Add((ret, mName, arity));
                }
                interfaces[info.Name] = info;
                result.Interfaces.Add(info.Name);
                return "// interface " + info.Name + " verified\n";
            });

            // 2. Extract class blocks with balanced braces
            var extractedRanges = new List<(int Start, int End, JavaClassInfo Info)>();
            foreach (Match m in ClassHeaderRegex.Matches(working))
            {
                string className = m.Groups[1].Value;
                if (className == "Main") continue;

                int openBrace = m.Index + m.Length - 1;
                int closeBrace = FindMatchingBrace(working, openBrace);
                if (closeBrace < 0)
                {
                    result.Diagnostics.Add(new Diagnostic("Unclosed class body for '" + className + "'", m.Index, m.Index + m.Length));
                    return result;
                }

                var cls = new JavaClassInfo
                {
                    Name = className,
                    SuperClass = m.Groups[2].Success ? m.Groups[2].Value.Trim() : null,
                    Start = m.Index,
                };
                if (m.Groups[3].Success)
                {
                    foreach (var iface in m.Groups[3].Value.Split(','))
                    {
                        var trimmed = iface.Trim();
                        if (!string.IsNullOrEmpty(trimmed)) cls.Interfaces.Add(trimmed);
                    }
                }

                string body = working.Substring(openBrace + 1, closeBrace - openBrace - 1);
                ParseClassMembers(cls, body);
                classes[cls.Name] = cls;
                result.Classes.Add(cls.Name);
                extractedRanges.Add((m.Index, closeBrace + 1, cls));
            }

            // 3. Verify all `implements` interface contracts (including inherited methods)
            foreach (var cls in classes.Values)
            {
                foreach (var ifaceName in cls.Interfaces)
                {
                    if (!interfaces.TryGetValue(ifaceName, out var iface))
                    {
                        result.Diagnostics.Add(new Diagnostic(
                            "Class '" + cls.Name + "' implements unknown interface '" + ifaceName + "'",
                            cls.Start, cls.Start + cls.Name.Length));
                        continue;
                    }
                    foreach (var req in iface.Methods)
                    {
                        if (!HasMethodInHierarchy(cls, req.Name, req.Arity, classes))
                        {
                            result.Diagnostics.Add(new Diagnostic(
                                "Class '" + cls.Name + "' must implement interface method '" + ifaceName + "." + req.Name + "' (" + req.Arity + " args)",
                                cls.Start, cls.Start + cls.Name.Length));
                        }
                    }
                }
            }

            if (result.Diagnostics.Count > 0) return result;

            // 4. Emit lowered constructor, init & virtual dispatch helper functions
            var loweredHelpers = new StringBuilder();
            loweredHelpers.AppendLine("// === Lowered Java OOP Classes & Constructors ===");
            foreach (var cls in classes.Values)
            {
                EmitLoweredClass(loweredHelpers, cls, classes);
            }

            // Emit interface polymorphic dispatchers
            foreach (var iface in interfaces.Values)
            {
                var implementors = classes.Values.Where(c => ImplementsInterface(c, iface.Name, classes)).ToList();
                foreach (var sig in iface.Methods)
                {
                    EmitPolymorphicDispatcher(loweredHelpers, iface.Name, sig.ReturnType, sig.Name, sig.Arity, implementors, classes);
                }
            }

            // 5. Remove original non-Main class declarations & record typed OOP variables
            var stripped = new StringBuilder();
            int cursor = 0;
            foreach (var r in extractedRanges.OrderBy(x => x.Start))
            {
                stripped.Append(working.Substring(cursor, r.Start - cursor));
                cursor = r.End;
            }
            stripped.Append(working.Substring(cursor));

            string rewritten = stripped.ToString();

            // Track local variable declarations like `CarrotBot bot = new CarrotBot(...);` or `Harvester h = bot;`
            var varTypes = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var typeName in classes.Keys.Concat(interfaces.Keys))
            {
                foreach (Match vm in Regex.Matches(rewritten, @"\b" + Regex.Escape(typeName) + @"\s+([a-z_]\w*)\s*="))
                {
                    varTypes[vm.Groups[1].Value] = typeName;
                }
            }

            // Rewrite `varName.method(args)` on OOP variables to lowered class/interface dispatchers
            foreach (var kv in varTypes)
            {
                string varName = kv.Key;
                string typeName = kv.Value;
                if (interfaces.TryGetValue(typeName, out var iface))
                {
                    foreach (var sig in iface.Methods)
                    {
                        rewritten = RewriteInstanceCall(rewritten, varName, sig.Name, "__jf_dispatch_" + iface.Name + "_" + sig.Name);
                    }
                }
                else if (classes.TryGetValue(typeName, out var cls))
                {
                    foreach (var m in CollectHierarchyMethods(cls, classes))
                    {
                        if (m.IsStatic) continue;
                        rewritten = RewriteInstanceCall(rewritten, varName, m.Name, "__jf_" + m.Owner + "_" + m.Name);
                    }
                }
            }

            // Rewrite `new ClassName(...)` calls
            foreach (var clsName in classes.Keys)
            {
                rewritten = Regex.Replace(
                    rewritten,
                    @"\bnew\s+" + Regex.Escape(clsName) + @"\s*\(",
                    "__jf_new_" + clsName + "(");
            }

            // Rewrite interface/class-typed variable declarations to Map<String, Object>
            foreach (var typeName in classes.Keys.Concat(interfaces.Keys))
            {
                rewritten = Regex.Replace(
                    rewritten,
                    @"\b" + Regex.Escape(typeName) + @"\s+([a-z_]\w*\s*=)",
                    "Map<String, Object> $1");
            }

            string combined = RewriteJavaBridgeCalls(RewriteJavaStdlib(loweredHelpers + "\n" + rewritten));
            result.DesugaredSource = combined;
            return result;
        }

        /// <summary>
        /// Lowers Java standard library features: Optional, StringBuilder, Comparator.comparing,
        /// Map.Entry, method references (Type::method), and chained Stream operations.
        /// </summary>
        private static string RewriteJavaStdlib(string code)
        {
            if (string.IsNullOrEmpty(code)) return code ?? "";
            string s = code;

            // --- Method references (Type::method) -> lambdas
            s = Regex.Replace(s, @"\bSystem\.out::println\b", "__x -> System.out.println(__x)");
            s = Regex.Replace(s, @"\bString::valueOf\b", "__x -> String.valueOf(__x)");
            s = Regex.Replace(s, @"\bString::toUpperCase\b", "__x -> __x.toUpperCase()");
            s = Regex.Replace(s, @"\bString::toLowerCase\b", "__x -> __x.toLowerCase()");
            s = Regex.Replace(s, @"\bString::length\b", "__x -> __x.length()");
            s = Regex.Replace(s, @"\bString::trim\b", "__x -> __x.trim()");
            s = Regex.Replace(s, @"\bMath::abs\b", "__x -> Math.abs(__x)");
            s = Regex.Replace(s, @"\b([A-Za-z_]\w*)::([a-z_]\w*)\b", "__x -> $1.$2(__x)");

            // --- Optional<T> lowering
            s = Regex.Replace(s, @"\bOptional<[^>]+>\s+", "Object ");
            s = Regex.Replace(s, @"\bOptional\.empty\s*\(\s*\)", "null");
            s = Regex.Replace(s, @"\bOptional\.ofNullable\s*\(([^)]+)\)", "($1)");
            s = Regex.Replace(s, @"\bOptional\.of\s*\(([^)]+)\)", "($1)");
            s = Regex.Replace(s, @"\b([A-Za-z_]\w*)\.isPresent\s*\(\s*\)", "($1 != null)");
            s = Regex.Replace(s, @"\b([A-Za-z_]\w*)\.isEmpty\s*\(\s*\)", "($1 == null)");
            s = Regex.Replace(s, @"\b([A-Za-z_]\w*)\.orElse\s*\(([^)]+)\)", "($1 != null ? $1 : ($2))");
            s = Regex.Replace(s, @"\b([A-Za-z_]\w*)\.get\s*\(\s*\)", "$1");

            // --- StringBuilder lowering (backed by List<String> + String.join)
            var sbVars = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(s, @"\bStringBuilder\s+([A-Za-z_]\w*)\s*="))
                sbVars.Add(m.Groups[1].Value);

            s = Regex.Replace(s, @"\bStringBuilder\s+", "List<String> ");
            s = Regex.Replace(s, @"\bnew\s+StringBuilder\s*\(\s*\)", "new ArrayList<String>()");
            s = Regex.Replace(s, @"\bnew\s+StringBuilder\s*\(([^)]+)\)", "new ArrayList<String>(Arrays.asList(String.valueOf($1)))");
            foreach (var v in sbVars)
            {
                string ev = Regex.Escape(v);
                s = Regex.Replace(s, @"\b" + ev + @"\.append\s*\(([^)]+)\)", v + ".add(String.valueOf($1))");
                s = Regex.Replace(s, @"\b" + ev + @"\.toString\s*\(\s*\)", "String.join(\"\", " + v + ")");
                s = Regex.Replace(s, @"\b" + ev + @"\.length\s*\(\s*\)", "String.join(\"\", " + v + ").length()");
            }

            // --- Map.Entry lowering
            s = Regex.Replace(s, @"\bMap\.Entry<[^>]+>\s+", "Object ");

            // --- Comparator.comparing(fn) lowering
            s = Regex.Replace(s, @"\bComparator\.comparing\s*\(([^)]+)\)", "$1");

            // --- Chained Stream operations (.stream().filter().map().sorted().limit().toList()/collect()/count())
            if (s.IndexOf(".stream()", StringComparison.Ordinal) >= 0)
            {
                s = LowerStreamPipelines(s);
            }

            return s;
        }

        private static string LowerStreamPipelines(string code)
        {
            // Support common Stream pipelines:
            //   xs.stream().filter(p).map(f).limit(n).collect(Collectors.toList())
            //   xs.stream().filter(p).map(f).toList()
            //   xs.stream().filter(p).count()
            string s = code;

            // Normalize .collect(Collectors.toList()) -> .toList()
            s = Regex.Replace(s, @"\.collect\s*\(\s*Collectors\.toList\s*\(\s*\)\s*\)", ".toList()");

            // Rewrite `src.stream().filter(p).map(m).toList()`
            s = Regex.Replace(
                s,
                @"([A-Za-z_]\w*)\.stream\(\)\s*\.filter\(([^)]+)\)\s*\.map\(([^)]+)\)\s*\.toList\(\)",
                "__jf_stream_filter_map($1, $2, $3)");

            // Rewrite `src.stream().filter(p).toList()`
            s = Regex.Replace(
                s,
                @"([A-Za-z_]\w*)\.stream\(\)\s*\.filter\(([^)]+)\)\s*\.toList\(\)",
                "__jf_stream_filter($1, $2)");

            // Rewrite `src.stream().map(m).toList()`
            s = Regex.Replace(
                s,
                @"([A-Za-z_]\w*)\.stream\(\)\s*\.map\(([^)]+)\)\s*\.toList\(\)",
                "__jf_stream_map($1, $2)");

            // Rewrite `src.stream().filter(p).count()`
            s = Regex.Replace(
                s,
                @"([A-Za-z_]\w*)\.stream\(\)\s*\.filter\(([^)]+)\)\s*\.count\(\)",
                "__jf_stream_filter($1, $2).size()");

            // Rewrite `src.stream().limit(n).toList()`
            s = Regex.Replace(
                s,
                @"([A-Za-z_]\w*)\.stream\(\)\s*\.limit\(([^)]+)\)\s*\.toList\(\)",
                "__jf_stream_limit($1, $2)");

            // Rewrite `src.stream().sorted().toList()`
            s = Regex.Replace(
                s,
                @"([A-Za-z_]\w*)\.stream\(\)\s*\.sorted\([^)]*\)\s*\.toList\(\)",
                "__jf_stream_sorted($1)");

            // Rewrite bare `src.stream().toList()` / `src.stream().count()`
            s = Regex.Replace(s, @"([A-Za-z_]\w*)\.stream\(\)\s*\.toList\(\)", "new ArrayList<>($1)");
            s = Regex.Replace(s, @"([A-Za-z_]\w*)\.stream\(\)\s*\.count\(\)", "$1.size()");

            if (s.IndexOf("__jf_stream_", StringComparison.Ordinal) >= 0 &&
                s.IndexOf("List<Object> __jf_stream_filter(", StringComparison.Ordinal) < 0)
            {
                s = StreamRuntimeHelpers + "\n" + s;
            }
            return s;
        }

        private const string StreamRuntimeHelpers = @"// === Lowered Java Stream Helpers ===
List<Object> __jf_stream_filter(List<Object> src, java.util.function.Function<Object, Boolean> pred) {
    List<Object> out = new ArrayList<>();
    for (Object item : src) { if (pred.apply(item)) out.add(item); }
    return out;
}
List<Object> __jf_stream_map(List<Object> src, java.util.function.Function<Object, Object> fn) {
    List<Object> out = new ArrayList<>();
    for (Object item : src) { out.add(fn.apply(item)); }
    return out;
}
List<Object> __jf_stream_filter_map(List<Object> src, java.util.function.Function<Object, Boolean> pred, java.util.function.Function<Object, Object> fn) {
    List<Object> out = new ArrayList<>();
    for (Object item : src) { if (pred.apply(item)) out.add(fn.apply(item)); }
    return out;
}
List<Object> __jf_stream_limit(List<Object> src, int n) {
    List<Object> out = new ArrayList<>();
    int i = 0;
    for (Object item : src) { if (i >= n) break; out.add(item); i++; }
    return out;
}
List<Object> __jf_stream_sorted(List<Object> src) {
    List<Object> out = new ArrayList<>(src);
    Collections.sort(out);
    return out;
}
";

        private static string RewriteInstanceCall(string code, string varName, string methodName, string targetFunc)
        {
            string pattern = @"\b" + Regex.Escape(varName) + @"\." + Regex.Escape(methodName) + @"\s*\(";
            return Regex.Replace(code, pattern, match =>
            {
                int afterParen = match.Index + match.Length;
                bool emptyArgs = afterParen < code.Length && code.Substring(afterParen).TrimStart().StartsWith(")");
                return emptyArgs
                    ? targetFunc + "(" + varName
                    : targetFunc + "(" + varName + ", ";
            });
        }

        private static string RewriteJavaBridgeCalls(string code)
        {
            string s = code;

            // --- Java SQL integration (FarmDB & JDBC)
            s = Regex.Replace(s, @"\bFarmDB\.query\s*\(", "javaSqlQuery(");
            s = Regex.Replace(s, @"\bFarmDB\.rowCount\s*\(", "javaSqlRowCount(");
            s = Regex.Replace(s, @"\bFarmDB\.getCell\s*\(", "javaSqlCell(");
            s = Regex.Replace(s, @"\bFarmDB\.scalar\s*\(", "javaSqlScalar(");
            s = Regex.Replace(s, @"\bFarmDB\.scalarNumber\s*\(", "javaSqlScalarNum(");
            s = Regex.Replace(s, @"\bFarmDB\.tables\s*\(\s*\)", "javaSqlTables()");
            s = Regex.Replace(s, @"\bFarmDB\.execute\s*\(", "sqlExec(");
            s = Regex.Replace(s, @"\bFarmDB\.sqlToR\s*\(", "polyglotSqlToR(");
            s = Regex.Replace(s, @"\bFarmDB\.sqlPlot\s*\(", "polyglotSqlPlot(");
            s = Regex.Replace(s, @"\bDriverManager\.getConnection\s*\([^)]*\)", "\"sqlite:farm.db\"");
            s = Regex.Replace(s, @"\b[a-zA-Z_]\w*\.createStatement\s*\(\s*\)", "\"stmt\"");
            s = Regex.Replace(s, @"\b[a-zA-Z_]\w*\.executeQuery\s*\(", "javaSqlQuery(");
            s = Regex.Replace(s, @"\b[a-zA-Z_]\w*\.executeUpdate\s*\(", "sqlExec(");
            s = Regex.Replace(s, @"\b(Connection|Statement|PreparedStatement)\s+", "String ");
            s = Regex.Replace(s, @"\bResultSet\s+", "int ");

            // --- Java <-> RStudio & Polyglot integration (RBridge / RStudio / Polyglot)
            s = Regex.Replace(s, @"\b(?:RBridge|RStudio)\.open\s*\(\s*\)", "openRstudio()");
            s = Regex.Replace(s, @"\b(?:RBridge|RStudio)\.barplot\s*\(", "rBarplot(");
            s = Regex.Replace(s, @"\b(?:RBridge|RStudio)\.plot\s*\(", "rPlot(");
            s = Regex.Replace(s, @"\b(?:RBridge|RStudio)\.hist\s*\(", "rHist(");
            s = Regex.Replace(s, @"\b(?:RBridge|RStudio)\.boxplot\s*\(", "rBoxplot(");
            s = Regex.Replace(s, @"\b(?:RBridge|RStudio)\.ggplot\s*\(", "rGgplot(");
            s = Regex.Replace(s, @"\b(?:RBridge|RStudio)\.summary\s*\(", "rSummary(");
            s = Regex.Replace(s, @"\b(?:RBridge|RStudio)\.lmSlope\s*\(", "rLmSlope(");
            s = Regex.Replace(s, @"\b(?:RBridge|RStudio)\.lmR2\s*\(", "rLmR2(");
            s = Regex.Replace(s, @"\b(?:RBridge|RStudio)\.sqlToDataFrame\s*\(", "polyglotSqlToR(");
            s = Regex.Replace(s, @"\b(?:RBridge|RStudio)\.sqlPlot\s*\(", "polyglotSqlPlot(");
            s = Regex.Replace(s, @"\b(?:RBridge|RStudio)\.(?:sqlLmR2|evalLm)\s*\(", "polyglotEvalLm(");

            s = Regex.Replace(s, @"\bPolyglot\.publish\s*\(", "polyglotPublish(");
            s = Regex.Replace(s, @"\bPolyglot\.fetchNumber\s*\(", "polyglotFetchNum(");
            s = Regex.Replace(s, @"\bPolyglot\.fetch\s*\(", "polyglotFetch(");

            return s;
        }

        private static void EmitLoweredClass(StringBuilder sb, JavaClassInfo cls, Dictionary<string, JavaClassInfo> allClasses)
        {
            var chain = GetHierarchy(cls, allClasses);
            var ctors = cls.Constructors.Count > 0
                ? cls.Constructors
                : new List<(List<(string Type, string Name)> Params, string Body)> { (new List<(string, string)>(), "") };

            var primary = ctors[0];
            string paramSig = string.Join(", ", primary.Params.Select(p => p.Type + " " + p.Name));
            string initParamSig = string.Join(", ", new[] { "Map<String, Object> __self" }.Concat(primary.Params.Select(p => p.Type + " " + p.Name)));

            // Initializer helper so subclasses can invoke super(...)
            sb.AppendLine("void __jf_init_" + cls.Name + "(" + initParamSig + ") {");
            sb.AppendLine(RewriteSelfAccess(primary.Body, cls, chain, allClasses));
            sb.AppendLine("}");

            // Constructor wrapper
            string initCallArgs = string.Join(", ", new[] { "__self" }.Concat(primary.Params.Select(p => p.Name)));
            sb.AppendLine("Map<String, Object> __jf_new_" + cls.Name + "(" + paramSig + ") {");
            sb.AppendLine("    Map<String, Object> __self = new HashMap<String, Object>();");
            sb.AppendLine("    __self.put(\"__class\", \"" + cls.Name + "\");");
            foreach (var ancestor in chain)
            {
                foreach (var f in ancestor.Fields)
                {
                    string init = string.IsNullOrEmpty(f.Init) ? DefaultValue(f.Type) : f.Init;
                    sb.AppendLine("    __self.put(\"" + f.Name + "\", " + init + ");");
                }
            }
            sb.AppendLine("    __jf_init_" + cls.Name + "(" + initCallArgs + ");");
            sb.AppendLine("    return __self;");
            sb.AppendLine("}");

            // Methods
            foreach (var m in cls.Methods)
            {
                string mParams = m.IsStatic
                    ? string.Join(", ", m.Params.Select(p => p.Type + " " + p.Name))
                    : string.Join(", ", new[] { "Map<String, Object> __self" }.Concat(m.Params.Select(p => p.Type + " " + p.Name)));
                sb.AppendLine(m.ReturnType + " __jf_" + cls.Name + "_" + m.Name + "(" + mParams + ") {");
                sb.AppendLine(RewriteSelfAccess(m.Body, cls, chain, allClasses));
                sb.AppendLine("}");
            }
        }

        private static void EmitPolymorphicDispatcher(
            StringBuilder sb,
            string ifaceName,
            string returnType,
            string methodName,
            int arity,
            List<JavaClassInfo> implementors,
            Dictionary<string, JavaClassInfo> allClasses)
        {
            var argNames = Enumerable.Range(0, arity).Select(i => "arg" + i).ToList();
            string paramList = string.Join(", ", new[] { "Map<String, Object> __self" }.Concat(argNames.Select(a => "Object " + a)));
            string callArgs = string.Join(", ", new[] { "__self" }.Concat(argNames));

            sb.AppendLine(returnType + " __jf_dispatch_" + ifaceName + "_" + methodName + "(" + paramList + ") {");
            sb.AppendLine("    String __cls = (String) __self.get(\"__class\");");
            foreach (var impl in implementors)
            {
                string owner = FindMethodOwnerInHierarchy(impl, methodName, arity, allClasses) ?? impl.Name;
                sb.AppendLine("    if (__cls.equals(\"" + impl.Name + "\")) {");
                sb.AppendLine("        " + (returnType == "void" ? "" : "return ") + "__jf_" + owner + "_" + methodName + "(" + callArgs + ");");
                if (returnType == "void") sb.AppendLine("        return;");
                sb.AppendLine("    }");
            }
            if (returnType != "void")
                sb.AppendLine("    return " + DefaultValue(returnType) + ";");
            sb.AppendLine("}");
        }

        private static string RewriteSelfAccess(string body, JavaClassInfo cls, List<JavaClassInfo> chain, Dictionary<string, JavaClassInfo> allClasses)
        {
            if (string.IsNullOrWhiteSpace(body)) return "";
            string res = body;

            // Rewrite `super(args);` -> `__jf_init_SuperClass(__self, args);`
            if (!string.IsNullOrEmpty(cls.SuperClass) && allClasses.ContainsKey(cls.SuperClass))
            {
                res = Regex.Replace(res, @"\bsuper\s*\(\s*\)\s*;", "__jf_init_" + cls.SuperClass + "(__self);");
                res = Regex.Replace(res, @"\bsuper\s*\(([^)]+)\)\s*;", "__jf_init_" + cls.SuperClass + "(__self, $1);");
            }
            else
            {
                res = Regex.Replace(res, @"\bsuper\s*\([^)]*\)\s*;", "// super() chained");
            }

            // Rewrite `this.method(args)` -> `__jf_Owner_method(__self, args)`
            foreach (var m in CollectHierarchyMethods(cls, allClasses))
            {
                if (m.IsStatic) continue;
                res = RewriteInstanceCall(res, "this", m.Name, "__jf_" + m.Owner + "_" + m.Name)
                    .Replace("__jf_" + m.Owner + "_" + m.Name + "(this", "__jf_" + m.Owner + "_" + m.Name + "(__self");
            }

            // Rewrite `this.field = expr;` -> `__self.put("field", expr);`
            res = Regex.Replace(res, @"\bthis\.([A-Za-z_]\w*)\s*=\s*([^;]+);", "__self.put(\"$1\", $2);");
            // Rewrite `this.field` reads -> `__self.get("field")`
            res = Regex.Replace(res, @"\bthis\.([A-Za-z_]\w*)(?!\s*\()", "__self.get(\"$1\")");
            return res;
        }

        private static void ParseClassMembers(JavaClassInfo cls, string body)
        {
            var memberRegex = new Regex(
                @"(?:public|private|protected|static|final|\s)+([A-Za-z_][\w<>\[\]]*)\s*(?:([A-Za-z_]\w*)\s*)?\(([^)]*)\)\s*\{",
                RegexOptions.Compiled);

            int pos = 0;
            foreach (Match m in memberRegex.Matches(body))
            {
                if (m.Index < pos) continue;
                int open = m.Index + m.Length - 1;
                int close = FindMatchingBrace(body, open);
                if (close < 0) continue;

                string memberBody = body.Substring(open + 1, close - open - 1);
                string firstIdent = m.Groups[1].Value.Trim();
                string secondIdent = m.Groups[2].Success ? m.Groups[2].Value.Trim() : "";
                var parms = ParseParams(m.Groups[3].Value);

                if (string.IsNullOrEmpty(secondIdent) && firstIdent == cls.Name)
                {
                    cls.Constructors.Add((parms, memberBody));
                }
                else if (!string.IsNullOrEmpty(secondIdent))
                {
                    bool isStatic = m.Value.Contains("static ");
                    cls.Methods.Add((firstIdent, secondIdent, parms, memberBody, isStatic));
                }
                pos = close + 1;
            }

            var fieldRegex = new Regex(
                @"(?:public|private|protected)\s+(?:final\s+)?([A-Za-z_][\w<>\[\]]*)\s+([A-Za-z_]\w*)(?:\s*=\s*([^;]+))?\s*;",
                RegexOptions.Compiled);
            foreach (Match fm in fieldRegex.Matches(body))
            {
                cls.Fields.Add((fm.Groups[1].Value.Trim(), fm.Groups[2].Value.Trim(), fm.Groups[3].Success ? fm.Groups[3].Value.Trim() : ""));
            }
        }

        private static List<(string Type, string Name)> ParseParams(string raw)
        {
            var list = new List<(string, string)>();
            if (string.IsNullOrWhiteSpace(raw)) return list;
            foreach (var part in raw.Split(','))
            {
                var tokens = part.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length >= 2)
                    list.Add((tokens[tokens.Length - 2], tokens[tokens.Length - 1]));
            }
            return list;
        }

        private static int FindMatchingBrace(string s, int openIndex)
        {
            int depth = 0;
            bool inStr = false;
            for (int i = openIndex; i < s.Length; i++)
            {
                if (s[i] == '"' && (i == 0 || s[i - 1] != '\\')) inStr = !inStr;
                if (inStr) continue;
                if (s[i] == '{') depth++;
                else if (s[i] == '}')
                {
                    depth--;
                    if (depth == 0) return i;
                }
            }
            return -1;
        }

        private static List<JavaClassInfo> GetHierarchy(JavaClassInfo cls, Dictionary<string, JavaClassInfo> all)
        {
            var list = new List<JavaClassInfo>();
            var cur = cls;
            var seen = new HashSet<string>();
            while (cur != null && seen.Add(cur.Name))
            {
                list.Insert(0, cur);
                cur = cur.SuperClass != null && all.TryGetValue(cur.SuperClass, out var sup) ? sup : null;
            }
            return list;
        }

        private static List<(string Owner, string Name, bool IsStatic)> CollectHierarchyMethods(JavaClassInfo cls, Dictionary<string, JavaClassInfo> all)
        {
            var map = new Dictionary<string, (string Owner, string Name, bool IsStatic)>(StringComparer.Ordinal);
            foreach (var c in GetHierarchy(cls, all))
            {
                foreach (var m in c.Methods)
                    map[m.Name] = (c.Name, m.Name, m.IsStatic);
            }
            return map.Values.ToList();
        }

        private static string FindMethodOwnerInHierarchy(JavaClassInfo cls, string name, int arity, Dictionary<string, JavaClassInfo> all)
        {
            var chain = GetHierarchy(cls, all);
            for (int i = chain.Count - 1; i >= 0; i--)
                if (chain[i].Methods.Any(m => m.Name == name && m.Params.Count == arity)) return chain[i].Name;
            return null;
        }

        private static bool HasMethodInHierarchy(JavaClassInfo cls, string name, int arity, Dictionary<string, JavaClassInfo> all)
        {
            return FindMethodOwnerInHierarchy(cls, name, arity, all) != null;
        }

        private static bool ImplementsInterface(JavaClassInfo cls, string ifaceName, Dictionary<string, JavaClassInfo> all)
        {
            foreach (var c in GetHierarchy(cls, all))
                if (c.Interfaces.Contains(ifaceName)) return true;
            return false;
        }

        private static string DefaultValue(string type) =>
            type == "int" || type == "double" || type == "float" ? "0" :
            type == "boolean" ? "false" :
            type == "String" ? "\"\"" : "null";
    }
}
