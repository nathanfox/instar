/// The HTML report: one self-contained file with the mutation-testing-elements viewer and the report inlined, so it
/// opens offline and loads nothing from the network (M1 decision D6).
module Instar.Report.Html

open System.IO
open System.Net
open System.Reflection
open Instar.Report.Model

/// The vendored viewer's package and version (see vendor/mutation-testing-elements/README.md).
[<Literal>]
let Viewer = "mutation-testing-elements"

[<Literal>]
let ViewerVersion = "3.9.0"

let private resource (name: string) =
    use stream =
        Assembly.GetExecutingAssembly().GetManifestResourceStream $"Instar.Report.mutation-test-elements.{name}"

    use reader = new StreamReader(stream)
    reader.ReadToEnd()

/// The viewer's script, as published.
let bundle = lazy (resource "js")

/// The viewer's licence, and the licences of what its bundle is built from.
let notices =
    lazy (resource "LICENSE" + "\n\n" + resource "THIRD-PARTY-NOTICES.txt")

/// Text that can sit in an HTML comment: no `--`, which could end it.
let rec private commentSafe (text: string) =
    if text.Contains "--" then
        commentSafe (text.Replace("--", "- -"))
    else
        text

/// The page for a report given as a script expression (JSON escaped for a `<script>` element: no `<`, `>` or `&`).
/// `title` goes after the viewer's own heading and in the browser's tab.
let pageWith (title: string) (reportScript: string) =
    if reportScript.IndexOfAny [| '<'; '>'; '&' |] >= 0 then
        invalidArg (nameof reportScript) "The report's JSON must have <, > and & escaped to sit in a <script> element."

    let script = bundle.Value

    // The bundle sits in a <script> element: it must not close it, nor open a nested one that changes how the HTML
    // parser reads the rest. A test checks the vendored bundle; this stops a changed one from making a broken page.
    if script.Contains("</script", System.StringComparison.OrdinalIgnoreCase) then
        invalidOp $"The {Viewer} bundle contains \"</script\" and can't be inlined."

    if script.Contains("<script", System.StringComparison.OrdinalIgnoreCase) then
        invalidOp $"The {Viewer} bundle contains \"<script\" and can't be inlined."

    let title = WebUtility.HtmlEncode title

    String.concat
        "\n"
        [
            "<!DOCTYPE html>"
            "<html lang=\"en\">"
            "<head>"
            "<meta charset=\"utf-8\">"
            "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">"
            $"<title>{title}</title>"
            "<!--"
            $"This report's viewer is {Viewer} {ViewerVersion} (https://github.com/stryker-mutator/mutation-testing-elements),"
            "inlined below. Its licence and the licences of the packages it's built from follow."
            ""
            commentSafe notices.Value
            "-->"
            "<script>"
            script
            "</script>"
            "</head>"
            "<body>"
            $"<mutation-test-report-app title-postfix=\"{title}\">"
            "This report needs a browser with JavaScript and custom elements."
            "</mutation-test-report-app>"
            "<script>"
            "const app = document.querySelector('mutation-test-report-app');"
            "const followTheme = () => { document.body.style.backgroundColor = app.themeBackgroundColor; };"
            "app.addEventListener('theme-changed', followTheme);"
            "followTheme();"
            $"app.report = {reportScript};"
            "</script>"
            "</body>"
            "</html>"
            ""
        ]

/// The page for a report. `title` goes after the viewer's own heading and in the browser's tab.
let page (title: string) (report: Report) = pageWith title (Json.script report)
