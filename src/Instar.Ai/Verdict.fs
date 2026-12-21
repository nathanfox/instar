/// A judge's answer about one surviving mutant, in PoC 4's schema (M4 decision D3): the verdict, its confidence, an
/// input that tells the mutant from the original, and the reason.
module Instar.Ai.Verdict

open System
open System.Text.Json

type Verdict =
    /// Behaves like the original for every input and call sequence: no test could fail on it.
    | Equivalent
    /// Some input or call sequence tells it apart: a test could be written that fails on it.
    | NotEquivalent

type Judgement =
    {
        Verdict: Verdict
        /// From 0 to 1.
        Confidence: float
        DistinguishingInput: string
        Reason: string
    }

/// PoC 4's schema (`poc/ai-judge/judge.fsx`), passed to the provider as it stands: the answer must be exactly this.
let schema =
    """{"type":"object","properties":{"verdict":{"type":"string","enum":["equivalent","not_equivalent"]},"""
    + """"confidence":{"type":"number","minimum":0,"maximum":1},"distinguishing_input":{"type":"string"},"""
    + """"reason":{"type":"string"}},"required":["verdict","confidence","distinguishing_input","reason"],"additionalProperties":false}"""

/// The verdict as the schema spells it.
let name =
    function
    | Equivalent -> "equivalent"
    | NotEquivalent -> "not_equivalent"

let private fields =
    set [ "verdict"; "confidence"; "distinguishing_input"; "reason" ]

/// Reads an answer, which must match the schema exactly: an object with the four fields and no other, the verdict one
/// of the two names, the confidence a number from 0 to 1, the input and reason strings. Anything else is an error
/// saying what is wrong: the provider must not take a near miss for a verdict.
let parse (answer: JsonElement) : Result<Judgement, string> =
    if answer.ValueKind <> JsonValueKind.Object then
        Error $"the answer is a JSON {answer.ValueKind}, not an object"
    else
        let names = answer.EnumerateObject() |> Seq.map (fun p -> p.Name) |> List.ofSeq

        let extra = names |> List.filter (fields.Contains >> not)

        let missing =
            fields |> Seq.filter (fun f -> not (List.contains f names)) |> List.ofSeq

        let text (field: string) =
            match answer.GetProperty field with
            | v when v.ValueKind = JsonValueKind.String -> Ok(v.GetString())
            | v -> Error $"{field} is a JSON {v.ValueKind}, not a string"

        if not extra.IsEmpty then
            Error $"""the answer has fields the schema doesn't allow: {String.Join(", ", extra)}"""
        elif not missing.IsEmpty then
            Error $"""the answer lacks {String.Join(", ", missing)}"""
        elif names.Length <> fields.Count then
            Error "the answer repeats a field"
        else
            let verdict =
                match text "verdict" with
                | Ok "equivalent" -> Ok Equivalent
                | Ok "not_equivalent" -> Ok NotEquivalent
                | Ok other -> Error $"the verdict \"{other}\" is neither equivalent nor not_equivalent"
                | Error e -> Error e

            let confidence =
                match answer.GetProperty "confidence" with
                | v when v.ValueKind = JsonValueKind.Number ->
                    match v.TryGetDouble() with
                    | true, c when c >= 0.0 && c <= 1.0 -> Ok c
                    | _ -> Error $"the confidence {v.GetRawText()} isn't from 0 to 1"
                | v -> Error $"confidence is a JSON {v.ValueKind}, not a number"

            match verdict, confidence, text "distinguishing_input", text "reason" with
            | Ok v, Ok c, Ok input, Ok reason ->
                Ok
                    {
                        Verdict = v
                        Confidence = c
                        DistinguishingInput = input
                        Reason = reason
                    }
            | Error e, _, _, _
            | _, Error e, _, _
            | _, _, Error e, _
            | _, _, _, Error e -> Error e
