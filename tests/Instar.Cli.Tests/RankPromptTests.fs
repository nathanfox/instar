/// D4's prompt (M4 T5): what a survivor's prompt holds, its limits, the test excerpts for F# and C#, `ai.exclude`
/// on test files, and how files are named.
module Instar.Cli.Tests.RankPromptTests

open System
open System.IO
open Xunit
open Instar.Ai
open Instar.Report.Model
open Instar.Report.Read
open Instar.Report.Combine
open Instar.Cli
open Instar.Cli.RankPrompt

let private at line column = { Line = line; Column = column }

let private mutant (id: string) (line: int) (column: int) (length: int) (replacement: string) (tests: string list) =
    {
        Id = id
        MutatorName = "Comparison"
        Replacement = Some replacement
        Description = None
        Location =
            {
                Start = at line column
                End = at line (column + length)
            }
        Status = Survived
        StatusReason = Some "2 tests, 0 failed"
        Static = None
        CoveredBy = Some tests
        KilledBy = None
        Binding = Some "clamp"
    }

let private report (root: string option) (files: (string * InputFile) list) (testFiles: (string * InputTestFile) list) =
    {
        Path = "report.json"
        SchemaVersion = "2"
        ProjectRoot = root
        Files = Map.ofList files
        TestFiles = Map.ofList testFiles
    }

let private test (id: string) (name: string) =
    {
        Id = id
        Name = name
        Start = None
        End = None
    }

/// The prompt for the report's first survivor, with the repository at `repository`.
let private promptOf (repository: string) (maySend: string -> bool) (r: InputReport) =
    let combined =
        combine [ r ] |> Result.defaultWith (fun e -> failwith (CombineError.message e))

    let s = survivors repository combined |> List.head
    builder (naming repository combined) maySend s

let private ok (r: Result<Prompt, string>) =
    r |> Result.defaultWith (fun e -> failwith $"no prompt: {e}")

let private librarySource =
    "module Lib\n\nlet clamp lo hi n =\n    if n < lo then lo\n    elif n > hi then hi\n    else n\n"

/// A repository with an F# test project whose tests name `clamp`, and its report.
let private fsharpRepository (dir: string) (testNames: string list) =
    let project = Path.Combine(dir, "tests", "Lib.Tests")
    Directory.CreateDirectory project |> ignore

    File.WriteAllText(
        Path.Combine(project, "Lib.Tests.fsproj"),
        """<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><Compile Include="Tests.fs" /></ItemGroup></Project>"""
    )

    File.WriteAllText(
        Path.Combine(project, "Tests.fs"),
        String.concat
            "\n"
            [
                "module Lib.Tests"
                ""
                "open Xunit"
                ""
                "[<Fact>]"
                "let ``clamp keeps a value within the bounds`` () = Assert.Equal(5, Lib.clamp 0 10 5)"
                ""
                "[<Fact>]"
                "let ``clamp raises a value below the bounds`` () = Assert.Equal(0, Lib.clamp 0 10 -3)"
                ""
                "// Far below the tests, a mention of the binding only."
                yield! List.replicate 20 ""
                "let helper () = clamp"
                ""
            ]
    )

    report
        (Some dir)
        [
            "src/Lib.fs",
            {
                Language = "fsharp"
                Source = librarySource
                Mutants = [ mutant "1" 4 10 1 "<=" [ for i in 1 .. testNames.Length -> string i ] ]
            }
        ]
        [
            "tests/Lib.Tests/Lib.Tests.fsproj",
            {
                Source = None
                Tests = testNames |> List.mapi (fun i n -> test (string (i + 1)) n)
            }
        ]

let private twoTests =
    [
        "Lib.Tests.clamp keeps a value within the bounds"
        "Lib.Tests.clamp raises a value below the bounds"
    ]

[<Fact>]
let ``an F# prompt has the file whole, the change, how it ran, the tests' names and their excerpts, and lists the files``
    ()
    =
    RankTests.withTempDir "instar-prompt-" (fun dir ->
        let p = fsharpRepository dir twoTests |> promptOf dir (fun _ -> true) |> ok

        Assert.Equal(SystemPrompt.forLanguage SystemPrompt.FSharp, p.SystemPrompt)

        Assert.StartsWith(
            "Source file `src/Lib.fs` (with line numbers):\n\n```fsharp\n   1  module Lib\n   2  \n   3  let clamp lo hi n =\n   4      if n < lo then lo\n",
            p.Text
        )

        Assert.Contains(
            "The mutant (Comparison) changes line 4:\n\n```diff\n- if n < lo then lo\n+ if n <= lo then lo\n```",
            p.Text
        )

        Assert.Contains("How it ran: 2 tests, 0 failed.", p.Text)

        Assert.Contains(
            "Tests that reach this code (2):\n\n- Lib.Tests.clamp keeps a value within the bounds\n- Lib.Tests.clamp raises a value below the bounds\n\nExcerpts of those tests:\n\n```fsharp\n--- tests/Lib.Tests/Tests.fs (excerpt)\n        ...\n",
            p.Text
        )

        Assert.Contains("let ``clamp keeps a value within the bounds`` ()", p.Text)
        Assert.EndsWith("No test failed on this mutant. Is it equivalent to the original, or not_equivalent?", p.Text)

        Assert.Equal<string list>(
            [
                Path.Combine(dir, "src", "Lib.fs")
                Path.Combine(dir, "tests", "Lib.Tests", "Tests.fs")
            ],
            p.Files
        ))

[<Fact>]
let ``F# excerpts: the tests found by name come first, then the binding's mentions`` () =
    RankTests.withTempDir "instar-prompt-" (fun dir ->
        let p = fsharpRepository dir twoTests |> promptOf dir (fun _ -> true) |> ok
        let byName = p.Text.IndexOf "let ``clamp keeps"
        let byBinding = p.Text.IndexOf "let helper () = clamp"
        Assert.True(byName > 0 && byBinding > byName, p.Text))

[<Fact>]
let ``a test file in ai.exclude is left out of the excerpts, and of the files listed`` () =
    RankTests.withTempDir "instar-prompt-" (fun dir ->
        let maySend (file: string) = not (file.EndsWith "Tests.fs")
        let p = fsharpRepository dir twoTests |> promptOf dir maySend |> ok

        Assert.Contains(
            "No excerpt of these tests was found in the test sources (test files in ai.exclude left out).",
            p.Text
        )

        Assert.DoesNotContain("let ``clamp keeps", p.Text)
        Assert.Equal<string list>([ Path.Combine(dir, "src", "Lib.fs") ], p.Files))

[<Fact>]
let ``a survivor whose own file is in ai.exclude gets no prompt`` () =
    RankTests.withTempDir "instar-prompt-" (fun dir ->
        let r =
            fsharpRepository dir twoTests
            |> promptOf dir (fun f -> not (f.EndsWith "Lib.fs"))

        Assert.Equal(Error "its file is in ai.exclude", r))

[<Fact>]
let ``without covering tests, the prompt says so`` () =
    RankTests.withTempDir "instar-prompt-" (fun dir ->
        let p = fsharpRepository dir [] |> promptOf dir (fun _ -> true) |> ok
        Assert.Contains("No test is recorded as reaching this code.", p.Text)
        Assert.Contains("No excerpt of these tests was found in the test sources.", p.Text))

[<Fact>]
let ``a test project not on this machine gives no excerpt, and the prompt says so`` () =
    RankTests.withTempDir "instar-prompt-" (fun dir ->
        let r =
            { fsharpRepository dir twoTests with
                ProjectRoot = Some "/elsewhere/repo"
            }
        // The repository's root is tried too: here it holds no test project.
        let p = promptOf (Path.Combine(dir, "src")) (fun _ -> true) r |> ok
        Assert.Contains("No excerpt of these tests was found in the test sources.", p.Text)
        Assert.Contains("- Lib.Tests.clamp keeps a value within the bounds", p.Text))

[<Fact>]
let ``the first 50 tests' names, with how many there are`` () =
    RankTests.withTempDir "instar-prompt-" (fun dir ->
        let names = [ for i in 1..60 -> $"Lib.Tests.case {i}" ]
        let p = fsharpRepository dir names |> promptOf dir (fun _ -> true) |> ok
        Assert.Contains("Tests that reach this code (60, the first 50 shown):", p.Text)
        Assert.Contains("- Lib.Tests.case 50\n\n", p.Text)
        Assert.DoesNotContain("- Lib.Tests.case 51", p.Text))

let private bigSource (lines: int) =
    String.concat "" [ for i in 1..lines -> $"let value{i:D5} = {i:D20}\n" ]

let private bigReport (source: string) (line: int) =
    report
        (Some "/work/repo")
        [
            "src/Big.fs",
            {
                Language = "fsharp"
                Source = source
                Mutants = [ mutant "1" line 18 20 (String('9', 20)) [] ]
            }
        ]
        []

[<Fact>]
let ``a file over 64 KB is sent as the mutant's lines with 200 lines either side`` () =
    let source = bigSource 3000
    let kb = (Text.Encoding.UTF8.GetByteCount source - 1) / 1024
    let p = bigReport source 1500 |> promptOf "/nowhere" (fun _ -> true) |> ok

    Assert.StartsWith(
        $"Lines 1300 to 1700 of source file `src/Big.fs` ({kb} KB in all), around the mutant, with line numbers:",
        p.Text
    )

    Assert.Contains("\n1300  let value01300", p.Text)
    Assert.Contains("\n1700  let value01700", p.Text)
    Assert.DoesNotContain("value01299", p.Text)
    Assert.DoesNotContain("value01701", p.Text)

[<Fact>]
let ``a file of exactly 64 KB is sent whole, and the window stops at the file's ends`` () =
    // Whole lines without the last line end, then spaces up to 64 KB.
    let lines = (bigSource 1700).TrimEnd('\n')
    let source = lines + String(' ', 65536 - Text.Encoding.UTF8.GetByteCount lines)
    Assert.Equal(65536, Text.Encoding.UTF8.GetByteCount source)
    let whole = bigReport source 10 |> promptOf "/nowhere" (fun _ -> true) |> ok
    Assert.StartsWith("Source file `src/Big.fs` (with line numbers):", whole.Text)

    let over = bigReport (source + " ") 10 |> promptOf "/nowhere" (fun _ -> true) |> ok
    Assert.StartsWith("Lines 1 to 210 of source file", over.Text)

let private csharpLine =
    "    public static int Clamp(int lo, int hi, int n) => n < lo ? lo : n;"

/// A Stryker.NET-style report: absolute paths, a test file with its source and each test's location.
let private csharpReport (tests: int) (testLines: int) =
    let testSource =
        String.concat
            "\n"
            [
                "namespace Lib.Tests;"
                for i in 1..tests do
                    $"    [Fact] public void Case{i:D3}() {{"

                    for _ in 1..testLines do
                        $"        Assert.Equal({i}, Lib.Clamp(0, 10, {i})); // a line of a test that takes some room"

                    "    }"
            ]

    let start i = 2 + (i - 1) * (testLines + 2)

    report
        (Some "/work/repo/src/Lib")
        [
            "/work/repo/src/Lib/Lib.cs",
            {
                Language = "cs"
                Source = $"class Lib {{\n{csharpLine}\n}}\n"
                Mutants =
                    [
                        mutant "1" 2 (csharpLine.IndexOf '<' + 1) 1 "<=" [ for i in 1..tests -> $"t{i}" ]
                    ]
            }
        ]
        [
            "/work/repo/tests/Lib.Tests/LibTests.cs",
            {
                Source = Some testSource
                Tests =
                    [
                        for i in 1..tests ->
                            {
                                Id = $"t{i}"
                                Name = $"Lib.Tests.Case{i:D3}"
                                Start = Some(at (start i) 5)
                                End = Some(at (start i + testLines + 1) 6)
                            }
                    ]
            }
        ]

[<Fact>]
let ``C# excerpts come from the report's test files, at each test's location, named from the folder the reports share``
    ()
    =
    let p = csharpReport 2 1 |> promptOf "/nowhere" (fun _ -> true) |> ok
    Assert.Equal(SystemPrompt.forLanguage SystemPrompt.CSharp, p.SystemPrompt)
    Assert.StartsWith("Source file `src/Lib/Lib.cs` (with line numbers):\n\n```csharp\n", p.Text)

    Assert.Contains(
        "```csharp\n--- tests/Lib.Tests/LibTests.cs (excerpt)\n        ...\n    [Fact] public void Case001() {\n        Assert.Equal(1, Lib.Clamp(0, 10, 1)); // a line of a test that takes some room\n    }\n    [Fact] public void Case002() {",
        p.Text
    )

    // Full paths, as this system makes them (on Windows, with the current drive).
    Assert.Equal<string list>(
        [
            Path.GetFullPath "/work/repo/src/Lib/Lib.cs"
            Path.GetFullPath "/work/repo/tests/Lib.Tests/LibTests.cs"
        ],
        p.Files
    )

[<Fact>]
let ``test excerpts stop at 16 KB, in test order, and say they were cut`` () =
    let p = csharpReport 60 6 |> promptOf "/nowhere" (fun _ -> true) |> ok
    Assert.Contains("Excerpts of those tests (cut at 16 KB):", p.Text)
    let excerpt = p.Text.Substring(p.Text.IndexOf "--- tests/")
    let excerpt = excerpt.Substring(0, excerpt.IndexOf "\n```")
    Assert.InRange(Text.Encoding.UTF8.GetByteCount excerpt, 15 * 1024, 16 * 1024)
    Assert.Contains("Case001()", excerpt)
    Assert.DoesNotContain("Case050()", excerpt)

[<Fact>]
let ``a first test over 16 KB on its own is cut to its first lines that fit, not dropped`` () =
    // Two tests of 300 lines, about 27 KB each.
    let p = csharpReport 2 300 |> promptOf "/nowhere" (fun _ -> true) |> ok
    Assert.Contains("Excerpts of those tests (cut at 16 KB):", p.Text)
    let excerpt = p.Text.Substring(p.Text.IndexOf "--- tests/")
    let excerpt = excerpt.Substring(0, excerpt.IndexOf "\n```")
    Assert.InRange(Text.Encoding.UTF8.GetByteCount excerpt, 15 * 1024, 16 * 1024)
    Assert.Contains("Case001()", excerpt)
    Assert.DoesNotContain("Case002()", excerpt)

[<Fact>]
let ``a C# test file in ai.exclude is left out`` () =
    let p =
        csharpReport 2 1
        |> promptOf "/nowhere" (fun f -> not (f.Contains "Tests"))
        |> ok

    Assert.Contains(
        "No excerpt of these tests was found in the test sources (test files in ai.exclude left out).",
        p.Text
    )

    Assert.Equal<string list>([ Path.GetFullPath "/work/repo/src/Lib/Lib.cs" ], p.Files)

[<Fact>]
let ``files are named from the repository's root first, never by a path holding the user's home`` () =
    let r = csharpReport 1 1

    let combined =
        combine [ r ] |> Result.defaultWith (fun e -> failwith (CombineError.message e))

    Assert.Equal("Lib/Lib.cs", nameOf (naming "/work/repo/src" combined) "/work/repo/src/Lib/Lib.cs" None)
    Assert.Equal("src/Lib/Lib.cs", nameOf (naming "/nowhere" combined) "/work/repo/src/Lib/Lib.cs" None)
    // An Instar report's relative path, when the file isn't under the repository.
    Assert.Equal(
        "src/Tiny/Library.fs",
        nameOf (naming "/nowhere" combined) "/work/tiny/src/Tiny/Library.fs" (Some "src/Tiny/Library.fs")
    )

    // Reports whose only shared folder holds the user's home, or is the root: the file's name alone.
    let home = Environment.GetFolderPath Environment.SpecialFolder.UserProfile

    let spread (a: string) (b: string) =
        combine
            [
                { r with
                    Files = Map.ofList [ a, r.Files |> Map.find "/work/repo/src/Lib/Lib.cs" ]
                    TestFiles = Map.empty
                }
                { r with
                    Path = "other.json"
                    Files = Map.ofList [ b, r.Files |> Map.find "/work/repo/src/Lib/Lib.cs" ]
                    TestFiles = Map.empty
                }
            ]
        |> Result.defaultWith (fun e -> failwith (CombineError.message e))

    let underHome =
        spread (Path.Combine(home, "a", "Lib.cs")) (Path.Combine(home, "b", "Lib.cs"))

    Assert.Equal("Lib.cs", nameOf (naming "/nowhere" underHome) (Path.Combine(home, "a", "Lib.cs")) None)
    let atRoot = spread "/one/a/Lib.cs" "/two/b/Lib.cs"
    Assert.Equal("Lib.cs", nameOf (naming "/nowhere" atRoot) "/one/a/Lib.cs" None)

[<Fact>]
let ``the Stryker.NET fixtures' prompts name the C# files from the benchmark's root, with the tests' excerpts`` () =
    let reports =
        RankTests.strykerReports
        |> List.map (fun p -> readFile p |> Result.defaultWith (fun e -> failwith (ReadError.message e)))

    let combined =
        combine reports
        |> Result.defaultWith (fun e -> failwith (CombineError.message e))

    let all = survivors "/nowhere" combined
    Assert.Equal(21, all.Length)
    let build = builder (naming "/nowhere" combined)

    let async =
        all
        |> List.find (fun s -> s.FullPath.EndsWith "Async.cs" && s.Mutant.Key.Start.Line = 11)
        |> build (fun _ -> true)
        |> ok

    Assert.StartsWith("Source file `src/EdgeCases.Core/Async.cs` (with line numbers):", async.Text)
    Assert.Contains("--- tests/EdgeCases.Tests.NUnit/AsyncTests.cs (excerpt)", async.Text)

    Assert.Contains(
        Path.GetFullPath "/work/instar/bench/EdgeCasesCSharp/tests/EdgeCases.Tests.NUnit/AsyncTests.cs",
        async.Files
    )
    // No prompt names a file by a full path.
    for s in all do
        let p = build (fun _ -> true) s |> ok
        Assert.DoesNotContain("/work/", p.Text)

// ---------------------------------------------------------------- the benchmark's evaluation (D4's internal option)

/// The prompt for the report's first survivor, built by `make`.
let private promptWith (make: Naming -> Builder) (repository: string) (r: InputReport) =
    let combined =
        combine [ r ] |> Result.defaultWith (fun e -> failwith (CombineError.message e))

    let s = survivors repository combined |> List.head
    make (naming repository combined) (fun _ -> true) s

/// The library with a comment line and a marker, as the benchmark's files have them.
let private markedSource =
    "module Lib\n// Keeps n within lo and hi.\nlet clamp lo hi n =\n    if n < lo then lo //@ cmp=survived\n    elif n > hi then hi\n    else n\n"

let private withSource (source: string) (r: InputReport) =
    { r with
        Files = r.Files |> Map.map (fun _ f -> { f with Source = source })
    }

[<Fact>]
let ``stripComments empties comment lines and cuts markers off, keeping every line`` () =
    let ls =
        [|
            "let a = 1"
            "  // a comment"
            "let b = 2 //@ x=survived"
            "let c = \"//\" // kept: not a comment line"
        |]

    Assert.Equal<string array>(
        [| "let a = 1"; ""; "let b = 2"; "let c = \"//\" // kept: not a comment line" |],
        stripComments ls
    )

[<Fact>]
let ``the benchmark's prompt has its comments and markers removed, line numbers kept, and says so`` () =
    RankTests.withTempDir "instar-prompt-" (fun dir ->
        let r = fsharpRepository dir twoTests |> withSource markedSource
        let p = promptWith benchmarkBuilder dir r |> ok

        Assert.StartsWith(
            "Source file `src/Lib.fs` (comments removed, line numbers kept):\n\n```fsharp\n   1  module Lib\n   2  \n   3  let clamp lo hi n =\n   4      if n < lo then lo\n   5  ",
            p.Text
        )

        // The change is taken from the file as it is, then stripped.
        Assert.Contains("```diff\n- if n < lo then lo\n+ if n <= lo then lo\n```", p.Text)
        Assert.Contains("Excerpts of those tests (comments removed):", p.Text)
        Assert.DoesNotContain("Far below the tests", p.Text)
        Assert.DoesNotContain("//", p.Text)

        // Users' comments are kept (D4): the same survivor without the option.
        let kept = promptWith builder dir r |> ok
        Assert.Contains("   2  // Keeps n within lo and hi.", kept.Text)
        Assert.Contains("//@ cmp=survived", kept.Text)
        Assert.Contains("// Far below the tests", kept.Text))

[<Fact>]
let ``a benchmark prompt that still holds a leak word isn't built, and names the word`` () =
    RankTests.withTempDir "instar-prompt-" (fun dir ->
        let leaky =
            librarySource.Replace("let clamp lo hi n =", "let clamp lo hi n = // no gap here\nlet gapless = 0")

        let r = fsharpRepository dir twoTests |> withSource leaky

        match promptWith benchmarkBuilder dir r with
        | Ok _ -> failwith "expected the leak check to refuse the prompt"
        | Error e -> Assert.Equal("the benchmark's text contains 'gap' (PoC 4's leak check)", e)

        // The option alone runs the check.
        promptWith builder dir r |> ok |> ignore

        // Anything the prompt carries but its closing question: here, how the mutant ran.
        let ran =
            fsharpRepository dir twoTests
            |> fun r ->
                { r with
                    Files =
                        r.Files
                        |> Map.map (fun _ f ->
                            { f with
                                Mutants =
                                    f.Mutants
                                    |> List.map (fun m ->
                                        { m with
                                            StatusReason = Some "it survived"
                                        })
                            })
                }

        match promptWith benchmarkBuilder dir ran with
        | Ok _ -> failwith "expected the leak check to look at how the mutant ran"
        | Error e -> Assert.Equal("the benchmark's text contains 'surviv' (PoC 4's leak check)", e))

[<Fact>]
let ``the C# fixtures' benchmark prompts hold no marker or leak word, and keep every line where it was`` () =
    let reports =
        RankTests.strykerReports
        |> List.map (fun p -> readFile p |> Result.defaultWith (fun e -> failwith (ReadError.message e)))

    let combined =
        combine reports
        |> Result.defaultWith (fun e -> failwith (CombineError.message e))

    let all = survivors "/nowhere" combined
    let stripped = benchmarkBuilder (naming "/nowhere" combined)
    let kept = builder (naming "/nowhere" combined)
    let lineCount (t: string) = t.Split('\n').Length

    let pairs =
        all
        |> List.map (fun s -> ok (stripped (fun _ -> true) s), ok (kept (fun _ -> true) s))

    Assert.Equal(21, pairs.Length)
    // The fixtures' markers would give the answers away.
    Assert.Contains(pairs, fun (_, k) -> k.Text.Contains "//@")

    for b, k in pairs do
        Assert.DoesNotContain("//@", b.Text)

        for word in [ "planted"; "surviv"; "never tested" ] do
            Assert.DoesNotContain(word, b.Text.ToLowerInvariant())

        Assert.Equal(lineCount k.Text, lineCount b.Text)

[<Fact>]
let ``the survivors come in report order: by path, then line`` () =
    let reports =
        RankTests.strykerReports
        |> List.map (fun p -> readFile p |> Result.defaultWith (fun e -> failwith (ReadError.message e)))

    let combined =
        combine reports
        |> Result.defaultWith (fun e -> failwith (CombineError.message e))

    let keys =
        survivors "/nowhere" combined
        |> List.map (fun s -> s.FullPath, s.Mutant.Key.Start.Line, s.Mutant.Key.Start.Column)

    Assert.Equal<(string * int * int) list>(List.sort keys, keys)

// ---------------------------------------------------------------- the expected cost

[<Fact>]
let ``the expected cost comes from the model's rates, and an unknown model has none`` () =
    let sonnet = Rates.forModel "claude-sonnet-5-5" |> Option.get
    Assert.Equal(Some sonnet, Rates.forModel "claude-sonnet-5-5-20261101")
    Assert.Equal(None, Rates.forModel "claude-sonnet-5")
    Assert.Equal(None, Rates.forModel "gpt-9")
    // EdgeCases#8, about 4.7 KB sent: $0.023 reported in T3's smoke call, $0.0174 in the pilot.
    let expected = Rates.expectedCostUsd sonnet 4_900
    Assert.InRange(expected, 0.015m, 0.025m)
