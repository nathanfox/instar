/// Counts, the mutation score and the thresholds, computed as mutation-testing-metrics 3.9.0 does, so the console
/// summary and the HTML report agree.
module Instar.Report.Metrics

open Instar.Config.Settings
open Instar.Report.Model

type Counts =
    {
        Killed: int
        Survived: int
        Timeout: int
        NoCoverage: int
        RuntimeError: int
        CompileError: int
        Ignored: int
        Pending: int
    }

/// Tests noticed the mutant.
let detected (c: Counts) = c.Killed + c.Timeout

/// No test noticed the mutant.
let undetected (c: Counts) = c.Survived + c.NoCoverage

/// The mutants that count towards the score.
let valid (c: Counts) = detected c + undetected c

/// The mutants that couldn't be tested: they broke the build or the test run.
let invalid (c: Counts) = c.RuntimeError + c.CompileError

let total (c: Counts) =
    valid c + invalid c + c.Ignored + c.Pending

let zero =
    {
        Killed = 0
        Survived = 0
        Timeout = 0
        NoCoverage = 0
        RuntimeError = 0
        CompileError = 0
        Ignored = 0
        Pending = 0
    }

let add (c: Counts) =
    function
    | Killed -> { c with Killed = c.Killed + 1 }
    | Survived -> { c with Survived = c.Survived + 1 }
    | Timeout -> { c with Timeout = c.Timeout + 1 }
    | NoCoverage -> { c with NoCoverage = c.NoCoverage + 1 }
    | RuntimeError ->
        { c with
            RuntimeError = c.RuntimeError + 1
        }
    | CompileError ->
        { c with
            CompileError = c.CompileError + 1
        }
    | Ignored -> { c with Ignored = c.Ignored + 1 }
    | Pending -> { c with Pending = c.Pending + 1 }

let ofMutants (mutants: MutantResult seq) =
    mutants |> Seq.fold (fun c m -> add c m.Status) zero

let ofReport (report: Report) =
    report.Files |> Seq.collect _.Value.Mutants |> ofMutants

/// The mutation score, detected / valid, in hundredths of a percent, rounded half up as the HTML report's
/// `toFixed(2)` does, so both show the same number: 6667 is 66.67%. None when no mutant counts. The threshold checks
/// use the exact score, so 79.996% shows as 80.00% yet is below a high threshold of 80.
let score (c: Counts) =
    let d, v = detected c, valid c

    if v = 0 then
        None
    else
        // round(d * 10000 / v) = floor((2 * d * 10000 + v) / (2 * v)), in integers.
        Some(int ((int64 d * 20_000L + int64 v) / (2L * int64 v)))

/// "66.67%", or "n/a" when no mutant counts.
let formatScore (c: Counts) =
    match score c with
    | Some s -> $"{s / 100}.{s % 100:D2}%%"
    | None -> "n/a"

/// Where a score falls between the thresholds, as the HTML report colours it.
type Band =
    /// At or above `high`.
    | High
    /// Below `high`, at or above `low`.
    | Low
    /// Below `low`.
    | Danger

/// None when no mutant counts.
let band (thresholds: Thresholds) (c: Counts) =
    // Exact: detected / valid >= t / 100  <=>  detected * 100 >= t * valid.
    let atLeast t =
        int64 (detected c) * 100L >= int64 t * int64 (valid c)

    if valid c = 0 then None
    elif atLeast thresholds.High then Some High
    elif atLeast thresholds.Low then Some Low
    else Some Danger

/// The score is below `break`: the run fails with exit code 1. A run where no mutant counts has no score, so it
/// isn't below.
let belowBreak (thresholds: Thresholds) (c: Counts) =
    let v = valid c
    v > 0 && int64 (detected c) * 100L < int64 thresholds.Break * int64 v

/// Whether a partial report says nothing yet: no mutant was tested, only those that no test reaches are known. Its score,
/// 0%, is no judgement of the tests.
let isUntested (report: Report) =
    let c = ofReport report

    // One that survived a test project and waits for another was tested, though it has no verdict.
    let ran =
        mutants report
        |> List.exists (fun (_, m) -> m.Costs |> List.exists _.Run.IsSome)

    c.Pending > 0 && detected c + c.Survived + c.RuntimeError = 0 && not ran

/// How many mutants that weren't run everywhere survived the test projects that did run them: those that will be survivors
/// if nothing else detects them. Not one whose verdict a test project withheld (Ignored), which can't be.
let survivedSoFar (report: Report) =
    let ran (status: MutantStatus) (m: MutantResult) =
        m.Costs
        |> List.exists (fun c -> c.Run |> Option.exists (fun r -> r.Status = status))

    mutants report
    |> List.filter (fun (_, m) -> m.Status = Pending && ran Survived m && not (ran Ignored m))
    |> List.length

/// What the break threshold judges (M2 decision D9, amended in T10): the verdicts there are, with the mutants that have
/// survived so far as survivors. One test project settles a detection and only all of them a survivor, so a partial score
/// leans high, and a run cut short would pass too easily.
let forBreak (report: Report) : Counts =
    let c = ofReport report
    let soFar = survivedSoFar report

    { c with
        Survived = c.Survived + soFar
        Pending = c.Pending - soFar
    }

/// A report is below `break`, partial or not, unless nothing was tested.
let failsBreak (report: Report) =
    not (isUntested report) && belowBreak report.Thresholds (forBreak report)
