// Shows the real gaps among the new mutators' survivors in Argu (new-mutators-audit.md), through its public API.
// Run by acceptance/run-probe.sh on an instrumented build of Argu.Tests.
#r "Argu.dll"
#nowarn "44" // EqualsAssignment is marked obsolete in favour of Separator.

open Argu

let scenario name (f: unit -> string list) =
    printfn "== %s" name

    try
        f () |> List.iter (printfn "%s")
    with e ->
        printfn "%s: %s" (e.GetType().Name) e.Message

type Pair =
    | [<EqualsAssignment>] Define of key: string * value: string
    | Values of int list
    | [<EqualsAssignment>] Level of int option
    | [<MainCommand>] File of path: string

    interface IArgParserTemplate with
        member _.Usage = "x"

type Sub =
    | Verbose

    interface IArgParserTemplate with
        member _.Usage = "x"

type Inherited =
    | [<Inherit>] Go of ParseResults<Sub>

    interface IArgParserTemplate with
        member _.Usage = "x"

type Conflicting =
    | [<CustomAppSettings "same">] First of int
    | [<CustomAppSettings "same">] Second of int

    interface IArgParserTemplate with
        member _.Usage = "x"

type Plain =
    | Name of string

    interface IArgParserTemplate with
        member _.Usage = "x"

type Named =
    | [<MainCommand("FILES")>] Files of path: string list

    interface IArgParserTemplate with
        member _.Usage = "x"

type Required =
    | [<MainCommand; Mandatory>] Target of path: string

    interface IArgParserTemplate with
        member _.Usage = "x"

let lines (s: string) =
    s.Split '\n' |> Array.map (fun l -> l.TrimEnd()) |> List.ofArray

// #549, #559, #564 (the syntax line), #594 (the option's own usage line), #476 (--help's description), and #266 and
// #267 (the main command's section, named from its case).
scenario "usage" (fun () -> ArgumentParser.Create<Pair>(programName = "p").PrintUsage() |> lines)

// #221: an optional parameter given an invalid value after its separator.
scenario "invalid optional value" (fun () ->
    let parser = ArgumentParser.Create<Pair>(programName = "p")
    parser.ParseCommandLine [| "--level=abc"; "f" |] |> ignore
    [ "parsed" ])

// #422: a subcommand marked Inherit.
scenario "inherited subcommand" (fun () ->
    ArgumentParser.Create<Inherited>(programName = "p") |> ignore
    [ "created" ])

// #512: two cases with the same AppSettings name.
scenario "conflicting AppSettings" (fun () ->
    ArgumentParser.Create<Conflicting>(programName = "p") |> ignore
    [ "created" ])

// #686: a query that isn't a union constructor, whose text is longer than 200 characters.
scenario "long invalid query" (fun () ->
    let results =
        ArgumentParser.Create<Plain>(programName = "p").ParseCommandLine [| "--name"; "a" |]

    let long = String.replicate 300 "x"
    results.Contains <@ fun (s: string) -> Name(s + long) @> |> ignore
    [ "queried" ])

// #701: unparsing strings with the characters 0 and 1.
scenario "unparse control characters" (fun () ->
    let parser = ArgumentParser.Create<Plain>(programName = "p")

    let unparse (c: char) =
        try
            parser.PrintCommandLineArgumentsFlat [ Name $"a{c}b" ] |> ignore
            $"{int c}: printed"
        with e ->
            $"{int c}: {e.Message}"

    [ char 0; char 1 ] |> List.map unparse)

// #370: a main command's section, named in its attribute.
scenario "named main command" (fun () -> ArgumentParser.Create<Named>(programName = "p").PrintUsage() |> lines)

// #454: a mandatory main command that isn't given.
scenario "missing main command" (fun () ->
    ArgumentParser.Create<Required>(programName = "p").ParseCommandLine [||]
    |> ignore

    [ "parsed" ])

// #678: a query that isn't a union constructor, whose text is short.
scenario "short invalid query" (fun () ->
    let results =
        ArgumentParser.Create<Plain>(programName = "p").ParseCommandLine [| "--name"; "a" |]

    results.Contains <@ fun (s: string) -> Name(s + "x") @> |> ignore
    [ "queried" ])
