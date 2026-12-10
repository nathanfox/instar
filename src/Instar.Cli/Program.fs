module Instar.Cli.Program

[<EntryPoint>]
let main argv = CommandLine.run stdout stderr argv
