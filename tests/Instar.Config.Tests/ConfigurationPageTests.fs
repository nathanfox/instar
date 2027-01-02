/// docs/configuration.md against instar.schema.json, so that neither drifts from the other (M5 decision D6).
module Instar.Config.Tests.ConfigurationPageTests

open System
open System.IO
open System.Reflection
open System.Text.Json
open System.Text.RegularExpressions
open Xunit
open Instar.Config

let private page =
    lazy
        (use stream =
            Assembly.GetExecutingAssembly().GetManifestResourceStream "configuration.md"

         use reader = new StreamReader(stream)
         reader.ReadToEnd().ReplaceLineEndings "\n")

let private tryProperty (name: string) (element: JsonElement) =
    match element.TryGetProperty name with
    | true, value -> Some value
    | _ -> None

/// The schema's settings by dotted path. An object with properties of its own stands for them.
let rec private settings (prefix: string) (element: JsonElement) : (string * JsonElement) list =
    [
        for p in element.GetProperty("properties").EnumerateObject() do
            match tryProperty "properties" p.Value with
            | Some _ -> yield! settings $"{prefix}{p.Name}." p.Value
            | None -> prefix + p.Name, p.Value
    ]

let private schema =
    lazy
        (use document = JsonDocument.Parse(Schema.text ())
         settings "" (document.RootElement.Clone()))

/// Each `### `setting`` heading's setting, with the text up to the next heading.
let private sections =
    lazy
        (Regex.Matches(
            page.Value,
            @"^### `([^`]+)`\n(.*?)(?=^##|\z)",
            RegexOptions.Multiline ||| RegexOptions.Singleline
         )
         |> Seq.map (fun m -> m.Groups[1].Value, m.Groups[2].Value)
         |> List.ofSeq)

/// The value of a section's `- **Label:** value` line.
let private item (label: string) (section: string) =
    let m = Regex.Match(section, $@"^- \*\*{label}:\*\* (.+)$", RegexOptions.Multiline)
    if m.Success then Some m.Groups[1].Value else None

/// How the page says a setting's type and its limits.
let private typeOf (setting: JsonElement) =
    let limit name =
        tryProperty name setting |> Option.map _.GetRawText()

    match setting.GetProperty("type").GetString(), tryProperty "enum" setting with
    | "string", Some values ->
        let listed =
            values.EnumerateArray()
            |> Seq.map (fun v -> $"`{v.GetRawText()}`")
            |> String.concat ", "

        $"one of {listed}"
    | "string", None -> "text"
    | "array", _ -> "list of paths or globs"
    | "object", _ -> "object with `true` or `false` for each mutator named"
    | "integer", _ -> $"""whole number, {(limit "minimum").Value} to {(limit "maximum").Value}"""
    | "number", _ -> $"""number, above {(limit "exclusiveMinimum").Value} and at most {(limit "maximum").Value}"""
    | other, _ -> failwith $"the page has no words for the type {other}"

[<Fact>]
let ``the page has a section for each setting of the schema, and no others`` () =
    Assert.Equal<string list>(schema.Value |> List.map fst |> List.sort, sections.Value |> List.map fst |> List.sort)

[<Fact>]
let ``each section gives the schema's type and limits`` () =
    let expected = schema.Value |> List.map (fun (key, s) -> key, Some(typeOf s))
    let actual = sections.Value |> List.map (fun (key, s) -> key, item "Type" s)
    Assert.Equal<(string * string option) list>(List.sort expected, List.sort actual)

[<Fact>]
let ``each section gives a default, the schema's where it has one`` () =
    let said = Map.ofList sections.Value

    for key, setting in schema.Value do
        match item "Default" said[key], tryProperty "default" setting with
        | None, _ -> Assert.Fail $"{key} has no default on the page"
        | Some text, Some value -> Assert.Equal($"{key}: `{value.GetRawText()}`", $"{key}: {text}")
        // Words, as the schema's description has them: not a value that the schema doesn't know.
        | Some text, None -> Assert.False(Regex.IsMatch(text, "^`[^`]*`$"), $"{key}: the schema has no default {text}")

[<Fact>]
let ``the page's examples are valid settings`` () =
    let examples =
        Regex.Matches(page.Value, @"^```json\n(.*?)^```$", RegexOptions.Multiline ||| RegexOptions.Singleline)
        |> Seq.map _.Groups[1].Value
        |> List.ofSeq

    Assert.NotEmpty examples

    for example in examples do
        match ConfigFile.parse "configuration.md" (set [ "Numeric"; "String" ]) example with
        | Error errors -> Assert.Fail $"{String.Join(Environment.NewLine, errors)}{Environment.NewLine}{example}"
        | Ok file ->
            match Settings.merge (Path.GetTempPath()) None file Settings.noCommandLineSettings with
            | Ok _ -> ()
            | Error problems ->
                Assert.Fail $"{String.Join(Environment.NewLine, problems)}{Environment.NewLine}{example}"
