module Instar.Config.Tests.ConfigFileTests

open Xunit
open Instar.Config.ConfigFile

let mutators = set [ "Arithmetic"; "String"; "Option" ]

let private parseOk text =
    match parse "instar.json" mutators text with
    | Ok s -> s
    | Error errors -> failwith $"unexpected errors: %A{errors}"

let private errorsOf text =
    match parse "instar.json" mutators text with
    | Error errors -> errors |> List.map string
    | Ok _ -> failwith "expected errors"

[<Fact>]
let ``a complete file is read`` () =
    let s =
        parseOk
            """{
  "$schema": "./instar.schema.json",
  "mutate": [ "src/**/*.fsproj" ],
  "tests": [ "tests/Unit/Unit.fsproj" ],
  "targetFramework": "net10.0",
  "configuration": "Release",
  "mutators": { "String": false, "Option": true },
  "thresholds": { "high": 90, "low": 70, "break": 50 },
  "timeouts": { "baselineSeconds": 900, "extraSeconds": 10 },
  "output": "out/instar"
}"""

    Assert.Equal(Some [ "src/**/*.fsproj" ], s.Mutate)
    Assert.Equal(Some [ "tests/Unit/Unit.fsproj" ], s.Tests)
    Assert.Equal(Some "net10.0", s.TargetFramework)
    Assert.Equal(Some "Release", s.Configuration)
    Assert.Equal<Map<string, bool>>(Map [ "String", false; "Option", true ], s.Mutators)

    Assert.Equal(
        {
            High = Some 90
            Low = Some 70
            Break = Some 50
        },
        s.Thresholds
    )

    Assert.Equal(
        {
            BaselineSeconds = Some 900
            ExtraSeconds = Some 10
        },
        s.Timeouts
    )

    Assert.Equal(Some "out/instar", s.Output)

[<Fact>]
let ``an empty object leaves everything to the defaults`` () = Assert.Equal(empty, parseOk "{}")

[<Fact>]
let ``an unknown key is reported where it is, with the key it probably meant`` () =
    Assert.Equal<string list>(
        [ "instar.json(3,3): unknown key \"test\". Did you mean \"tests\"?" ],
        errorsOf "{\n  \"mutate\": [],\n  \"test\": []\n}"
    )

[<Fact>]
let ``an unknown key with no close match lists the known keys`` () =
    let error = errorsOf "{ \"colour\": 1 }" |> List.exactlyOne
    Assert.StartsWith("instar.json(1,3): unknown key \"colour\". Known: $schema, mutate, exclude, tests", error)

[<Fact>]
let ``unknown nested keys and mutators are reported with their full names`` () =
    let errors =
        errorsOf "{ \"thresholds\": { \"hihg\": 1 }, \"mutators\": { \"Strings\": false } }"

    Assert.Contains("instar.json(1,19): unknown key \"thresholds.hihg\". Did you mean \"thresholds.high\"?", errors)
    Assert.Contains("instar.json(1,46): unknown mutator \"Strings\". Did you mean \"String\"?", errors)

[<Fact>]
let ``wrong types and out-of-range values are reported at the value`` () =
    let errors =
        errorsOf
            "{\n  \"mutate\": \"src\",\n  \"tests\": [ 1 ],\n  \"thresholds\": { \"high\": 101, \"low\": 6.5 },\n  \"mutators\": { \"String\": \"no\" },\n  \"output\": \"\"\n}"

    Assert.Equal<string list>(
        [
            "instar.json(2,13): \"mutate\" must be an array of strings, not a string"
            "instar.json(3,14): each item of \"tests\" must be a string, not a number"
            "instar.json(4,27): \"thresholds.high\" must be a whole number from 0 to 100"
            "instar.json(4,39): \"thresholds.low\" must be a whole number from 0 to 100"
            "instar.json(5,27): \"mutators.String\" must be true or false, not a string"
            "instar.json(6,13): \"output\" must not be empty"
        ],
        errors
    )

[<Fact>]
let ``duplicate keys are reported along with every other problem`` () =
    Assert.Equal<string list>(
        [
            "instar.json(3,3): the key \"output\" appears twice"
            "instar.json(4,3): unknown key \"test\". Did you mean \"tests\"?"
        ],
        errorsOf "{\n  \"output\": \"a\",\n  \"output\": \"b\",\n  \"test\": []\n}"
    )

[<Fact>]
let ``the file must be an object`` () =
    Assert.Equal<string list>(
        [ "instar.json(1,1): the configuration must be a JSON object, not an array" ],
        errorsOf "[]"
    )

[<Fact>]
let ``JSON syntax errors carry their position`` () =
    let error = errorsOf "{\n  \"mutate\": [,\n}" |> List.exactlyOne
    Assert.StartsWith("instar.json(2,", error)
    Assert.Contains("invalid JSON", error)

[<Fact>]
let ``the ai object is read`` () =
    let s =
        parseOk
            """{
  "ai": {
    "command": "tools/claude",
    "model": "claude-haiku-5-5",
    "effort": "low",
    "maxCalls": 20,
    "maxCostUsd": 1.25,
    "exclude": [ "src/Secret/**" ]
  }
}"""

    Assert.Equal(
        {
            Command = Some "tools/claude"
            Model = Some "claude-haiku-5-5"
            Effort = Some "low"
            MaxCalls = Some 20
            MaxCostUsd = Some 1.25m
            Exclude = Some [ "src/Secret/**" ]
        },
        s.Ai
    )

[<Theory>]
[<InlineData("consent")>]
[<InlineData("enabled")>]
[<InlineData("optIn")>]
let ``no key in the ai object, or at the top, gives consent`` (key: string) =
    for text in [ $$"""{ "ai": { "{{key}}": true } }"""; $$"""{ "{{key}}": true }""" ] do
        match errorsOf text with
        | [ e ] ->
            Assert.Contains("can't be set", e)
            Assert.Contains("never by a file in the repository", e)
        | other -> failwithf "%A" other

[<Fact>]
let ``the ai object's values are checked`` () =
    let errors =
        errorsOf
            """{ "ai": { "effort": "huge", "maxCalls": 0, "maxCostUsd": 0, "command": "", "model": 5, "exclude": "x", "modle": "m" } }"""

    Assert.Equal(7, errors.Length)
    Assert.Contains(errors, fun e -> e.Contains "ai.effort \"huge\" must be one of low, medium, high, xhigh, max")
    Assert.Contains(errors, fun e -> e.Contains "\"ai.maxCalls\" must be a whole number from 1 to 100000")
    Assert.Contains(errors, fun e -> e.Contains "\"ai.maxCostUsd\" must be a number of US dollars above 0")
    Assert.Contains(errors, fun e -> e.Contains "\"ai.command\" must not be empty")
    Assert.Contains(errors, fun e -> e.Contains "\"ai.model\" must be a string")
    Assert.Contains(errors, fun e -> e.Contains "\"ai.exclude\" must be an array of strings")
    Assert.Contains(errors, fun e -> e.Contains "unknown key \"ai.modle\". Did you mean \"ai.model\"?")
