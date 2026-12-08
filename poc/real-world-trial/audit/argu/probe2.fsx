// Targeted probes for Argu survivors #308, #391 and #541 (see survivor-audit.md).
#r "../../out/audit-bin/argu/Argu.dll"
#r "../../out/audit-bin/argu/Instar.MutantControl.dll"
open Argu
let show name (f: unit -> string) =
    let r = try f () with e -> $"EXN {e.GetType().Name}: {e.Message}"
    printfn "== %s\n%s" name r

type MainPrim =
    | [<MainCommand; ExactlyOnce>] Pair of a:int * b:string
    | Other of int
    interface IArgParserTemplate with member _.Usage = "mp"
type MainNullary =
    | [<MainCommand>] Nothing
    interface IArgParserTemplate with member _.Usage = "n"
type CrUsage =
    | Opt of int
    interface IArgParserTemplate with member _.Usage = "first line\rsecond line"

show "#308 missing main command" (fun () -> sprintf "%A" (ArgumentParser.Create<MainPrim>().ParseCommandLine([| "--other"; "1" |]).GetAllResults()))
show "#308 main command name" (fun () -> (ArgumentParser.Create<MainPrim>().GetArgumentCaseInfo(Pair)).Name.Value)
show "#391 nullary main command" (fun () -> ArgumentParser.Create<MainNullary>(programName = "n").PrintUsage())
show "#541 lone CR in usage" (fun () -> ArgumentParser.Create<CrUsage>(programName = "c").PrintUsage())
