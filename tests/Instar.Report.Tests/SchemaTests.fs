/// The JSON report against the mutation-testing report schema (3.9.0, vendored in schema/).
module Instar.Report.Tests.SchemaTests

open System
open System.IO
open NJsonSchema
open Xunit
open Instar.Report
open Instar.Report.Model
open Instar.Report.Tests.Sample

let private schema =
    lazy
        (JsonSchema
            .FromJsonAsync(
                File.ReadAllText(
                    Path.Combine(AppContext.BaseDirectory, "schema", "mutation-testing-report-schema.json")
                )
            )
            .Result)

/// The schema's complaints about a JSON text, one per line.
let errors (json: string) =
    schema.Value.Validate json |> Seq.map string |> List.ofSeq

[<Fact>]
let ``a report with every field validates`` () = Assert.Empty(errors (Json.text full))

[<Fact>]
let ``an empty report validates`` () =
    Assert.Empty(errors (Json.text (empty Sample.thresholds)))

[<Fact>]
let ``the script form validates too`` () = Assert.Empty(errors (Json.script full))

[<Fact>]
let ``the validator rejects what the schema forbids`` () =
    // Without this, a validator that accepted everything would pass the tests above.
    let text = Json.text full
    Assert.NotEmpty(errors (text.Replace("\"Survived\"", "\"Lived\"")))
    Assert.NotEmpty(errors (text.Replace("\"line\": 2", "\"line\": 0")))
    Assert.NotEmpty(errors (text.Replace("\"schemaVersion\": \"2\"", "\"schemaVersion\": \"3\"")))
    Assert.NotEmpty(errors (text.Replace("\"mutatorName\"", "\"mutator\"")))
