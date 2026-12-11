module Instar.Report.Tests.SummaryTests

open Xunit
open Instar.Report
open Instar.Report.Model
open Instar.Report.Tests.Sample

let private text survivors report =
    Summary.lines survivors report |> String.concat "\n"

[<Fact>]
let ``a table of files with a total`` () =
    let lines = Summary.lines None full

    Assert.Equal<string list>(
        [
            "File               Score  Killed  Timeout  Survived  No cov.  Errors  Ignored"
            "----------------  ------  ------  -------  --------  -------  ------  -------"
            "src/Lib/Lib.fs    50.00%       1        1         1        1       2        2"
            "src/Lib/Other.fs     n/a       0        0         0        0       0        0"
            "----------------  ------  ------  -------  --------  -------  ------  -------"
            "All files         50.00%       1        1         1        1       2        2"
        ],
        List.take 6 lines
    )

[<Fact>]
let ``the score against the thresholds`` () =
    let at statuses = text None (withStatuses statuses)

    Assert.Contains("Mutation score: 100.00% (1 of 1 detected), at or above the high threshold, 80%.", at [ Killed ])

    Assert.Contains(
        "Mutation score: 75.00% (3 of 4 detected), below the high threshold, 80%, and at or above the low, 60%.",
        at [ Killed; Killed; Timeout; Survived ]
    )

    Assert.Contains("Mutation score: 50.00% (1 of 2 detected), below the low threshold, 60%.", at [ Killed; Survived ])
    Assert.DoesNotContain("break", at [ Killed; Survived ])

    Assert.Contains("The score is below the break threshold, 50%: the run fails.", at [ Killed; Survived; NoCoverage ])

    Assert.Contains(
        "Mutation score: n/a. None of the 2 mutants got a verdict that counts towards the score.",
        at [ CompileError; Ignored ]
    )

[<Fact>]
let ``survivors are listed with their location and the code they change`` () =
    let lines = Summary.lines None full
    Assert.Contains("Survived (1):", lines)
    Assert.Contains("  src/Lib/Lib.fs:2:17  Arithmetic: `+` -> `-`", lines)

[<Fact>]
let ``a long survivor list is cut`` () =
    let report = withStatuses (List.replicate 5 Survived)
    let lines = Summary.lines (Some 2) report
    Assert.Contains("Survived (5):", lines)
    Assert.Equal(2, lines |> List.filter (fun l -> l.StartsWith "  src/") |> List.length)
    Assert.Contains("  ... and 3 more: see the HTML report.", lines)
    Assert.DoesNotContain("more: see", text None report)
    Assert.Contains("  ... and 5 more: see the HTML report.", Summary.lines (Some -1) report)

[<Fact>]
let ``the original text of a mutant`` () =
    let source = "let a = 1\r\nlet sum = a + b\nlet s = \"x\"\n"
    let span sl sc el ec = { Start = at sl sc; End = at el ec }
    Assert.Equal("+", Summary.original source (span 2 13 2 14))
    Assert.Equal("let", Summary.original source (span 1 1 1 4))
    Assert.Equal("\"x\"", Summary.original source (span 3 9 3 12))
    Assert.Equal("a + b ...", Summary.original source (span 2 11 3 2))
    // Out of range: whatever is there, never an exception.
    Assert.Equal("", Summary.original source (span 9 1 9 4))
    Assert.Equal("1", Summary.original source (span 1 9 1 40))
