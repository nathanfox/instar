/// The models' API rates, for the expected cost a ranking prints before any call (M4 decision D7). An estimate only:
/// the caps (`ai.maxCalls`, `ai.maxCostUsd`) and each call's ceiling are what bound the cost, and the provider's own
/// report is what a ranking records.
module Instar.Ai.Rates

open System

/// US dollars per million tokens.
type Rate =
    {
        InputPerMillion: decimal
        OutputPerMillion: decimal
    }

/// The Claude API reference's model table (cached 2026-11-03, checked for M4 on 2026-12-21).
let known =
    [
        "claude-haiku-5-5",
        {
            InputPerMillion = 0.10m
            OutputPerMillion = 0.50m
        }
        "claude-sonnet-5-5",
        {
            InputPerMillion = 2m
            OutputPerMillion = 10m
        }
        "claude-opus-5-5",
        {
            InputPerMillion = 4m
            OutputPerMillion = 20m
        }
        "claude-fable-5-2",
        {
            InputPerMillion = 8m
            OutputPerMillion = 40m
        }
    ]

/// A model id's rates: the id itself, or with a snapshot's date or a context window after it.
let forModel (model: string) =
    known
    |> List.tryFind (fun (id, _) ->
        model = id
        || model.StartsWith(id + "-", StringComparison.Ordinal)
        || model.StartsWith(id + "[", StringComparison.Ordinal))
    |> Option.map snd

/// Code's bytes per token, as M4's pilot measured them: 45 calls, Sonnet's and Opus's input against the bytes sent
/// (T1 had estimated 3.5).
let bytesPerToken = 2.44m

/// What the claude CLI adds of its own to each call's input, in tokens: the pilot's fit (T5 had 2,300).
let cliTokens = 1_350m

/// The CLI writes the input to the prompt cache, billed at twice the input rate: T3's smoke call's cost matches that.
let cacheWriteFactor = 2m

/// Output a call is expected to give, thinking included, at medium effort: the pilot's medians were 566 (Sonnet) and
/// 657 (Opus). Haiku's run higher, as the CLI's own Haiku bills under the same name.
let outputTokens = 650m

/// A call's expected cost, from the bytes it sends (system prompt, prompt and schema).
let expectedCostUsd (rate: Rate) (bytesSent: int) =
    let input = (decimal bytesSent / bytesPerToken + cliTokens) * cacheWriteFactor

    (input * rate.InputPerMillion + outputTokens * rate.OutputPerMillion)
    / 1_000_000m
