/// Writes a run's report files.
module Instar.Report.Reports

open System.IO
open Instar.Report.Model

/// The files written: Stryker.NET's names, so tools that read its reports find these.
type Written = { Json: string; Html: string }

/// Writes `mutation-report.json` and `mutation-report.html` into `folder`, creating it if needed. Both texts are made
/// before either file is written, so a failure leaves no new JSON beside an old page.
let write (folder: string) (title: string) (report: Report) =
    let jsonText = Json.text report
    // The viewer lists Pending mutants, but its score doesn't say that they're left out.
    let htmlText =
        Html.page (if isPartial report then $"{title} (partial)" else title) report

    Directory.CreateDirectory folder |> ignore
    let json = Path.Combine(folder, "mutation-report.json")
    let html = Path.Combine(folder, "mutation-report.html")
    File.WriteAllText(json, jsonText)
    File.WriteAllText(html, htmlText)
    { Json = json; Html = html }
