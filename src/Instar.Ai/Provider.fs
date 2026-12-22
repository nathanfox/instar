/// The provider of verdicts (M4 decision D3): a record of functions, with one value in v0.1, the `claude` CLI
/// (`Claude.provider`). An API-key provider or another agent CLI would be another value of the same record.
module Instar.Ai.Provider

open System
open System.Threading
open Instar.Ai.Verdict

/// One question: what is sent, and the most it may cost.
type Request =
    {
        SystemPrompt: string
        /// The prompt, sent as it stands (the claude CLI gets it on stdin).
        Prompt: string
        /// The most this request may cost over all its attempts, in US dollars at the provider's reported rates
        /// (D7: the smaller of the per-call ceiling and what is left of the ranking's cap).
        MaxCostUsd: decimal
    }

/// One model's share of a call, as the provider reports it.
type ModelUsage =
    {
        Model: string
        InputTokens: int64
        OutputTokens: int64
        CacheReadInputTokens: int64
        CacheCreationInputTokens: int64
        CostUsd: decimal
    }

type Answer =
    {
        Judgement: Judgement
        /// The model that gave the answer, as the API named it for the answer's message: the model asked for, perhaps
        /// with a snapshot's date or a context window after it.
        AnsweredBy: string
        /// Every model the attempt that answered used, with its tokens and cost: the CLI may use another for its own
        /// work.
        Models: ModelUsage list
        /// What every attempt cost, failed ones included.
        CostUsd: decimal
        /// 1 when the first attempt answered.
        Attempts: int
        Duration: TimeSpan
    }

type ErrorKind =
    /// The command can't be started: not found, or not runnable. Not retried.
    | NotStarted
    /// The call failed: an exit code other than 0, an error the provider reported, or the time limit. Retried while
    /// some of the request's ceiling is left.
    | CallFailed
    /// The output isn't the schema's JSON. Retried while some of the request's ceiling is left.
    | BadOutput
    /// The call stopped at its cost ceiling, or there was nothing left to spend. Not retried: another attempt would
    /// spend the ceiling again.
    | OverBudget
    /// The answer came from a model other than the one asked for. Not retried: the verdict must name its model.
    | WrongModel

module ErrorKind =
    /// Worth another attempt (D3: a failed call, or output that isn't the schema's JSON), if some of the ceiling is
    /// left.
    let isRetried =
        function
        | CallFailed
        | BadOutput -> true
        | NotStarted
        | OverBudget
        | WrongModel -> false

/// No verdict, after every attempt.
type JudgeError =
    {
        /// The last attempt's.
        Kind: ErrorKind
        /// What went wrong, one per attempt, the first first.
        Errors: string list
        /// What the attempts cost, as reported.
        CostUsd: decimal
        /// What attempts killed while they ran (the time limit) may have spent: their ceilings, since they reported no
        /// cost. The request's ceiling counts it as spent, and so must a cap.
        UnreportedUpToUsd: decimal
        Duration: TimeSpan
        /// What the last attempt wrote on stdout, if it wrote anything, without the CLI's own lines about the session
        /// and the plan (folders, plugins, usage): kept with a ranking, so a refused answer can be read.
        Output: string option
    }

module JudgeError =
    /// The last attempt's error, with how many attempts there were.
    let message (failure: JudgeError) =
        let last = List.tryLast failure.Errors |> Option.defaultValue "no attempt was made"

        match failure.Errors.Length with
        | n when n > 1 -> $"{last} ({n} attempts)"
        | _ -> last

/// The provider's command, found and answering.
type Available =
    {
        /// The command as run: a full path.
        Command: string
        /// Its own report of its version, recorded with the ranking.
        Version: string
    }

type Provider =
    {
        /// A short name, recorded with each verdict: "claude".
        Name: string
        /// What runs and how, for the consent summary.
        Description: string
        /// The command's full path, found without starting it: what consent is keyed by (D2). Error says why it
        /// can't be found and which setting to change.
        Locate: unit -> Result<string, string>
        /// Whether the provider can run, before any call: Error says why not and which setting to change. It starts
        /// the command (`--version`), so it runs only once consent is given.
        Check: unit -> Result<Available, string>
        /// The command line a request runs, the program first: what the dry run shows. The prompt isn't on it.
        CommandLine: Request -> string list
        /// Asks for a verdict: tries again as D3 says, and gives up with a JudgeError. Cancelling kills the call in
        /// progress and throws OperationCanceledException.
        Judge: Request -> CancellationToken -> Result<Answer, JudgeError>
    }
