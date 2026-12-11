module Instar.Report.Tests.HtmlTests

open System
open System.Security.Cryptography
open System.Text
open System.Text.Json
open System.Text.RegularExpressions
open Xunit
open Instar.Report
open Instar.Report.Tests.Sample

/// The vendored bundle's SHA-256: mutation-testing-elements 3.9.0's dist/mutation-test-elements.js, unchanged.
[<Literal>]
let BundleSha256 =
    "751fb010242b0b44e32d84fe7fe0b9ff1da182823b94f59f5c52b001fcfc163b"

let private page = lazy (Html.page "Instar <&> \"report\"" full)

[<Fact>]
let ``the inlined bundle is the published one`` () =
    let hash =
        SHA256.HashData(Encoding.UTF8.GetBytes Html.bundle.Value)
        |> Convert.ToHexStringLower

    Assert.Equal(BundleSha256, hash)

[<Fact>]
let ``the bundle can sit in a script element`` () =
    Assert.DoesNotContain("<script", Html.bundle.Value.ToLowerInvariant())
    Assert.DoesNotContain("</script", Html.bundle.Value.ToLowerInvariant())

[<Fact>]
let ``the page loads nothing from elsewhere`` () =
    let html = page.Value
    // Every script is inline; no stylesheet, image, frame or font is linked.
    Assert.Empty(Regex.Matches(html, @"<script[^>]*\ssrc\s*=", RegexOptions.IgnoreCase))
    Assert.Empty(Regex.Matches(html, @"<(link|img|iframe|object|embed)\b", RegexOptions.IgnoreCase))
    Assert.Empty(Regex.Matches(html, @"@import|url\(\s*['""]?https?:", RegexOptions.IgnoreCase))
    Assert.Equal(1, Regex.Matches(html, Regex.Escape Html.bundle.Value).Count)

[<Fact>]
let ``the page has exactly the elements it writes, whatever the source text`` () =
    // The bundle is checked on its own (Prism's grammars hold "<!--" in regular expressions, harmlessly).
    let html = page.Value.Replace(Html.bundle.Value, "")
    // The sample's source holds "</script>", "<script>" and "<!--": escaped, none of them may reach the HTML.
    Assert.Equal(2, Regex.Matches(html, "<script>").Count)
    Assert.Equal(2, Regex.Matches(html, "</script>").Count)
    Assert.Equal(1, Regex.Matches(html, "<!--").Count)
    Assert.Equal(1, Regex.Matches(html, "-->").Count)

[<Fact>]
let ``the title is escaped`` () =
    Assert.Contains("<title>Instar &lt;&amp;&gt; &quot;report&quot;</title>", page.Value)
    Assert.Contains("title-postfix=\"Instar &lt;&amp;&gt; &quot;report&quot;\"", page.Value)

[<Fact>]
let ``the page carries the report as JSON`` () =
    let m = Regex.Match(page.Value, @"app\.report = (?<json>.*);\n</script>\n</body>")
    Assert.True(m.Success)
    Assert.Equal(Json.script full, m.Groups["json"].Value)

    Assert.Equal(
        Sample.source,
        JsonDocument
            .Parse(m.Groups["json"].Value)
            .RootElement.GetProperty("files")
            .GetProperty("src/Lib/Lib.fs")
            .GetProperty("source")
            .GetString()
    )

[<Fact>]
let ``the page carries the viewer's licence and notices`` () =
    let notice =
        Regex.Match(page.Value, "<!--(?<text>.*?)-->", RegexOptions.Singleline).Groups["text"].Value

    Assert.Contains("mutation-testing-elements 3.9.0", notice)
    Assert.Contains("Apache License", notice)
    Assert.Contains("Version 2.0, January 2004", notice)
    Assert.Contains("BSD 3-Clause License", notice)
    Assert.Contains("Copyright (c) 2012 Lea Verou", notice)
    Assert.Contains("Copyright (c) Tailwind Labs, Inc.", notice)
    Assert.DoesNotContain("--", notice)
