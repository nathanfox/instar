module Instar.Report.Tests.CombineTests

open System.IO
open System.Text.Json.Nodes
open Xunit
open Instar.Report.Model
open Instar.Report.Read
open Instar.Report.Combine
open Instar.Report.Tests.ReadTests

let combined (r: Result<Combined, CombineError>) =
    match r with
    | Ok c -> c
    | Error e -> failwith (CombineError.message e)

let refused (r: Result<Combined, CombineError>) =
    match r with
    | Ok _ -> failwith "expected the reports to be refused"
    | Error e -> e

let seven () = stryker520 |> List.map (readFile >> ok)

let isDetected (s: MutantStatus) =
    s = Killed || s = Timeout || s = RuntimeError

let core = "/work/instar/bench/EdgeCasesCSharp/src/EdgeCases.Core/"

[<Fact>]
let ``the seven 5.2.0 reports combine to 267 mutants: 211 detected, 21 survived, 21 ignored, 13 compile errors, 1 without coverage``
    ()
    =
    let c = combined (combine (seven ()))
    let all = mutants c
    Assert.Equal(267, all.Length)
    Assert.Equal(211, all |> List.filter (fun (_, m) -> isDetected m.Status) |> List.length)
    Assert.Equal(21, (survivors c).Length)
    Assert.Equal(21, all |> List.filter (fun (_, m) -> m.Status = Ignored) |> List.length)
    Assert.Equal(13, all |> List.filter (fun (_, m) -> m.Status = CompileError) |> List.length)
    Assert.Equal(1, all |> List.filter (fun (_, m) -> m.Status = NoCoverage) |> List.length)
    // 258 of them are in more than one report.
    Assert.Equal(258, all |> List.filter (fun (_, m) -> m.From.Length > 1) |> List.length)

[<Fact>]
let ``counts gives every status in the schema's order, 0 included, summing to the mutants`` () =
    let c = combined (combine (seven ()))
    let counts = counts c
    Assert.Equal<MutantStatus list>(MutantStatus.all, counts |> List.map fst)
    Assert.Equal((mutants c).Length, counts |> List.sumBy snd)

    for status, n in counts do
        Assert.Equal(mutants c |> List.filter (fun (_, m) -> m.Status = status) |> List.length, n)

    Assert.Equal(0, counts |> List.find (fst >> (=) Pending) |> snd)

[<Fact>]
let ``no mutant that a test project kills is a survivor, nor one that one kills and another lets survive`` () =
    let c = combined (combine (seven ()))

    for _, m in survivors c do
        Assert.All(m.From, fun (_, i) -> Assert.True(i.Status = Survived || i.Status = NoCoverage))

    // Killed by one test project and not reached by another: detected.
    let killedAndUncovered =
        mutants c
        |> List.filter (fun (_, m) ->
            m.From |> List.exists (fun (_, i) -> isDetected i.Status)
            && m.From |> List.exists (fun (_, i) -> i.Status = NoCoverage))

    Assert.NotEmpty killedAndUncovered
    Assert.All(killedAndUncovered, fun (_, m) -> Assert.True(isDetected m.Status))

    // The two that one test project kills and another lets survive: Init.cs's string and arithmetic mutants.
    let killedAndSurvived =
        mutants c
        |> List.filter (fun (_, m) ->
            m.From |> List.exists (fun (_, i) -> isDetected i.Status)
            && m.From |> List.exists (fun (_, i) -> i.Status = Survived))

    Assert.Equal<(string * int * int) list>(
        [ core + "Init.cs", 11, 61; core + "Init.cs", 18, 22 ],
        killedAndSurvived
        |> List.map (fun (f, m) -> f.Path, m.Key.Start.Line, m.Key.Start.Column)
    )

    Assert.All(killedAndSurvived, fun (_, m) -> Assert.Equal(Killed, m.Status))

[<Fact>]
let ``the oldest release's report combines with the pinned release's like its own`` () =
    let reports =
        seven ()
        |> List.map (fun r ->
            if r.Path.EndsWith "EdgeCases.Tests.MSTest--EdgeCases.Core.json" then
                ok (readFile stryker490)
            else
                r)

    let statuses (c: Combined) =
        mutants c |> List.map (fun (_, m) -> m.Key, m.Status)

    Assert.Equal<(Key * MutantStatus) list>(
        statuses (combined (combine (seven ()))),
        statuses (combined (combine reports))
    )

[<Fact>]
let ``a report alone combines with nothing: the schema 1 fixture keeps its statuses`` () =
    let c = combined (combine [ ok (readFile schema1) ])

    Assert.Equal<MutantStatus list>(
        // In source order: on line 6, `n < 0` sorts before `n >= 0`.
        [ Ignored; Killed; Timeout; Survived; NoCoverage ],
        mutants c |> List.map (fun (_, m) -> m.Status)
    )

let nunit () =
    stryker520
    |> List.find (fun p -> p.EndsWith "EdgeCases.Tests.NUnit--EdgeCases.Core.json")

let xunit () =
    stryker520
    |> List.find (fun p -> p.EndsWith "EdgeCases.Tests.XunitV3--EdgeCases.Core.json")

let arithmetic = core + "Arithmetic.cs"

[<Fact>]
let ``reports whose source differs for a file are refused, naming both`` () =
    let stale =
        ok (
            changed (nunit ()) "stale.json" (fun n ->
                let f = n.["files"].[arithmetic]
                f["source"] <- JsonValue.Create(f["source"].GetValue<string>() + "// changed\n"))
        )

    let e = refused (combine [ ok (readFile (xunit ())); stale ])
    Assert.Equal(DifferentSource(arithmetic, xunit (), "stale.json"), e)
    let message = CombineError.message e
    Assert.Contains(xunit (), message)
    Assert.Contains("stale.json", message)

[<Fact>]
let ``reports where one lacks a mutant of a file the other has are refused, naming both`` () =
    let fewer =
        ok (changed (nunit ()) "fewer.json" (fun n -> (mutantsOf n arithmetic).RemoveAt(0)))

    match refused (combine [ ok (readFile (xunit ())); fewer ]) with
    | DifferentMutants(key, has, lacks) as e ->
        Assert.Equal(arithmetic, key.File)
        Assert.Equal(xunit (), has)
        Assert.Equal("fewer.json", lacks)
        Assert.Contains("Stryker.NET versions or mutator settings", CombineError.message e)
    | e -> failwith (CombineError.message e)

[<Fact>]
let ``CompileError in one report and another status in another is refused, naming both`` () =
    let report = ok (readFile (nunit ()))

    let file, compileError =
        report.Files
        |> Map.toList
        |> List.pick (fun (path, f) ->
            f.Mutants
            |> List.tryFind (fun m -> m.Status = CompileError)
            |> Option.map (fun m -> path, m))

    let built =
        ok (
            changed (nunit ()) "built.json" (fun n ->
                for m in mutantsOf n file do
                    if m["id"].GetValue<string>() = compileError.Id then
                        m["status"] <- JsonValue.Create "Killed")
        )

    match refused (combine [ report; built ]) with
    | MixedStatus(key, first, CompileError, other, Killed) as e ->
        Assert.Equal(Key.ofMutant file compileError, key)
        Assert.Equal(nunit (), first)
        Assert.Equal("built.json", other)
        Assert.Contains("same build or settings", CombineError.message e)
    | e -> failwith (CombineError.message e)

// ---------------------------------------------------------------- the rule, on small reports

let at line column = { Line = line; Column = column }

let inputMutant (id: string) (status: MutantStatus) =
    {
        Id = id
        MutatorName = "Arithmetic"
        Replacement = Some "-"
        Description = None
        Location = { Start = at 2 17; End = at 2 18 }
        Status = status
        StatusReason = None
        Static = None
        CoveredBy = None
        KilledBy = None
        Binding = None
    }

let report (path: string) (mutants: InputMutant list) =
    {
        Path = path
        SchemaVersion = "2"
        ProjectRoot = None
        Files =
            Map
                [
                    "src/Lib.fs",
                    {
                        Language = "fsharp"
                        Source = "module Lib\nlet add a b = a + b\n"
                        Mutants = mutants
                    }
                ]
        TestFiles = Map.empty
    }

/// One mutant with these statuses in as many reports.
let rule (statuses: MutantStatus list) =
    statuses
    |> List.mapi (fun i s -> report $"r{i + 1}.json" [ inputMutant (string (i + 7)) s ])
    |> combine
    |> Result.map (fun c -> (mutants c |> List.exactlyOne |> snd).Status)

[<Fact>]
let ``detected in any report is detected, with the first detecting report's status`` () =
    Assert.Equal(Ok Killed, rule [ Survived; Killed; Timeout ])
    Assert.Equal(Ok Timeout, rule [ NoCoverage; Timeout; Killed ])
    Assert.Equal(Ok RuntimeError, rule [ RuntimeError; Survived ])

[<Fact>]
let ``else survived in any is survived; else Pending in any is Pending; else the status all agree on`` () =
    Assert.Equal(Ok Survived, rule [ NoCoverage; Survived ])
    Assert.Equal(Ok Survived, rule [ Pending; Survived ])
    Assert.Equal(Ok Pending, rule [ NoCoverage; Pending ])
    Assert.Equal(Ok NoCoverage, rule [ NoCoverage; NoCoverage ])
    Assert.Equal(Ok CompileError, rule [ CompileError; CompileError ])
    Assert.Equal(Ok Ignored, rule [ Ignored; Ignored ])

[<Fact>]
let ``Ignored or CompileError mixed with any other status is refused`` () =
    for statuses in
        [
            [ Ignored; NoCoverage ]
            [ Survived; CompileError ]
            [ CompileError; Ignored ]
        ] do
        Assert.True(
            match rule statuses with
            | Error(MixedStatus _) -> true
            | _ -> false
        )

[<Fact>]
let ``Instar's own reports, split by test project, combine by the files' relative paths`` () =
    let one = report "a/mutation-report.json" [ inputMutant "1" NoCoverage ]
    let two = report "b/mutation-report.json" [ inputMutant "1" Killed ]
    let c = combined (combine [ one; two ])
    let f, m = mutants c |> List.exactlyOne
    Assert.Equal("src/Lib.fs", f.Path)
    Assert.Equal(Killed, m.Status)

    Assert.Equal<string list>(
        [ "a/mutation-report.json"; "b/mutation-report.json" ],
        m.From |> List.map (fun (r, _) -> r.Path)
    )

[<Fact>]
let ``a report with two mutants on one key is refused`` () =
    let twice = report "twice.json" [ inputMutant "1" Survived; inputMutant "2" Killed ]

    Assert.True(
        match combine [ twice ] with
        | Error(DuplicateKey(_, "twice.json")) -> true
        | _ -> false
    )

[<Fact>]
let ``files only one report has are kept as that report has them`` () =
    let one = report "one.json" [ inputMutant "1" Survived ]

    let other =
        { report "other.json" [] with
            Files =
                Map
                    [
                        "src/Other.fs",
                        {
                            Language = "fsharp"
                            Source = "module Other\n"
                            Mutants = [ inputMutant "5" Killed ]
                        }
                    ]
        }

    let c = combined (combine [ one; other ])
    Assert.Equal<string list>([ "src/Lib.fs"; "src/Other.fs" ], c.Files |> List.map (fun f -> f.Path))
    Assert.Equal<MutantStatus list>([ Survived; Killed ], mutants c |> List.map (fun (_, m) -> m.Status))
