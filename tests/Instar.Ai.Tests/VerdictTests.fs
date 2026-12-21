module Instar.Ai.Tests.VerdictTests

open System.Text.Json
open Xunit
open Instar.Ai
open Instar.Ai.Verdict

let private parseText (json: string) =
    use document = JsonDocument.Parse json
    Verdict.parse document.RootElement

[<Fact>]
let ``an answer in the schema is read`` () =
    match
        parseText
            """{"verdict":"not_equivalent","confidence":0.97,"distinguishing_input":"clamp 5 3 5","reason":"lo > hi"}"""
    with
    | Ok j ->
        Assert.Equal(NotEquivalent, j.Verdict)
        Assert.Equal(0.97, j.Confidence)
        Assert.Equal("clamp 5 3 5", j.DistinguishingInput)
        Assert.Equal("lo > hi", j.Reason)
    | Error e -> failwith e

    match parseText """{"reason":"","distinguishing_input":"","confidence":0,"verdict":"equivalent"}""" with
    | Ok j ->
        Assert.Equal(Equivalent, j.Verdict)
        Assert.Equal(0.0, j.Confidence)
    | Error e -> failwith e

[<Theory>]
[<InlineData("""[]""", "not an object")>]
[<InlineData("""{"verdict":"maybe","confidence":0.5,"distinguishing_input":"","reason":""}""", "maybe")>]
[<InlineData("""{"verdict":"Equivalent","confidence":0.5,"distinguishing_input":"","reason":""}""", "Equivalent")>]
[<InlineData("""{"verdict":"equivalent","confidence":1.5,"distinguishing_input":"","reason":""}""", "1.5")>]
[<InlineData("""{"verdict":"equivalent","confidence":-0.1,"distinguishing_input":"","reason":""}""", "-0.1")>]
[<InlineData("""{"verdict":"equivalent","confidence":"high","distinguishing_input":"","reason":""}""", "confidence")>]
[<InlineData("""{"verdict":"equivalent","confidence":0.5,"distinguishing_input":"","reason":null}""", "reason")>]
[<InlineData("""{"verdict":"equivalent","confidence":0.5,"distinguishing_input":""}""", "lacks reason")>]
[<InlineData("""{"verdict":"equivalent","confidence":0.5,"distinguishing_input":"","reason":"","note":""}""", "note")>]
[<InlineData("""{"verdict":"equivalent","verdict":"equivalent","confidence":0.5,"distinguishing_input":"","reason":""}""",
             "repeats")>]
let ``anything else isn't a verdict, and the error says why`` (json: string, says: string) =
    match parseText json with
    | Ok j -> failwith $"read as {j}"
    | Error e -> Assert.Contains(says, e)

[<Fact>]
let ``the schema is PoC 4's and names the verdict's two values`` () =
    use document = JsonDocument.Parse Verdict.schema
    let root = document.RootElement
    Assert.False(root.GetProperty("additionalProperties").GetBoolean())

    Assert.Equal<string list>(
        [ "verdict"; "confidence"; "distinguishing_input"; "reason" ],
        [ for r in root.GetProperty("required").EnumerateArray() -> r.GetString() ]
    )

    Assert.Equal<string list>(
        [ Verdict.name Equivalent; Verdict.name NotEquivalent ],
        [
            for v in root.GetProperty("properties").GetProperty("verdict").GetProperty("enum").EnumerateArray() ->
                v.GetString()
        ]
    )

[<Fact>]
let ``the system prompt names the language and is versioned`` () =
    Assert.StartsWith(
        "You review mutation-testing results for an F# code base.",
        SystemPrompt.forLanguage SystemPrompt.FSharp
    )

    Assert.StartsWith(
        "You review mutation-testing results for a C# code base.",
        SystemPrompt.forLanguage SystemPrompt.CSharp
    )

    Assert.EndsWith("Answer only through the structured output.", SystemPrompt.forLanguage SystemPrompt.CSharp)
    Assert.Equal(1, SystemPrompt.version)
