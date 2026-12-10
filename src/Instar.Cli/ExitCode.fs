/// Exit codes: part of the command-line contract, so scripts and CI can rely on them.
module Instar.Cli.ExitCode

/// Success, including --help and --version.
[<Literal>]
let Success = 0

/// Reserved (M1): the run completed, but the mutation score is below the configured threshold.
[<Literal>]
let BelowThreshold = 1

/// The command line is not valid.
[<Literal>]
let UsageError = 2

/// The command exists but isn't implemented yet.
[<Literal>]
let NotImplemented = 3
