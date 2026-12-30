/// Finds a program's own `[<EntryPoint>]` in its source, for `instar doctor` (M5 T5): test platforms generate one, and F#
/// allows one, in the last file. Parsed, as a text search also finds it in comments, strings and inactive `#if` branches.
module Instar.FSharp.Generator.EntryPoints

open System
open System.Text.RegularExpressions
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Syntax
open FSharp.Compiler.Text

/// The symbols that the .NET SDK defines for a framework, which it adds only while building: `NET10_0` and
/// `NET8_0_OR_GREATER`, say, for `net10.0`. None for a name it doesn't know.
let frameworkSymbols (framework: string) : string list =
    let m =
        Regex.Match(framework.Trim().ToLowerInvariant(), @"^(netcoreapp|netstandard|net)(\d+)\.(\d+)(?:-([a-z]+))?")

    let upTo (known: (int * int) list) (last: int * int) =
        known |> List.filter (fun v -> v <= last)

    let orGreater (prefix: string) =
        List.map (fun (major: int, minor: int) -> $"{prefix}{major}_{minor}_OR_GREATER")

    let core = [ 1, 0; 1, 1; 2, 0; 2, 1; 2, 2; 3, 0; 3, 1 ]

    if m.Success then
        let version = int m.Groups[2].Value, int m.Groups[3].Value
        let own = $"{m.Groups[2].Value}_{m.Groups[3].Value}"

        match m.Groups[1].Value with
        | "netstandard" ->
            let known = [ for minor in 0..6 -> 1, minor ] @ [ 2, 0; 2, 1 ]

            "NETSTANDARD"
            :: $"NETSTANDARD{own}"
            :: orGreater "NETSTANDARD" (upTo known version)
        | "netcoreapp" -> "NETCOREAPP" :: $"NETCOREAPP{own}" :: orGreater "NETCOREAPP" (upTo core version)
        | _ ->
            [
                "NET"
                $"NET{own}"
                "NETCOREAPP"
                yield! orGreater "NET" [ for major in 5 .. fst version -> major, 0 ]
                yield! orGreater "NETCOREAPP" core
                if m.Groups[4].Success then
                    m.Groups[4].Value.ToUpperInvariant()
            ]
    else
        // .NET Framework: `net472`.
        let digits =
            Regex.Match(framework.Trim(), @"^net(\d{2,3})$", RegexOptions.IgnoreCase)

        if digits.Success then
            let known =
                [
                    "20"
                    "30"
                    "35"
                    "40"
                    "45"
                    "451"
                    "452"
                    "46"
                    "461"
                    "462"
                    "47"
                    "471"
                    "472"
                    "48"
                    "481"
                ]

            // As text, `451` is between `45` and `46`.
            "NETFRAMEWORK"
            :: $"NET{digits.Groups[1].Value}"
            :: (known
                |> List.filter (fun v -> String.CompareOrdinal(v, digits.Groups[1].Value) <= 0)
                |> List.map (fun v -> $"NET{v}_OR_GREATER"))
        else
            []

let private checker = lazy (FSharpChecker.Create())

let private isEntryPoint (attribute: SynAttribute) =
    match attribute.TypeName with
    | SynLongIdent(id = ids) ->
        match List.tryLast ids with
        | Some last -> last.idText = "EntryPoint" || last.idText = "EntryPointAttribute"
        | None -> false

let rec private inDeclarations (declarations: SynModuleDecl list) : range option =
    declarations
    |> List.tryPick (fun declaration ->
        match declaration with
        | SynModuleDecl.Let(bindings = bindings) ->
            bindings
            |> List.tryPick (fun (SynBinding(attributes = lists)) ->
                lists
                |> List.collect _.Attributes
                |> List.tryFind isEntryPoint
                |> Option.map _.Range)
        | SynModuleDecl.NestedModule(decls = nested) -> inDeclarations nested
        | _ -> None)

/// The line of the first `[<EntryPoint>]` in an F# source file, compiled with these symbols.
let find (symbols: string list) (path: string) (text: string) : int option =
    // Parsing is slow the first time, and few files have the word.
    if
        not (
            path.EndsWith(".fs", StringComparison.OrdinalIgnoreCase)
            && text.Contains("EntryPoint", StringComparison.Ordinal)
        )
    then
        None
    else
        let options =
            { FSharpParsingOptions.Default with
                SourceFiles = [| path |]
                // The compiler's own.
                ConditionalDefines = "COMPILED" :: symbols
            }

        let parsed =
            checker.Value.ParseFile(path, SourceText.ofString text, options)
            |> Async.RunSynchronously

        match parsed.ParseTree with
        | ParsedInput.ImplFile(ParsedImplFileInput(contents = modules)) ->
            modules
            |> List.tryPick (fun (SynModuleOrNamespace(decls = declarations)) -> inDeclarations declarations)
            |> Option.map _.StartLine
        | ParsedInput.SigFile _ -> None
