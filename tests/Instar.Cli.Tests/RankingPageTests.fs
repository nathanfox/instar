/// docs/ranking-json.md against the `ranking.json` that a ranking writes, so that no field is missing from the page or
/// only there (M5 decision D6).
module Instar.Cli.Tests.RankingPageTests

open System.IO
open System.Reflection
open System.Text.Json
open System.Text.RegularExpressions
open Xunit
open Instar.Cli
open Instar.Cli.Tests.RankTests

/// The page's tables by heading, and the objects that each one's fields are in.
let private tables =
    [
        "The ranking", [ "" ]
        "Each survivor", [ "order[]."; "notRanked[]." ]
        "Ranked survivors", [ "order[]." ]
        "Survivors not ranked", [ "notRanked[]." ]
        "Untested mutants", [ "untested[]." ]
    ]

let private page =
    lazy
        (use stream =
            Assembly.GetExecutingAssembly().GetManifestResourceStream "ranking-json.md"

         use reader = new StreamReader(stream)
         reader.ReadToEnd().ReplaceLineEndings "\n")

/// The page's fields, each with its full path and the types it gives.
let private documented =
    lazy
        ([
            for heading, prefixes in tables do
                let section =
                    Regex.Match(
                        page.Value,
                        $@"^## {heading}\n(.*?)(?=^## |\z)",
                        RegexOptions.Multiline ||| RegexOptions.Singleline
                    )

                Assert.True(section.Success, $"the page has no heading {heading}")

                for row in Regex.Matches(section.Value, @"^\| `([^`]+)` \| ([^|]+) \|", RegexOptions.Multiline) do
                    for prefix in prefixes do
                        prefix + row.Groups[1].Value, row.Groups[2].Value
        ])

/// A value's fields: the path of each, and its type as the page says it.
let rec private fields (path: string) (value: JsonElement) : (string * string) list =
    let inside =
        match value.ValueKind with
        // Its fields are the statuses' names.
        | JsonValueKind.Object when path <> "statuses" ->
            let prefix = if path = "" then "" else path + "."

            value.EnumerateObject()
            |> Seq.collect (fun p -> fields (prefix + p.Name) p.Value)
            |> List.ofSeq
        | JsonValueKind.Array -> value.EnumerateArray() |> Seq.collect (fields (path + "[]")) |> List.ofSeq
        | _ -> []

    let kind =
        match value.ValueKind with
        | JsonValueKind.Object -> "object"
        | JsonValueKind.Array -> "list"
        | JsonValueKind.String -> "text"
        | JsonValueKind.Number -> "number"
        | JsonValueKind.Null -> "null"
        | _ -> "true or false"

    (path, kind) :: inside

/// What two rankings write that between them have every field: a survivor ranked, one whose call fails, one from the
/// cache, and a mutant without coverage.
let private written =
    lazy
        (let mutable found = []

         let isFailing (input: string) =
             Regex.Match(input, @"changes lines? (\d+)").Groups[1].Value = "6"

         let scene =
             { scene with
                 Reply =
                     fun arguments input ->
                         if isFailing input then
                             Error "no answer"
                         else
                             scene.Reply arguments input
             }

         withTempDir "instar-page-" (fun outputs ->
             let report = Path.Combine(outputs, "report.json")
             let text = File.ReadAllText tinyReport
             // One of its killed mutants becomes one that no test reaches.
             File.WriteAllText(
                 report,
                 Regex(@"""status"":\s*""Killed""").Replace(text, "\"status\": \"NoCoverage\"", 1)
             )

             for _ in 1..2 do
                 instar scene [ "rank"; report; "--consent"; "--output"; outputs ] |> ignore

             found <-
                 Directory.GetFiles(Path.Combine(outputs, "rank"), "ranking.json", SearchOption.AllDirectories)
                 |> Seq.collect (fun f -> fields "" (JsonDocument.Parse(File.ReadAllText f).RootElement))
                 |> Seq.distinct
                 |> List.ofSeq)

         found)

/// The page gives the objects and lists by their fields, except where it has words of its own for them.
let private isContainer (path: string, kind: string) =
    path = "" || path.EndsWith "[]" || (kind = "object" || kind = "list")

[<Fact>]
let ``the page has every field that a ranking writes, and no others`` () =
    let onPage = documented.Value |> List.map fst
    Assert.Equal<string list>(List.distinct onPage, onPage)

    let isOnPage (path: string, _) = List.contains path onPage
    // An object's or a list's own fields can be enough.
    let needed =
        written.Value |> List.filter (fun f -> isOnPage f || not (isContainer f))

    Assert.Equal<string list>(needed |> List.map fst |> List.distinct |> List.sort, List.sort onPage)

[<Fact>]
let ``each field has one of the types that the page gives it`` () =
    let types = Map.ofList documented.Value

    for path, kind in written.Value do
        match types.TryFind path with
        | Some onPage ->
            Assert.True(
                onPage.Split " or null" |> Array.contains kind
                || (kind = "null" && onPage.EndsWith " or null"),
                $"{path} is {kind}, and the page says {onPage}"
            )
        | None -> ()
