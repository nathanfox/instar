// Survivor audit probe for Argu. Loads the INSTRUMENTED Argu.dll (path in ARGU_BIN) and prints the observable
// results of a set of scenarios. Run once with no mutant and once with INSTAR_ACTIVE=<id>: any differing line shows
// the mutant changes behaviour that a test could check.
#I __SOURCE_DIRECTORY__
#r "../../out/audit-bin/argu/Argu.dll"
#r "../../out/audit-bin/argu/Instar.MutantControl.dll"
open Argu

let show name (f: unit -> string) =
    let r = try f () with e -> $"EXN {e.GetType().Name}: {e.Message}"
    printfn "== %s\n%s" name r

type Sub =
    | [<AltCommandLine("-v")>] Verbose
    | Level of int
    interface IArgParserTemplate with member _.Usage = "sub"

type Args =
    | [<AltCommandLine("-p"); Unique>] Port of int
    | Name of string
    | Small of int16
    | Big of uint64
    | [<Hidden>] Secret of string
    | Many of string list
    | [<Rest>] Tail of string
    | [<CliPrefix(CliPrefix.None)>] Run of ParseResults<Sub>
    | Flag
    interface IArgParserTemplate with
        member _.Usage = "usage text that is long enough to need wrapping when the width is small,  with  double  spaces  and more words"

type MainArgs =
    | [<MainCommand; Last>] Files of string list
    | Opt of int
    interface IArgParserTemplate with member _.Usage = "m"

type MainPrim =
    | [<MainCommand; ExactlyOnce>] Pair of a:int * b:string
    interface IArgParserTemplate with member _.Usage = "mp"

type BadSep =
    | [<Separator("="); MainCommand>] X of string
    interface IArgParserTemplate with member _.Usage = "b"

type RestMain =
    | [<MainCommand; Rest>] R of string
    interface IArgParserTemplate with member _.Usage = "r"

let p = ArgumentParser.Create<Args>(programName = "prog")
show "usage" (fun () -> p.PrintUsage())
show "usage narrow" (fun () -> ArgumentParser.Create<Args>(programName = "prog", usageStringCharacterWidth = 40).PrintUsage())
show "usage cr" (fun () -> ArgumentParser.Create<Args>(programName = "prog", helpTextMessage = "a\rb\r\nc", usageStringCharacterWidth = 30).PrintUsage())
show "repeated GetResult" (fun () -> string (p.ParseCommandLine([| "--name"; "a"; "--name"; "b" |]).GetResult Name))
show "repeated TryGetResult" (fun () -> string (p.ParseCommandLine([| "--name"; "a"; "--name"; "b" |]).TryGetResult Name))
show "GetResults" (fun () -> sprintf "%A" (p.ParseCommandLine([| "--name"; "a"; "-p"; "1"; "--flag" |]).GetAllResults()))
show "unparse empty" (fun () -> p.PrintCommandLineArgumentsFlat [ Name "" ])
show "unparse spaces" (fun () -> p.PrintCommandLineArgumentsFlat [ Name "a b"; Port 3; Many [ "x"; "y" ] ])
show "sub" (fun () -> sprintf "%A" (p.ParseCommandLine([| "run"; "-v"; "--level"; "3" |]).GetAllResults()))
show "contains with lambda" (fun () -> string (p.ParseCommandLine([| "--flag" |]).Contains(fun (_: int) -> Flag)))
show "main usage" (fun () -> ArgumentParser.Create<MainArgs>(programName = "m").PrintUsage())
show "main parse strict" (fun () -> sprintf "%A" (ArgumentParser.Create<MainArgs>().ParseCommandLine([| "a"; "b"; "--opt"; "1"; "c" |]).GetAllResults()))
show "main parse ignore" (fun () -> sprintf "%A" (ArgumentParser.Create<MainArgs>().ParseCommandLine([| "--opt"; "1"; "a"; "--bogus"; "b" |], ignoreUnrecognized = true).GetAllResults()))
show "main parse ignore 2" (fun () -> let r = ArgumentParser.Create<MainArgs>().ParseCommandLine([| "a"; "--opt"; "1"; "b" |], ignoreUnrecognized = true) in sprintf "%A %A" (r.GetAllResults()) (r.UnrecognizedCliParams))
show "mainprim usage" (fun () -> ArgumentParser.Create<MainPrim>(programName = "mp").PrintUsage())
show "restmain usage" (fun () -> ArgumentParser.Create<RestMain>(programName = "r").PrintUsage())
show "bad separator" (fun () -> ArgumentParser.Create<BadSep>().PrintUsage())
show "small/big" (fun () -> sprintf "%A" (p.ParseCommandLine([| "--small"; "7"; "--big"; "9" |]).GetAllResults()))
show "bad small" (fun () -> sprintf "%A" (p.ParseCommandLine([| "--small"; "x" |]).GetAllResults()))
show "bad big" (fun () -> sprintf "%A" (p.ParseCommandLine([| "--big"; "x" |]).GetAllResults()))
