/// Exit codes: part of the command-line contract, so scripts and CI can rely on them.
module Instar.Cli.ExitCode

/// Success, including --help and --version.
[<Literal>]
let Success = 0

/// The run completed, but the mutation score is below the configured `break` threshold.
[<Literal>]
let BelowThreshold = 1

/// The command line is not valid.
[<Literal>]
let UsageError = 2

/// The command exists but isn't implemented yet.
[<Literal>]
let NotImplemented = 3

/// The run can't produce verdicts: discovery found nothing to run, a build failed even after rollback, the tests
/// fail with no mutant active, or a test framework can't run warm (NUnit 3).
[<Literal>]
let CannotRun = 4
