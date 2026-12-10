module Instar.Config.Tests.JsonTests

open Xunit
open Instar.Config.Json

let private at line column = { Line = line; Column = column }

let private parseOk text =
    match parse text with
    | Ok(v, []) -> v
    | Ok(_, duplicates) -> failwith $"unexpected duplicates: %A{duplicates}"
    | Error(m, p) -> failwith $"unexpected error at {p}: {m}"

[<Fact>]
let ``values keep their positions, including keys`` () =
    let text = "{\n  \"a\": [1, true],\n  \"b\": \"x\"\n}"

    match parseOk text with
    | JObject([ ("a", aKey, JArray([ JNumber(1.0, one); JBool(true, yes) ], arr)); ("b", bKey, JString("x", x)) ], root) ->
        Assert.Equal(at 1 1, root)
        Assert.Equal(at 2 3, aKey)
        Assert.Equal(at 2 8, arr)
        Assert.Equal(at 2 9, one)
        Assert.Equal(at 2 12, yes)
        Assert.Equal(at 3 3, bKey)
        Assert.Equal(at 3 8, x)
    | other -> failwith $"unexpected shape: %A{other}"

[<Fact>]
let ``columns count characters, not bytes`` () =
    match parseOk "{ \"é\": 1, \"k\": 2 }" with
    | JObject([ _; ("k", kAt, _) ], _) -> Assert.Equal(at 1 11, kAt)
    | other -> failwith $"unexpected shape: %A{other}"

[<Fact>]
let ``comments and trailing commas are allowed`` () =
    match parseOk "{\n  // a comment\n  \"a\": [1, 2,],\n}" with
    | JObject([ ("a", _, JArray(items, _)) ], _) -> Assert.Equal(2, items.Length)
    | other -> failwith $"unexpected shape: %A{other}"

[<Fact>]
let ``a duplicate key is recorded at its second occurrence, and parsing goes on`` () =
    match parse "{\n  \"a\": 1,\n  \"a\": 2,\n  \"b\": 3\n}" with
    | Ok(JObject(members, _), duplicates) ->
        Assert.Equal<Duplicate list>([ { Key = "a"; At = at 3 3 } ], duplicates)
        Assert.Equal(3, members.Length)
    | other -> failwith $"unexpected: %A{other}"

[<Fact>]
let ``syntax error columns count characters, not bytes`` () =
    // "Ünï" is 3 characters but 5 bytes in UTF-8; the stray x is at character column 19.
    match parse "{ \"output\": \"Ünï\" x }" with
    | Error(_, p) -> Assert.Equal(at 1 19, p)
    | Ok _ -> failwith "expected an error"

[<Fact>]
let ``invalid JSON reports where it stopped`` () =
    match parse "{\n  \"a\": ,\n}" with
    | Error(message, p) ->
        Assert.StartsWith("invalid JSON:", message)
        Assert.DoesNotContain("LineNumber", message)
        Assert.Equal(2, p.Line)
    | Ok _ -> failwith "expected an error"

[<Fact>]
let ``an empty file is an error`` () =
    match parse "  " with
    | Error(message, _) -> Assert.Contains("empty", message)
    | Ok _ -> failwith "expected an error"
