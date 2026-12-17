// Shows the survivor audit's one gap that only linting a whole project shows (survivor-audit.md, #271). Run by
// acceptance/run-probe.sh on the first reference's instrumented build of FSharpLint.FunctionalTest. It makes a small
// project in a temporary folder and restores it.
#r "Ionide.ProjInfo.dll"
#r "FSharpLint.Core.dll"
#nowarn "44" // lintProject is marked obsolete for callers that could block.

open System.Diagnostics
open System.IO
open FSharpLint.Application

let folder = Directory.CreateTempSubdirectory("instar-probe").FullName
let file name = Path.Combine(folder, name)

File.WriteAllText(
    file "P.fsproj",
    """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><Compile Include="M.fs" /></ItemGroup></Project>"""
)

File.WriteAllText(file "M.fs", "module M\n\nlet f (xs: int list) = (List.tryHead xs).Value\n")

File.WriteAllText(
    file "lint.json",
    """{ "noPartialFunctions": { "enabled": true, "config": { "allowedPartials": [], "additionalPartials": [] } } }"""
)

let restore =
    Process.Start(ProcessStartInfo("dotnet", [ "restore"; file "P.fsproj"; "--verbosity"; "quiet" ]))

restore.WaitForExit()

printfn "== lintProject: Option.Value"

try
    let tools = Ionide.ProjInfo.Init.init (DirectoryInfo folder) None

    let options =
        { Lint.OptionalLintParameters.Default with
            Configuration = Lint.ConfigurationParam.FromFile(file "lint.json")
        }

    match Lint.lintProject options (file "P.fsproj") tools with
    | Lint.LintResult.Success warnings ->
        for w in warnings do
            printfn "%s: %s" w.RuleName w.Details.Message

        printfn "%d warning(s)" warnings.Length
    | Lint.LintResult.Failure failure -> printfn "failure: %s" failure.Description
finally
    Directory.Delete(folder, true)
