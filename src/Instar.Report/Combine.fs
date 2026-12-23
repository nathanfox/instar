/// Combines several reports of one library by mutant (M4 decision D8, M3 D2's rule): Stryker.NET run per test project
/// writes one report each, all with the library's mutants, so a mutant one test project kills and another doesn't
/// reach must not count as a survivor. Instar's own reports, split by `--tests`, combine the same way.
module Instar.Report.Combine

open Instar.Report.Model
open Instar.Report.Read

/// A mutant's key across reports: the file (as the reports name it), where, the mutator and the replacement. Ids
/// aren't used: each report numbers its own mutants.
type Key =
    {
        File: string
        Start: Position
        End: Position
        Mutator: string
        Replacement: string option
    }

module Key =
    let ofMutant (file: string) (m: InputMutant) =
        {
            File = file
            Start = m.Location.Start
            End = m.Location.End
            Mutator = m.MutatorName
            Replacement = m.Replacement
        }

    let describe (k: Key) =
        $"{k.File}:{k.Start.Line}:{k.Start.Column} ({k.Mutator})"

type CombinedMutant =
    {
        Key: Key
        /// By the rule: detected in any report is detected (the first detecting report's status); else survived in
        /// any is survived; else Pending in any is Pending; else the status all agree on.
        Status: MutantStatus
        /// Each report that has the mutant, with the mutant as that report has it, in input order.
        From: (InputReport * InputMutant) list
    }

type CombinedFile =
    {
        Path: string
        Language: string
        Source: string
        /// In source order.
        Mutants: CombinedMutant list
    }

type Combined =
    {
        Reports: InputReport list
        /// In path order.
        Files: CombinedFile list
    }

type CombineError =
    /// A file's source isn't the same in two reports: one of them is stale.
    | DifferentSource of file: string * first: string * other: string
    /// A mutant one report has for a file and another that has the file lacks.
    | DifferentMutants of key: Key * has: string * lacks: string
    /// Two mutants of one report with the same key: they can't be told apart in another report.
    | DuplicateKey of key: Key * report: string
    /// CompileError or Ignored in one report, another status in another.
    | MixedStatus of key: Key * first: string * firstStatus: MutantStatus * other: string * otherStatus: MutantStatus

module CombineError =
    let message =
        function
        | DifferentSource(file, first, other) ->
            $"{file}: its source differs between {first} and {other}: reports can be combined only if they come from the same code"
        | DifferentMutants(key, has, lacks) ->
            $"{Key.describe key}: {has} has this mutant and {lacks} doesn't, though both have the file. Were they made with different Stryker.NET versions or mutator settings?"
        | DuplicateKey(key, report) ->
            $"{Key.describe key}: {report} has two mutants with this place, mutator and replacement, so it can't be combined with other reports"
        | MixedStatus(key, first, firstStatus, other, otherStatus) ->
            $"{Key.describe key}: {MutantStatus.name firstStatus} in {first} but {MutantStatus.name otherStatus} in {other}: the reports weren't made from the same build or settings"

let private isDetected =
    function
    | Killed
    | Timeout
    | RuntimeError -> true
    | _ -> false

/// The combined status of one mutant, from its reports in input order.
let status (key: Key) (from: (InputReport * InputMutant) list) : Result<MutantStatus, CombineError> =
    let refusing =
        from
        |> List.tryFind (fun (_, m) -> m.Status = CompileError || m.Status = Ignored)
        |> Option.bind (fun (r, m) ->
            from
            |> List.tryFind (fun (_, o) -> o.Status <> m.Status)
            |> Option.map (fun (o, om) -> MixedStatus(key, r.Path, m.Status, o.Path, om.Status)))

    match refusing with
    | Some e -> Error e
    | None ->
        let statuses = from |> List.map (fun (_, m) -> m.Status)

        match statuses |> List.tryFind isDetected with
        | Some detected -> Ok detected
        | None when List.contains Survived statuses -> Ok Survived
        | None when List.contains Pending statuses -> Ok Pending
        | None -> Ok statuses.Head

let private firstError (results: Result<'a, 'e> list) =
    results
    |> List.fold
        (fun acc r ->
            match acc, r with
            | Error e, _ -> Error e
            | Ok xs, Ok x -> Ok(x :: xs)
            | Ok _, Error e -> Error e)
        (Ok [])
    |> Result.map List.rev

let private combineFile (path: string) (holders: (InputReport * InputFile) list) =
    let first, firstFile = holders.Head

    match holders |> List.tryFind (fun (_, f) -> f.Source <> firstFile.Source) with
    | Some(other, _) -> Error(DifferentSource(path, first.Path, other.Path))
    | None ->
        let keyed =
            holders
            |> List.map (fun (r, f) -> r, f.Mutants |> List.map (fun m -> Key.ofMutant path m, m))

        let duplicates =
            [
                for r, ms in keyed do
                    match ms |> List.countBy fst |> List.tryFind (fun (_, n) -> n > 1) with
                    | Some(k, _) -> yield DuplicateKey(k, r.Path)
                    | None -> ()
            ]

        let keyed = keyed |> List.map (fun (r, ms) -> r, Map.ofList ms)

        // Every report that has the file must have the same mutants in it.
        let missing =
            [
                for i, (r, ms) in List.indexed keyed do
                    for j, (o, os) in List.indexed keyed do
                        if i <> j then
                            match ms |> Map.toSeq |> Seq.tryFind (fun (k, _) -> not (os.ContainsKey k)) with
                            | Some(k, _) -> yield DifferentMutants(k, r.Path, o.Path)
                            | None -> ()
            ]

        match duplicates @ missing with
        | e :: _ -> Error e
        | [] ->
            let _, firstKeys = keyed.Head

            firstKeys
            |> Map.toList
            |> List.sortBy (fun (k, _) -> k.Start, k.End, k.Mutator, k.Replacement)
            |> List.map (fun (k, _) ->
                let from = keyed |> List.map (fun (r, ms) -> r, ms[k])
                status k from |> Result.map (fun s -> { Key = k; Status = s; From = from }))
            |> firstError
            |> Result.map (fun mutants ->
                {
                    Path = path
                    Language = firstFile.Language
                    Source = firstFile.Source
                    Mutants = mutants
                })

/// Combines reports, in the order given; one report is combined with nothing.
let combine (reports: InputReport list) : Result<Combined, CombineError> =
    reports
    |> List.collect (fun r -> r.Files |> Map.toList |> List.map (fun (path, f) -> path, (r, f)))
    |> List.groupBy fst
    |> List.sortBy fst
    |> List.map (fun (path, holders) -> combineFile path (List.map snd holders))
    |> firstError
    |> Result.map (fun files -> { Reports = reports; Files = files })

/// Every combined mutant, with its file, in path then source order.
let mutants (c: Combined) =
    [
        for f in c.Files do
            for m in f.Mutants -> f, m
    ]

/// The survivors M4 ranks: Survived after combining.
let survivors (c: Combined) =
    mutants c |> List.filter (fun (_, m) -> m.Status = Survived)

/// How many combined mutants have each status, every status listed (in the schema's order), 0 included.
let counts (c: Combined) =
    let all = mutants c |> List.countBy (fun (_, m) -> m.Status) |> Map.ofList

    MutantStatus.all
    |> List.map (fun s -> s, all.TryFind s |> Option.defaultValue 0)
