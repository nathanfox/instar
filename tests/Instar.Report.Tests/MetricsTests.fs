module Instar.Report.Tests.MetricsTests

open Xunit
open Instar.Config.Settings
open Instar.Report.Model
open Instar.Report.Metrics
open Instar.Report.Tests.Sample

let private counts statuses = ofReport (withStatuses statuses)

let private repeat n status = List.replicate n status

[<Fact>]
let ``counts follow mutation-testing-metrics: detected is killed and timeout, valid adds survived and no coverage`` () =
    let c = ofReport full
    Assert.Equal(2, detected c)
    Assert.Equal(2, undetected c)
    Assert.Equal(4, valid c)
    Assert.Equal(2, invalid c)
    Assert.Equal(8, total c)
    Assert.Equal(Some 5000, score c)
    Assert.Equal("50.00%", formatScore c)

[<Fact>]
let ``runtime errors, compile errors, ignored and pending mutants don't count towards the score`` () =
    let c = counts [ Killed; RuntimeError; CompileError; Ignored; Pending ]
    Assert.Equal(Some 10000, score c)

[<Fact>]
let ``the score is rounded half up to hundredths of a percent, as the HTML report shows it`` () =
    Assert.Equal("66.67%", formatScore (counts [ Killed; Killed; Survived ]))
    Assert.Equal("33.33%", formatScore (counts [ Killed; Survived; Survived ]))
    // 1 of 32 is 3.125%: a half, rounded up.
    Assert.Equal("3.13%", formatScore (counts (Killed :: repeat 31 Survived)))
    Assert.Equal("0.00%", formatScore (counts [ Survived ]))
    Assert.Equal("100.00%", formatScore (counts [ Timeout ]))
    // 1999 of 2000 is 99.95%; 2 of 3000 is 0.0666...%; 206 of 225 (the EdgeCases benchmark) is 91.555...%.
    Assert.Equal("99.95%", formatScore (counts (repeat 1999 Killed @ [ Survived ])))
    Assert.Equal("0.07%", formatScore (counts (repeat 2 Killed @ repeat 2998 NoCoverage)))
    Assert.Equal("91.56%", formatScore (counts (repeat 206 Killed @ repeat 19 Survived)))
    // As in the HTML report, one survivor in 20,000 or more rounds to 100.00% (the survivor is still listed).
    Assert.Equal("100.00%", formatScore (counts (repeat 99_999 Killed @ [ Survived ])))

[<Fact>]
let ``no score when no mutant counts`` () =
    let c = counts [ CompileError; Ignored ]
    Assert.Equal(None, score c)
    Assert.Equal("n/a", formatScore c)
    Assert.Equal(None, band thresholds c)
    Assert.False(belowBreak { thresholds with Break = 100 } c)

[<Fact>]
let ``bands: at a threshold is in it, just below is not`` () =
    let t = { High = 80; Low = 60; Break = 0 }
    // 4 of 5 = 80% exactly; 3 of 5 = 60% exactly.
    Assert.Equal(Some High, band t (counts (repeat 4 Killed @ [ Survived ])))
    Assert.Equal(Some Low, band t (counts (repeat 3 Killed @ repeat 2 Survived)))
    Assert.Equal(Some Danger, band t (counts (repeat 2 Killed @ repeat 3 Survived)))
    // 79996 of 100000 = 79.996%: shown as 80.00%, but below high.
    let justBelow = counts (repeat 79_996 Killed @ repeat 20_004 Survived)
    Assert.Equal("80.00%", formatScore justBelow)
    Assert.Equal(Some Low, band t justBelow)

[<Fact>]
let ``break: below fails, at doesn't, and 0 never does`` () =
    let atHalf = counts [ Killed; Survived ]
    Assert.False(belowBreak { thresholds with Break = 50 } atHalf)
    Assert.True(belowBreak { thresholds with Break = 51 } atHalf)
    Assert.False(belowBreak { thresholds with Break = 0 } (counts [ Survived; NoCoverage ]))
    // 49.99% against break 50: the exact comparison catches what rounding to 50.00% would hide.
    Assert.True(belowBreak { thresholds with Break = 50 } (counts (repeat 4999 Killed @ repeat 5001 Survived)))
    Assert.True(belowBreak { thresholds with Break = 1 } (counts [ Survived ]))
