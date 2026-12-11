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
    let htmlText = Html.page title report
    Directory.CreateDirectory folder |> ignore
    let json = Path.Combine(folder, "mutation-report.json")
    let html = Path.Combine(folder, "mutation-report.html")
    File.WriteAllText(json, jsonText)
    File.WriteAllText(html, htmlText)
    { Json = json; Html = html }
