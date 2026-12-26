// PoC 3: IL mutation with Mono.Cecil, PDB mapping, and trivial compiler equivalence (TCE) on the CLR.
//
//   IlLab instrument --root <source root> --out <dir> --control <Instar.MutantControl.dll> [--first-id N] <assembly.dll>...
//       Finds mutation sites in compiled (Debug) assemblies, classifies junk, and writes IL-schemata copies:
//       each mutated instruction becomes `ldc id; call MutantControl.On; brfalse ...` with the alternatives inline.
//       Writes <out>/<name>.dll+.pdb, <out>/manifest.json (positions from sequence points), <out>/sites.json.
//   IlLab tce --root <source root> --out <dir> [--first-id N] <assembly.dll>...
//       For every non-generic method with mutants, writes a variant assembly holding the original method plus one
//       clone per mutant (DebuggableAttribute removed so the JIT optimizes), JIT-compiles all of them in one process
//       with DOTNET_JitDisasm, and compares bodies. Also compares IL after a small simplifier. Writes <out>/tce.json.
//   IlLab jit --assembly <variant.dll> --probe <dir> <Type::method>...
//       Helper for tce: loads the variant and calls RuntimeHelpers.PrepareMethod on each method.

using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace Instar.IlLab;

/// <summary>One alternative for a site: a name (classified by compare.fsx) and the IL that replaces the site.</summary>
internal sealed record Alt(string Name, Func<IList<Instruction>, List<Instruction>> Build);

internal sealed class Site
{
    public required MethodDefinition Method;
    public required List<Instruction> Seq; // the original instructions this site replaces
    public required List<Alt> Alts;
    public required string Kind; // op, compare, branch, call, string, option, cond
    public SequencePoint? Point;
    public string? Junk; // why this site is junk, or null
    public int FirstId;
    public string? RelFile;
}

internal static class Program
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] is not ("instrument" or "tce" or "jit" or "dump"))
        {
            Console.Error.WriteLine("usage: IlLab instrument|tce --root <dir> --out <dir> [--control <dll>] [--probe <dir>] <assembly>...\n" +
                                    "       IlLab jit --assembly <dll> --probe <dir> <Type::method>...\n       IlLab dump <assembly> <Type::method>");
            return 2;
        }

        var cmd = args[0];
        string? Opt(string n) => args.SkipWhile(a => a != n).Skip(1).FirstOrDefault();
        string Req(string n) => Opt(n) ?? throw new ArgumentException($"{n} is required");
        string Root() => Path.TrimEndingDirectorySeparator(Path.GetFullPath(Req("--root")));
        Probes.AddRange(args.Select((a, i) => (a, i)).Where(x => x.a == "--probe" && x.i + 1 < args.Length).Select(x => args[x.i + 1]));
        var positional = new List<string>();
        for (var i = 1; i < args.Length; i++)
        {
            if (args[i].StartsWith("--")) { i++; continue; }
            positional.Add(args[i]);
        }

        return cmd switch
        {
            "instrument" => Instrument(Root(), Req("--out"), Req("--control"), int.Parse(Opt("--first-id") ?? "1"), positional),
            "tce" => Tce(Root(), Req("--out"), int.Parse(Opt("--first-id") ?? "1"), positional),
            "jit" => Jit(Req("--assembly"), Req("--probe"), positional),
            "dump" => Dump(positional[0], positional[1]),
            _ => throw new ArgumentException($"unknown command {cmd}"),
        };
    }

    // ------------------------------------------------------------------ loading

    /// <summary>Extra directories for resolving references (a library's bin folder lacks FSharp.Core).</summary>
    private static readonly List<string> Probes = [];

    private static ModuleDefinition Read(string path, bool symbols)
    {
        var resolver = new DefaultAssemblyResolver();
        foreach (var p in Probes) resolver.AddSearchDirectory(Path.GetFullPath(p));
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        resolver.AddSearchDirectory(Path.GetDirectoryName(typeof(object).Assembly.Location)!);
        return ModuleDefinition.ReadModule(path, new ReaderParameters
        {
            AssemblyResolver = resolver,
            ReadSymbols = symbols,
            ReadingMode = ReadingMode.Immediate,
            InMemory = true,
        });
    }

    // ------------------------------------------------------------------ site discovery

    private static readonly Dictionary<string, (string Op, string[] Alts)> Arith = new()
    {
        ["add"] = ("+", ["sub"]), ["sub"] = ("-", ["add"]), ["mul"] = ("*", ["div"]), ["div"] = ("/", ["mul"]), ["rem"] = ("%", ["mul"]),
        ["add.ovf"] = ("+", ["sub.ovf"]), ["sub.ovf"] = ("-", ["add.ovf"]), ["mul.ovf"] = ("*", ["div"]),
        ["add.ovf.un"] = ("+", ["sub.ovf.un"]), ["sub.ovf.un"] = ("-", ["add.ovf.un"]), ["mul.ovf.un"] = ("*", ["div.un"]),
        ["div.un"] = ("/", ["mul"]), ["rem.un"] = ("%", ["mul"]),
        ["and"] = ("&", ["or"]), ["or"] = ("|", ["and"]), ["xor"] = ("^", ["and"]),
        ["shl"] = ("<<", ["shr"]), ["shr"] = (">>", ["shl"]), ["shr.un"] = (">>", ["shl"]),
    };

    private static readonly Dictionary<string, OpCode> OpByName =
        typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => o.Name);

    // Relations: < <= > >= = <>. Each site gets a boundary (strictness flipped) and a negation mutant.
    private static readonly Dictionary<string, string> RelName = new()
    {
        ["<"] = "Less", ["<="] = "LessOrEqual", [">"] = "Greater", [">="] = "GreaterOrEqual", ["="] = "Equality", ["<>"] = "Inequality",
    };

    private static string[] RelAlts(string rel) => rel switch
    {
        "<" => ["<=", ">="], "<=" => ["<", ">"], ">" => [">=", "<="], ">=" => [">", "<"], "=" => ["<>"], "<>" => ["="], _ => [],
    };

    private static string RelMutator(string from, string to) => $"{RelName[from]}To{RelName[to]}";

    /// <summary>IL that leaves the bool `a rel b` on the stack. `un` picks clt.un/cgt.un families (unsigned or
    /// unordered); see the README for the NaN/unsigned approximation.</summary>
    private static List<Instruction> RelValue(string rel, bool un)
    {
        Instruction C(string op) => Instruction.Create(OpByName[op]);
        Instruction Not0() => Instruction.Create(OpCodes.Ldc_I4, 0);
        return rel switch
        {
            "<" => [C(un ? "clt.un" : "clt")],
            ">" => [C(un ? "cgt.un" : "cgt")],
            "<=" => [C(un ? "cgt.un" : "cgt"), Not0(), C("ceq")],
            ">=" => [C(un ? "clt.un" : "clt"), Not0(), C("ceq")],
            "=" => [C("ceq")],
            "<>" => [C("ceq"), Not0(), C("ceq")],
            _ => throw new InvalidOperationException(rel),
        };
    }

    private static readonly Dictionary<string, (string Rel, bool Un)> BranchRel = new()
    {
        ["blt"] = ("<", false), ["ble"] = ("<=", false), ["bgt"] = (">", false), ["bge"] = (">=", false),
        ["blt.un"] = ("<", true), ["ble.un"] = ("<=", true), ["bgt.un"] = (">", true), ["bge.un"] = (">=", true),
        ["beq"] = ("=", false), ["bne.un"] = ("<>", false),
    };

    private static string BranchFor(string rel, bool un) => rel switch
    {
        "<" => un ? "blt.un" : "blt", "<=" => un ? "ble.un" : "ble", ">" => un ? "bgt.un" : "bgt", ">=" => un ? "bge.un" : "bge",
        "=" => "beq", "<>" => "bne.un", _ => throw new InvalidOperationException(rel),
    };

    /// <summary>Method-call swaps, by declaring type and method name. "" means: remove the call (same type in and out).</summary>
    private static readonly Dictionary<string, Dictionary<string, string>> CallSwaps = BuildCallSwaps();

    private static Dictionary<string, Dictionary<string, string>> BuildCallSwaps()
    {
        var t = new Dictionary<string, Dictionary<string, string>>();
        void Pair(string type, string a, string b) { Add(type, a, b); Add(type, b, a); }
        void Add(string type, string a, string b)
        {
            if (!t.TryGetValue(type, out var d)) t[type] = d = new();
            d[a] = b;
        }

        foreach (var m in new[] { "ListModule", "SeqModule", "ArrayModule" })
        {
            var type = "Microsoft.FSharp.Collections." + m;
            foreach (var (a, b) in new[] { ("Min", "Max"), ("MinBy", "MaxBy"), ("Head", "Last"), ("TryHead", "TryLast"), ("Sort", "SortDescending"),
                         ("SortBy", "SortByDescending"), ("Exists", "ForAll"), ("TryFind", "TryFindBack"), ("Find", "FindBack"),
                         ("Take", "Skip"), ("TakeWhile", "SkipWhile") })
                Pair(type, a, b);
            Add(type, "Truncate", "Skip");
            Add(type, "Reverse", "");
            Add(type, "Distinct", "");
        }

        Pair("Microsoft.FSharp.Core.OptionModule", "IsSome", "IsNone");
        const string linq = "System.Linq.Enumerable";
        foreach (var (a, b) in new[] { ("First", "Last"), ("FirstOrDefault", "LastOrDefault"), ("Min", "Max"), ("MinBy", "MaxBy"), ("Any", "All"),
                     ("OrderBy", "OrderByDescending"), ("Order", "OrderDescending"), ("ThenBy", "ThenByDescending"), ("Skip", "Take"), ("SkipWhile", "TakeWhile") })
            Pair(linq, a, b);
        Add(linq, "Reverse", "");
        Add(linq, "Distinct", "");
        Pair("System.Math", "Min", "Max");
        Pair("System.Math", "Floor", "Ceiling");
        Add("System.Math", "Abs", "");
        foreach (var (a, b) in new[] { ("ToUpper", "ToLower"), ("ToUpperInvariant", "ToLowerInvariant"), ("TrimStart", "TrimEnd"),
                     ("StartsWith", "EndsWith"), ("PadLeft", "PadRight"), ("IndexOf", "LastIndexOf") })
            Pair("System.String", a, b);
        Add("System.String", "Trim", "");
        return t;
    }

    private static readonly Dictionary<string, string[]> OperatorSwaps = new()
    {
        ["op_Addition"] = ["op_Subtraction"], ["op_Subtraction"] = ["op_Addition"], ["op_Multiply"] = ["op_Division"],
        ["op_Division"] = ["op_Multiply"], ["op_Modulus"] = ["op_Multiply"],
        ["op_LessThan"] = ["op_LessThanOrEqual", "op_GreaterThanOrEqual"], ["op_LessThanOrEqual"] = ["op_LessThan", "op_GreaterThan"],
        ["op_GreaterThan"] = ["op_GreaterThanOrEqual", "op_LessThanOrEqual"], ["op_GreaterThanOrEqual"] = ["op_GreaterThan", "op_LessThan"],
        ["op_Equality"] = ["op_Inequality"], ["op_Inequality"] = ["op_Equality"],
    };

    private static readonly Dictionary<string, string> OperatorRel = new()
    {
        ["op_LessThan"] = "<", ["op_LessThanOrEqual"] = "<=", ["op_GreaterThan"] = ">", ["op_GreaterThanOrEqual"] = ">=",
        ["op_Equality"] = "=", ["op_Inequality"] = "<>",
    };

    // F# generic comparison on non-primitive types compiles to these intrinsics.
    private static readonly Dictionary<string, string> GenericRel = new()
    {
        ["GenericLessThanIntrinsic"] = "<", ["GenericLessOrEqualIntrinsic"] = "<=", ["GenericGreaterThanIntrinsic"] = ">",
        ["GenericGreaterOrEqualIntrinsic"] = ">=",
    };

    private static string GenericFor(string rel) => GenericRel.First(kv => kv.Value == rel).Key;

    private static bool IsPrefix(Instruction? i) => i is not null && i.OpCode.OpCodeType == OpCodeType.Prefix;

    private static List<Site> Discover(ModuleDefinition module, string root)
    {
        var sites = new List<Site>();
        foreach (var type in module.GetTypes().OrderBy(t => t.FullName, StringComparer.Ordinal))
        foreach (var method in type.Methods.Where(m => m.HasBody).OrderBy(m => m.FullName, StringComparer.Ordinal))
        {
            method.Body.SimplifyMacros();
            var ins = method.Body.Instructions;
            var targets = new HashSet<Instruction>(ins.SelectMany(i => i.Operand switch
            {
                Instruction t => [t], Instruction[] ts => ts, _ => Array.Empty<Instruction>(),
            }));
            foreach (var h in method.Body.ExceptionHandlers)
                foreach (var x in new[] { h.TryStart, h.TryEnd, h.HandlerStart, h.HandlerEnd, h.FilterStart }) if (x is not null) targets.Add(x);

            var found = new List<Site>();
            for (var k = 0; k < ins.Count; k++)
            {
                var i = ins[k];
                if (IsPrefix(i.Previous)) continue; // tail., constrained. etc. must stay glued to their instruction
                var name = i.OpCode.Name;
                Site S(List<Instruction> seq, string kind, List<Alt> alts) => new() { Method = method, Seq = seq, Kind = kind, Alts = alts };

                // ---- comparisons in value form, including the negated three-instruction form (cgt; ldc 0; ceq)
                if (name is "clt" or "cgt" or "clt.un" or "cgt.un" or "ceq")
                {
                    var negated = k + 2 < ins.Count && IsLdc0(ins[k + 1]) && ins[k + 2].OpCode == OpCodes.Ceq
                                  && !targets.Contains(ins[k + 1]) && !targets.Contains(ins[k + 2]);
                    var un = name.EndsWith(".un");
                    // `ldnull; cgt.un` is how compilers write `x != null`: a reference test, which only has an equality
                    // negation (clt.un/cgt.un on references isn't a meaningful relation).
                    var nullTest = name == "cgt.un" && i.Previous?.OpCode == OpCodes.Ldnull;
                    var baseRel = nullTest ? "<>" : name switch { "clt" or "clt.un" => "<", "cgt" or "cgt.un" => ">", _ => "=" };
                    var rel = negated ? Negate(baseRel) : baseRel;
                    var seq = negated ? new List<Instruction> { i, ins[k + 1], ins[k + 2] } : new List<Instruction> { i };
                    found.Add(S(seq, "compare", RelAlts(rel).Select(r => new Alt(RelMutator(rel, r), _ => RelValue(r, un))).ToList()));
                    if (negated) k += 2;
                    continue;
                }

                // ---- comparison branches
                if (BranchRel.TryGetValue(name, out var br))
                {
                    found.Add(S([i], "branch", RelAlts(br.Rel).Select(r => new Alt(RelMutator(br.Rel, r),
                        seq => [Instruction.Create(OpByName[BranchFor(r, br.Un)], (Instruction)seq[0].Operand)])).ToList()));
                    continue;
                }

                // ---- arithmetic and bitwise
                if (Arith.TryGetValue(name, out var ar))
                {
                    var bit = ar.Op is "&" or "|" or "^" or "<<" or ">>";
                    found.Add(S([i], "op", ar.Alts.Select(a => new Alt($"{(bit ? "Bitwise" : "Arithmetic")} {name}->{a}",
                        _ => [Instruction.Create(OpByName[a])])).ToList()));
                    continue;
                }

                // ---- unary minus and bitwise complement: remove them (-x -> x, ~x -> x)
                if (name is "neg" or "not")
                {
                    found.Add(S([i], "op", [new Alt($"{(name == "neg" ? "Arithmetic" : "Bitwise")} unary {name} removed", _ => [])]));
                    continue;
                }

                // ---- conditions: brtrue <-> brfalse
                if (name is "brtrue" or "brfalse")
                {
                    // C# caches lambdas: `ldsfld <>9__0; dup; brtrue` tests the cache, not a source condition. Negating
                    // it only changes whether the delegate is rebuilt, and in a warm process the cache is already set.
                    if (i.Previous?.OpCode == OpCodes.Dup && i.Previous.Previous?.Operand is FieldReference cache
                        && (cache.Name.StartsWith("<>9__") || cache.DeclaringType.Name is "<>c" or "<>O"))
                    {
                        var site = S([i], "cond", [new Alt($"Negate condition ({name})", seq => [])]);
                        site.Junk = "compiler-generated delegate cache";
                        found.Add(site);
                        continue;
                    }

                    var other = name == "brtrue" ? OpCodes.Brfalse : OpCodes.Brtrue;
                    found.Add(S([i], "cond", [new Alt($"Negate condition ({name})", seq => [Instruction.Create(other, (Instruction)seq[0].Operand)])]));
                    continue;
                }

                // ---- string literals
                if (name == "ldstr")
                {
                    var s = (string)i.Operand;
                    var repl = s.Length == 0 ? "Instar was here" : "";
                    found.Add(S([i], "string", [new Alt("String literal", _ => [Instruction.Create(OpCodes.Ldstr, repl)])]));
                    continue;
                }

                if (i.Operand is not MethodReference mr || name is not ("call" or "callvirt")) continue;
                var declaring = mr.DeclaringType.GetElementType().FullName;

                // ---- Some x -> None (null)
                if (declaring == "Microsoft.FSharp.Core.FSharpOption`1" && mr.Name == "Some")
                {
                    found.Add(S([i], "option", [new Alt("SomeToNone", _ => [Instruction.Create(OpCodes.Pop), Instruction.Create(OpCodes.Ldnull)])]));
                    continue;
                }

                // ---- F# generic comparison and equality intrinsics
                if (declaring == "Microsoft.FSharp.Core.LanguagePrimitives/HashCompare" && GenericRel.TryGetValue(mr.Name, out var grel))
                {
                    found.Add(S([i], "call", RelAlts(grel).Select(r => new Alt(RelMutator(grel, r), seq => [SwapCall(seq[0], GenericFor(r))])).ToList()));
                    continue;
                }

                if (declaring == "Microsoft.FSharp.Core.LanguagePrimitives/HashCompare" && mr.Name is "GenericEqualityIntrinsic" or "GenericEqualityERIntrinsic"
                    || declaring == "System.String" && mr.Name == "Equals" && mr.Parameters.Count == 2 && !mr.HasThis)
                {
                    found.Add(S([i], "call", [new Alt("EqualityToInequality", seq => [Clone(seq[0]), Instruction.Create(OpCodes.Ldc_I4, 0), Instruction.Create(OpCodes.Ceq)])]));
                    continue;
                }

                // ---- operator methods (decimal, user types): swap to another operator the type defines
                if (!mr.HasThis && OperatorSwaps.TryGetValue(mr.Name, out var opAlts))
                {
                    var alts = opAlts.Where(a => Defines(mr, a)).Select(a =>
                        new Alt(OperatorRel.ContainsKey(mr.Name) ? RelMutator(OperatorRel[mr.Name], OperatorRel[a]) : $"Arithmetic {mr.Name}->{a}",
                            seq => [SwapCall(seq[0], a)])).ToList();
                    if (alts.Count > 0) found.Add(S([i], "call", alts));
                    continue;
                }

                // ---- library calls
                if (CallSwaps.TryGetValue(declaring, out var swaps) && swaps.TryGetValue(mr.Name, out var to))
                {
                    // compare.fsx classifies by name; the markers call every library-call swap `modulefn`, and a name
                    // containing "string" would read as a string literal, so String methods drop their type name.
                    const string label = "modulefn";
                    var shortType = declaring == "System.String" ? "" : declaring[(declaring.LastIndexOf('.') + 1)..] + ".";
                    if (to == "")
                    {
                        // Removing the call is only type-correct when it returns its own (only) input.
                        var input = mr.HasThis ? mr.DeclaringType : mr.Parameters.Count == 1 ? mr.Parameters[0].ParameterType : null;
                        if (input is not null && mr.Parameters.Count == (mr.HasThis ? 0 : 1) && SameType(input, mr.ReturnType))
                            found.Add(S([i], "call", [new Alt($"{label} {shortType}{mr.Name} removed", _ => [])]));
                    }
                    else if (Defines(mr, to))
                    {
                        found.Add(S([i], "call", [new Alt($"{label} {shortType}{mr.Name}->{to}", seq => [SwapCall(seq[0], to)])]));
                    }
                }
            }

            // Sites whose inner instructions are branch targets can't be replaced as a unit.
            foreach (var s in found)
            {
                if (s.Seq.Skip(1).Any(targets.Contains)) s.Junk = "branch into site";
                sites.Add(s);
            }
        }

        // Map each site to its source line, and classify junk.
        foreach (var s in sites)
        {
            var m = s.Method;
            if (s.Junk is null && m.CustomAttributes.Any(a => a.AttributeType.Name == "CompilerGeneratedAttribute"))
                s.Junk = "compiler-generated method";
            var points = m.DebugInformation.HasSequencePoints ? m.DebugInformation.SequencePoints : null;
            var sp = points?.Where(p => p.Offset <= s.Seq[0].Offset).OrderBy(p => p.Offset).LastOrDefault();
            s.Point = sp;
            if (s.Junk is not null) continue;
            if (sp is null) s.Junk = "no sequence point";
            // The nearest point must be in the same try/handler region: a compiler-generated finally (enumerator
            // disposal) has no point of its own and would otherwise inherit the loop's line.
            else if (!sp.IsHidden && Region(m, sp.Offset) != Region(m, s.Seq[0].Offset)) s.Junk = "point from another region";
            // Code that builds an expression tree (C#) has the lambda's line but isn't the lambda: its strings and
            // branches are parameter names and tree plumbing.
            else if (!sp.IsHidden && SameGroup(m, sp, points!).Any(x => x.Operand is MethodReference em
                         && em.DeclaringType.FullName == "System.Linq.Expressions.Expression")) s.Junk = "expression-tree construction";
            else if (sp.IsHidden) s.Junk = "hidden sequence point";
            else
            {
                var doc = Path.GetFullPath(sp.Document.Url);
                if (!doc.StartsWith(root + Path.DirectorySeparatorChar) || doc.Contains("/obj/")) s.Junk = "outside the source tree";
                else s.RelFile = Path.GetRelativePath(root, doc).Replace('\\', '/');
            }
        }

        return sites;
    }

    /// <summary>The innermost try or handler range containing an IL offset, as "start-end", or "" for none.</summary>
    private static string Region(MethodDefinition m, int offset)
    {
        var ranges = m.Body.ExceptionHandlers.SelectMany(h => new[]
        {
            (Start: h.TryStart.Offset, End: h.TryEnd?.Offset ?? int.MaxValue),
            (Start: (h.FilterStart ?? h.HandlerStart).Offset, End: h.HandlerEnd?.Offset ?? int.MaxValue),
        });
        var hit = ranges.Where(r => r.Start <= offset && offset < r.End).OrderBy(r => r.End - r.Start).FirstOrDefault();
        return hit == default ? "" : $"{hit.Start}-{hit.End}";
    }

    /// <summary>The instructions attributed to one sequence point (up to the next point).</summary>
    private static IEnumerable<Instruction> SameGroup(MethodDefinition m, SequencePoint sp, IList<SequencePoint> points)
    {
        var next = points.Where(p => p.Offset > sp.Offset).Select(p => p.Offset).DefaultIfEmpty(int.MaxValue).Min();
        return m.Body.Instructions.Where(i => i.Offset >= sp.Offset && i.Offset < next);
    }

    private static string Negate(string rel) => rel switch { "<" => ">=", ">" => "<=", "=" => "<>", "<>" => "=", _ => throw new InvalidOperationException(rel) };

    private static bool IsLdc0(Instruction i) => i.OpCode == OpCodes.Ldc_I4 && i.Operand is int v && v == 0;

    private static Instruction Clone(Instruction i)
    {
        var c = Instruction.Create(OpCodes.Nop);
        c.OpCode = i.OpCode;
        c.Operand = i.Operand;
        return c;
    }

    private static bool SameType(TypeReference a, TypeReference b) => Shape(a) == Shape(b);

    /// <summary>
    /// A type's name with generic parameters by position: a call site's reference says `!!0` where the definition
    /// says `T`, so FullName comparison would never match a generic method.
    /// </summary>
    private static string Shape(TypeReference t) => t switch
    {
        GenericParameter gp => (gp.Type == GenericParameterType.Method ? "!!" : "!") + gp.Position,
        GenericInstanceType git => $"{git.ElementType.FullName}<{string.Join(",", git.GenericArguments.Select(Shape))}>",
        ByReferenceType br => Shape(br.ElementType) + "&",
        ArrayType at => Shape(at.ElementType) + "[]",
        _ => t.FullName,
    };

    /// <summary>True when the declaring type defines a method `name` with the same shape as `mr`.</summary>
    private static bool Defines(MethodReference mr, string name)
    {
        try
        {
            var element = mr is GenericInstanceMethod g ? g.ElementMethod : mr;
            var def = element.DeclaringType.Resolve();
            return def is not null && def.Methods.Any(m => m.Name == name && m.Parameters.Count == element.Parameters.Count
                && m.GenericParameters.Count == element.GenericParameters.Count && m.HasThis == element.HasThis
                && m.Parameters.Select(p => Shape(p.ParameterType)).SequenceEqual(element.Parameters.Select(p => Shape(p.ParameterType)))
                && Shape(m.ReturnType) == Shape(element.ReturnType));
        }
        catch (AssemblyResolutionException)
        {
            return false;
        }
    }

    /// <summary>The same call instruction, to a sibling method `name` with the same signature (and generic arguments).</summary>
    private static Instruction SwapCall(Instruction call, string name)
    {
        var mr = (MethodReference)call.Operand;
        var element = mr is GenericInstanceMethod g ? g.ElementMethod : mr;
        var target = new MethodReference(name, element.ReturnType, element.DeclaringType)
        {
            HasThis = element.HasThis, ExplicitThis = element.ExplicitThis, CallingConvention = element.CallingConvention,
        };
        foreach (var gp in element.GenericParameters) target.GenericParameters.Add(new GenericParameter(gp.Name, target));
        foreach (var p in element.Parameters) target.Parameters.Add(new ParameterDefinition(p.Name, p.Attributes, p.ParameterType));
        MethodReference final = target;
        if (mr is GenericInstanceMethod gim)
        {
            var inst = new GenericInstanceMethod(target);
            foreach (var a in gim.GenericArguments) inst.GenericArguments.Add(a);
            final = inst;
        }

        return Instruction.Create(call.OpCode, final);
    }

    // ------------------------------------------------------------------ ids

    private static void AssignIds(List<Site> sites, ref int next)
    {
        foreach (var s in sites.Where(s => s.Junk is null))
        {
            s.FirstId = next;
            next += s.Alts.Count;
        }
    }

    // ------------------------------------------------------------------ instrument

    private static int Instrument(string root, string outDir, string control, int firstId, List<string> assemblies)
    {
        Directory.CreateDirectory(outDir);
        var manifest = new List<object>();
        var siteReport = new List<object>();
        var junk = new Dictionary<string, int>();
        var next = firstId;
        foreach (var path in assemblies)
        {
            var module = Read(path, symbols: true);
            var sites = Discover(module, root);
            AssignIds(sites, ref next);
            foreach (var s in sites.Where(s => s.Junk is not null)) junk[s.Junk!] = junk.GetValueOrDefault(s.Junk!) + s.Alts.Count;

            var controlModule = ModuleDefinition.ReadModule(control);
            var on = module.ImportReference(controlModule.GetType("Instar.MutantControl").Methods.Single(m => m.Name == "On"));

            foreach (var s in sites.Where(s => s.Junk is null))
            {
                ApplySchemata(s, on);
                var sp = s.Point!;
                var source = File.ReadAllLines(Path.Combine(root, s.RelFile!));
                // The sequence point's own text: its span on a single line, or the rest of its first line without any
                // trailing comment (a `//@` marker must never become part of a mutant's text).
                var first = sp.StartLine <= source.Length ? source[sp.StartLine - 1] : "";
                var from = Math.Min(sp.StartColumn, first.Length + 1) - 1;
                var original = sp.EndLine == sp.StartLine
                    ? first[from..Math.Min(Math.Max(from, sp.EndColumn - 1), first.Length)]
                    : first[from..];
                var marker = original.IndexOf("//@", StringComparison.Ordinal);
                if (marker >= 0) original = original[..marker].TrimEnd();
                for (var a = 0; a < s.Alts.Count; a++)
                    manifest.Add(new
                    {
                        id = s.FirstId + a, file = s.RelFile, line = sp.StartLine, column = sp.StartColumn, endLine = sp.EndLine, endColumn = sp.EndColumn,
                        original,
                        // An IL mutant has no source text of its own: an empty replacement tells compare.fsx to classify
                        // it by its mutator name only.
                        replacement = "",
                        mutator = s.Alts[a].Name, site = s.FirstId, assembly = Path.GetFileName(path), method = s.Method.FullName,
                    });
            }

            foreach (var m in module.Types.SelectMany(AllTypes).SelectMany(t => t.Methods).Where(m => m.HasBody)) m.Body.OptimizeMacros();
            module.Write(Path.Combine(outDir, Path.GetFileName(path)), new WriterParameters { WriteSymbols = true });
            siteReport.AddRange(sites.Select(s => new
            {
                assembly = Path.GetFileName(path), method = s.Method.FullName, kind = s.Kind, mutants = s.Alts.Count, junk = s.Junk,
                file = s.RelFile ?? s.Point?.Document.Url, line = s.Point?.StartLine, firstId = s.FirstId,
            }));
        }

        File.WriteAllText(Path.Combine(outDir, "manifest.json"), JsonSerializer.Serialize(manifest, Json));
        File.WriteAllText(Path.Combine(outDir, "sites.json"), JsonSerializer.Serialize(siteReport, Json));
        var total = manifest.Count + junk.Values.Sum();
        Console.WriteLine($"mutants kept: {manifest.Count}; junk: {junk.Values.Sum()} of {total} candidates ({100.0 * junk.Values.Sum() / Math.Max(1, total):F1}%)");
        foreach (var (k, v) in junk.OrderBy(kv => kv.Key)) Console.WriteLine($"  junk: {k,-28} {v}");
        foreach (var g in manifest.GroupBy(m => ((dynamic)m).mutator.Split(' ')[0])) Console.WriteLine($"  kept: {g.Key,-28} {g.Count()}");
        return 0;
    }

    private static IEnumerable<TypeDefinition> AllTypes(TypeDefinition t) => new[] { t }.Concat(t.NestedTypes.SelectMany(AllTypes));

    /// <summary>
    /// Replaces the site in place with: ldc id1; call On; brfalse L2; [alt1]; br END; L2: ldc id2; call On; brfalse ORIG; [alt2]; br END;
    /// ORIG: [original]; END: (the next instruction). The first instruction object is reused (as `ldc id1`), so branches and
    /// sequence points that pointed at the site still do.
    /// </summary>
    private static void ApplySchemata(Site s, MethodReference on)
    {
        var il = s.Method.Body.GetILProcessor();
        var first = s.Seq[0];
        var end = s.Seq[^1].Next ?? throw new InvalidOperationException($"site at the end of {s.Method.FullName}");
        var orig = s.Seq.Select(Clone).ToList();
        foreach (var x in s.Seq.Skip(1)) il.Remove(x);

        // checks[a] loads the id of alternative a; checks[0] is the reused first instruction.
        var checks = Enumerable.Range(0, s.Alts.Count)
            .Select(a => a == 0 ? first : Instruction.Create(OpCodes.Ldc_I4, s.FirstId + a)).ToList();
        var code = new List<Instruction>();
        for (var a = 0; a < s.Alts.Count; a++)
        {
            if (a > 0) code.Add(checks[a]);
            code.Add(Instruction.Create(OpCodes.Call, on));
            code.Add(Instruction.Create(OpCodes.Brfalse, a + 1 < s.Alts.Count ? checks[a + 1] : orig[0]));
            code.AddRange(s.Alts[a].Build(s.Seq)); // an empty alternative (call removed) is fine
            code.Add(Instruction.Create(OpCodes.Br, end));
        }

        code.AddRange(orig);
        first.OpCode = OpCodes.Ldc_I4;
        first.Operand = s.FirstId;
        var at = first;
        foreach (var c in code)
        {
            il.InsertAfter(at, c);
            at = c;
        }
    }

    // ------------------------------------------------------------------ TCE

    private static int Tce(string root, string outDir, int firstId, List<string> assemblies)
    {
        Directory.CreateDirectory(outDir);
        var results = new List<object>();
        var next = firstId;
        foreach (var path in assemblies)
        {
            var module = Read(path, symbols: true);
            var sites = Discover(module, root);
            AssignIds(sites, ref next);
            var live = sites.Where(s => s.Junk is null).ToList();

            // IL level: apply each mutant to a copy of the method's instruction list, simplify, compare.
            var ilKey = new Dictionary<int, string>();
            var ilOrig = new Dictionary<MethodDefinition, string>();
            foreach (var s in live)
            {
                ilOrig.TryAdd(s.Method, IlText(s.Method, null, null));
                for (var a = 0; a < s.Alts.Count; a++) ilKey[s.FirstId + a] = IlText(s.Method, s, s.Alts[a]);
            }

            // JIT level: clones in the same type, compiled in one process.
            var eligible = live.Where(s => !s.Method.HasGenericParameters && !s.Method.DeclaringType.HasGenericParameters
                && !s.Method.IsConstructor && !IsInGenericType(s.Method.DeclaringType)).ToList();
            // Each method is compared through an unmutated base clone, not the original: every compared body then has a
            // unique name (overloads can't collide) and original and mutant are cloned the same way.
            var clones = new Dictionary<int, MethodDefinition>();
            var bases = new Dictionary<MethodDefinition, MethodDefinition>();
            foreach (var s in eligible)
            {
                if (!bases.ContainsKey(s.Method)) bases[s.Method] = CloneMethod(s.Method, $"{s.Method.Name}__instarB{bases.Count}", null, null);
                for (var a = 0; a < s.Alts.Count; a++)
                {
                    var id = s.FirstId + a;
                    clones[id] = CloneMethod(s.Method, $"{s.Method.Name}__instarM{id}", s, s.Alts[a]);
                }
            }

            var debuggable = module.Assembly.CustomAttributes.Where(a => a.AttributeType.Name == "DebuggableAttribute").ToList();
            foreach (var d in debuggable) module.Assembly.CustomAttributes.Remove(d);
            foreach (var m in module.Types.SelectMany(AllTypes).SelectMany(t => t.Methods).Where(m => m.HasBody)) m.Body.OptimizeMacros();
            var variantDir = Directory.CreateDirectory(Path.Combine(outDir, "variants", Path.GetFileNameWithoutExtension(path))).FullName;
            var variant = Path.Combine(variantDir, Path.GetFileName(path));
            module.Write(variant);

            var wanted = bases.Values.Select(Key).Concat(clones.Values.Select(Key)).ToList();
            // Resolve dependencies from --probe (a test bin folder has FSharp.Core); fall back to the library's folder.
            var probe = Probes.Count > 0 ? Path.GetFullPath(Probes[0]) : Path.GetDirectoryName(Path.GetFullPath(path))!;
            var jit = RunJit(variant, probe, wanted, variantDir);

            foreach (var s in live)
            {
                // A mutant that changes a call target (or a constant) must match the original exactly; one that only
                // changes an opcode may be compared with dispatch cells ranked (see RunJit).
                var exact = s.Kind is "call" or "string" or "option";
                string? Body(MethodDefinition md) => jit.TryGetValue(Key(md), out var b) ? (exact ? b.Raw : b.Cells) : null;
                var origJit = bases.TryGetValue(s.Method, out var b0) ? Body(b0) : null;
                for (var a = 0; a < s.Alts.Count; a++)
                {
                    var id = s.FirstId + a;
                    var mutJit = clones.TryGetValue(id, out var c) ? Body(c) : null;
                    var ilEq = ilKey[id] == ilOrig[s.Method];
                    var ilDup = live.Where(o => o.Method == s.Method).SelectMany(o => Enumerable.Range(o.FirstId, o.Alts.Count))
                        .Where(o => o < id && ilKey[o] == ilKey[id]).Cast<int?>().FirstOrDefault();
                    bool? jitEq = origJit is null || mutJit is null ? null : origJit == mutJit;
                    // Duplicates only among mutants of the same method (same original).
                    var siblings = live.Where(o => o.Method == s.Method).SelectMany(o => Enumerable.Range(o.FirstId, o.Alts.Count)).ToHashSet();
                    int? jitDup = mutJit is null ? null : clones.Where(kv => kv.Key < id && siblings.Contains(kv.Key) && Body(kv.Value) == mutJit)
                        .Select(kv => (int?)kv.Key).FirstOrDefault();
                    results.Add(new
                    {
                        id, file = s.RelFile, line = s.Point!.StartLine, mutator = s.Alts[a].Name, method = s.Method.FullName,
                        ilEquivalent = ilEq, ilDuplicateOf = ilDup, jitEquivalent = jitEq, jitDuplicateOf = jitDup,
                        jitNote = clones.ContainsKey(id) ? (origJit is null || mutJit is null ? "no JIT output" : null) : "generic or constructor: not compared",
                    });
                }
            }
        }

        File.WriteAllText(Path.Combine(outDir, "tce.json"), JsonSerializer.Serialize(results, Json));
        dynamic[] r = results.Cast<dynamic>().ToArray();
        Console.WriteLine($"TCE over {r.Length} mutants: IL-equivalent {r.Count(x => x.ilEquivalent)}, IL-duplicate {r.Count(x => x.ilDuplicateOf != null)}, " +
                          $"JIT-compared {r.Count(x => x.jitEquivalent != null)}, JIT-equivalent {r.Count(x => x.jitEquivalent == true)}, JIT-duplicate {r.Count(x => x.jitDuplicateOf != null)}");
        return 0;
    }

    private static bool IsInGenericType(TypeDefinition? t)
    {
        for (; t is not null; t = t.DeclaringType)
            if (t.HasGenericParameters) return true;
        return false;
    }

    private static string Key(MethodDefinition m) => $"{m.DeclaringType.FullName.Replace('/', '+')}::{m.Name}";

    /// <summary>Normalized IL text of a method body, optionally with one mutant applied, after a small simplifier.</summary>
    private static string IlText(MethodDefinition method, Site? site, Alt? alt)
    {
        var body = method.Body.Instructions.ToList();
        var list = new List<(string Op, object? Operand)>();
        var index = new Dictionary<Instruction, int>();
        for (var k = 0; k < body.Count; k++)
        {
            var i = body[k];
            if (site is not null && i == site.Seq[0])
            {
                index[i] = list.Count;
                foreach (var n in alt!.Build(site.Seq)) list.Add((n.OpCode.Name, n.Operand));
                k += site.Seq.Count - 1;
                continue;
            }

            index[i] = list.Count;
            list.Add((i.OpCode.Name, i.Operand));
        }

        // Positions other code can jump to (branch targets, handler boundaries): a pair is only simplified when neither of
        // its instructions is one, or a value arriving from another path would be dropped with it.
        var joins = new HashSet<int>(list.SelectMany(x => x.Operand switch
        {
            Instruction t => new[] { index.GetValueOrDefault(t, -1) },
            Instruction[] ts => ts.Select(t => index.GetValueOrDefault(t, -1)).ToArray(),
            _ => [],
        }));
        foreach (var h in method.Body.ExceptionHandlers)
            foreach (var x in new[] { h.TryStart, h.TryEnd, h.HandlerStart, h.HandlerEnd, h.FilterStart })
                if (x is not null && index.TryGetValue(x, out var xi)) joins.Add(xi);

        // Simplify: drop nops; `ldc 0; add|sub|or|xor|shl|shr` on integers and `ldc 1; mul|div` are identities.
        // Not `+ 0.0` on floats: -0.0 + 0.0 is +0.0.
        var outp = new List<string>();
        for (var k = 0; k < list.Count; k++)
        {
            var (op, operand) = list[k];
            if (op == "nop") continue;
            var pairFree = k + 1 < list.Count && !joins.Contains(k) && !joins.Contains(k + 1);
            if (pairFree && op is "ldc.i4" or "ldc.i8" && IsConst(op, operand, 0) && list[k + 1].Op is "add" or "sub" or "or" or "xor" or "shl" or "shr") { k++; continue; }
            if (pairFree && IsConst(op, operand, 1) && list[k + 1].Op is "mul" or "div") { k++; continue; }
            outp.Add(operand switch
            {
                Instruction t => $"{op} @{(index.TryGetValue(t, out var ti) ? ti : -1)}",
                Instruction[] ts => $"{op} [{string.Join(",", ts.Select(t => index.GetValueOrDefault(t, -1)))}]",
                null => op,
                _ => $"{op} {operand}",
            });
        }

        return string.Join("\n", outp);
    }

    private static bool IsConst(string op, object? operand, int v) =>
        op switch
        {
            "ldc.i4" => operand is int i && i == v,
            "ldc.i8" => operand is long l && l == v,
            "ldc.r8" => operand is double d && d == v,
            "ldc.r4" => operand is float f && f == v,
            _ => false,
        };

    /// <summary>A copy of `m` named `name`, with one mutant applied directly (no switch).</summary>
    private static MethodDefinition CloneMethod(MethodDefinition m, string name, Site? site, Alt? alt)
    {
        // A plain non-virtual method: Final, CheckAccessOnOverride and NewSlot only make sense on virtual ones.
        const Mono.Cecil.MethodAttributes virtualOnly = Mono.Cecil.MethodAttributes.Virtual | Mono.Cecil.MethodAttributes.Final
            | Mono.Cecil.MethodAttributes.CheckAccessOnOverride | Mono.Cecil.MethodAttributes.VtableLayoutMask | Mono.Cecil.MethodAttributes.Abstract;
        var c = new MethodDefinition(name, m.Attributes & ~virtualOnly, m.ReturnType) { ImplAttributes = m.ImplAttributes };
        m.DeclaringType.Methods.Add(c); // before the body is built: ThisParameter needs a declaring type
        foreach (var p in m.Parameters) c.Parameters.Add(new ParameterDefinition(p.Name, p.Attributes, p.ParameterType));
        var b = c.Body;
        b.InitLocals = m.Body.InitLocals;
        foreach (var v in m.Body.Variables) b.Variables.Add(new VariableDefinition(v.VariableType));
        var map = new Dictionary<Instruction, Instruction>();
        foreach (var i in m.Body.Instructions)
        {
            var n = Clone(i);
            map[i] = n;
            b.Instructions.Add(n);
        }

        object? Remap(object? o) => o switch
        {
            Instruction t => map[t],
            Instruction[] ts => ts.Select(t => map[t]).ToArray(),
            VariableDefinition v => b.Variables[v.Index],
            ParameterDefinition p when m.HasThis && p == m.Body.ThisParameter => b.ThisParameter,
            ParameterDefinition p => c.Parameters[p.Index],
            _ => o,
        };

        foreach (var n in b.Instructions) n.Operand = Remap(n.Operand);
        foreach (var h in m.Body.ExceptionHandlers)
            b.ExceptionHandlers.Add(new ExceptionHandler(h.HandlerType)
            {
                CatchType = h.CatchType, TryStart = map.GetValueOrDefault(h.TryStart!), TryEnd = h.TryEnd is null ? null : map[h.TryEnd],
                HandlerStart = map.GetValueOrDefault(h.HandlerStart!), HandlerEnd = h.HandlerEnd is null ? null : map[h.HandlerEnd],
                FilterStart = h.FilterStart is null ? null : map[h.FilterStart],
            });

        if (site is null || alt is null) return c; // a base clone: unmutated

        // Apply the mutant: the first site instruction becomes the first replacement instruction.
        var seq = site.Seq.Select(i => map[i]).ToList();
        var repl = alt.Build(seq);
        var il = b.GetILProcessor();
        foreach (var x in seq.Skip(1)) il.Remove(x);
        if (repl.Count == 0)
        {
            seq[0].OpCode = OpCodes.Nop;
            seq[0].Operand = null;
        }
        else
        {
            seq[0].OpCode = repl[0].OpCode;
            seq[0].Operand = repl[0].Operand;
            var at = seq[0];
            foreach (var r in repl.Skip(1))
            {
                il.InsertAfter(at, r);
                at = r;
            }
        }

        return c;
    }

    /// <summary>
    /// Runs `jit` in a child process with the JIT disassembler on; returns method key -> (raw body, body with
    /// interface-dispatch cells ranked). Labels are normalized in both. On arm64 an interface call loads a per-call-site
    /// cell address into x11; a clone gets its own cells, so raw bodies always differ when a method makes interface
    /// calls. Within a method the JIT allocates cells in IL call order, so replacing each cell by its rank keeps which
    /// call is which. Only mutants that don't change a call target may be compared that way.
    /// </summary>
    private static Dictionary<string, (string Raw, string Cells)> RunJit(string variant, string probe, List<string> methods, string workDir)
    {
        var outFile = Path.Combine(workDir, "jit.txt");
        File.Delete(outFile);
        var self = typeof(Program).Assembly.Location;
        var psi = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        psi.ArgumentList.Add(self);
        psi.ArgumentList.Add("jit");
        psi.ArgumentList.Add("--assembly");
        psi.ArgumentList.Add(variant);
        psi.ArgumentList.Add("--probe");
        psi.ArgumentList.Add(probe);
        foreach (var m in methods) psi.ArgumentList.Add(m);
        psi.Environment["DOTNET_TieredCompilation"] = "0";
        psi.Environment["DOTNET_TieredPGO"] = "0";
        psi.Environment["DOTNET_JitDisasm"] = string.Join(" ", methods.Select(m => m[(m.IndexOf("::") + 2)..]).Distinct());
        psi.Environment["DOTNET_JitStdOutFile"] = outFile;
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        p.WaitForExit();
        File.WriteAllText(Path.Combine(workDir, "jit-run.log"), stdout.Result + stderr.Result);
        if (p.ExitCode != 0) throw new InvalidOperationException($"jit helper exited with {p.ExitCode}; see {Path.Combine(workDir, "jit-run.log")}");

        var result = new Dictionary<string, string>();
        if (!File.Exists(outFile)) return [];
        var header = new Regex(@"^; Assembly listing for method (.+?):([^:(]+)\(");
        string? current = null;
        var body = new StringBuilder();
        void Flush()
        {
            if (current is not null) result[current] = Regex.Replace(body.ToString(), @"G_M\d+_", "G_M_");
            body.Clear();
        }

        foreach (var line in File.ReadLines(outFile))
        {
            var m = header.Match(line);
            if (m.Success)
            {
                Flush();
                current = $"{m.Groups[1].Value}::{m.Groups[2].Value}";
                continue;
            }

            if (line.StartsWith(';') || line.Length == 0) continue;
            body.AppendLine(line);
        }

        Flush();
        var cell = new Regex(@"movz\s+x11, #(\w+)\n\s+movk\s+x11, #(\w+) LSL #16\n\s+movk\s+x11, #(\w+) LSL #32\n(?=\s+ldr\s+xip0, \[x11\])");
        long Num(string v) => v.StartsWith("0x") ? Convert.ToInt64(v[2..], 16) : long.Parse(v);
        string Ranked(string body)
        {
            var cells = cell.Matches(body).Select(m => Num(m.Groups[1].Value) | Num(m.Groups[2].Value) << 16 | Num(m.Groups[3].Value) << 32)
                .Distinct().Order().ToList();
            return cell.Replace(body, m => $"CELL{cells.IndexOf(Num(m.Groups[1].Value) | Num(m.Groups[2].Value) << 16 | Num(m.Groups[3].Value) << 32)}\n");
        }

        // Clones are compared against the original, whose own name must not leak into the body text.
        return result.ToDictionary(kv => kv.Key, kv =>
        {
            var raw = Regex.Replace(kv.Value, @"__instar[BM]\d+", "");
            return (raw, Ranked(raw));
        });
    }

    /// <summary>Prints a method's IL with its sequence-point lines: `dump <assembly> <Type::method>`.</summary>
    private static int Dump(string assembly, string key)
    {
        var module = Read(assembly, symbols: true);
        var type = key[..key.IndexOf("::")].Replace('+', '/');
        var name = key[(key.IndexOf("::") + 2)..];
        foreach (var m in module.GetTypes().Where(t => t.FullName == type).SelectMany(t => t.Methods).Where(m => m.Name == name))
        {
            var points = m.DebugInformation.SequencePoints.ToDictionary(p => p.Offset);
            foreach (var i in m.Body.Instructions)
            {
                if (points.TryGetValue(i.Offset, out var sp)) Console.WriteLine(sp.IsHidden ? "   ; hidden" : $"   ; line {sp.StartLine}");
                Console.WriteLine($"   {i}");
            }
        }

        return 0;
    }

    // ------------------------------------------------------------------ jit helper

    private static int Jit(string assembly, string probe, List<string> methods)
    {
        AssemblyLoadContext.Default.Resolving += (ctx, name) =>
        {
            var p = Path.Combine(probe, name.Name + ".dll");
            return File.Exists(p) ? ctx.LoadFromAssemblyPath(p) : null;
        };
        var asm = Assembly.LoadFrom(assembly);
        foreach (var key in methods)
        {
            var type = key[..key.IndexOf("::")];
            var name = key[(key.IndexOf("::") + 2)..];
            try
            {
                var t = asm.GetType(type, throwOnError: true)!;
                var m = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .Where(x => x.Name == name).ToList();
                foreach (var x in m) RuntimeHelpers.PrepareMethod(x.MethodHandle);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"{key}: {e.GetType().Name}: {e.Message}");
            }
        }

        return 0;
    }
}
