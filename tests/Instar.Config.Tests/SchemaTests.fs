module Instar.Config.Tests.SchemaTests

open System.Text.Json
open Xunit
open Instar.Config

let private schema = lazy (JsonDocument.Parse(Schema.text ()).RootElement)

// Every property in the schema as (dotted path, type), walking nested objects.
let rec private properties (prefix: string) (element: JsonElement) =
    [
        for p in element.GetProperty("properties").EnumerateObject() do
            let path = prefix + p.Name
            path, p.Value.GetProperty("type").GetString()

            if p.Value.TryGetProperty("properties") |> fst then
                yield! properties (path + ".") p.Value
    ]

[<Fact>]
let ``the schema lists exactly the keys the parser accepts, with the same types`` () =
    Assert.Equal<(string * string) list>(List.sort ConfigFile.keys, List.sort (properties "" schema.Value))

[<Fact>]
let ``the schema's defaults are the code's defaults`` () =
    let defaultOf (path: string) =
        let element =
            path.Split '.'
            |> Array.fold (fun (e: JsonElement) part -> e.GetProperty("properties").GetProperty(part)) schema.Value

        element.GetProperty("default")

    Assert.Equal(Settings.defaultThresholds.High, (defaultOf "thresholds.high").GetInt32())
    Assert.Equal(Settings.defaultThresholds.Low, (defaultOf "thresholds.low").GetInt32())
    Assert.Equal(Settings.defaultThresholds.Break, (defaultOf "thresholds.break").GetInt32())
    Assert.Equal(Settings.defaultTimeouts.BaselineSeconds, (defaultOf "timeouts.baselineSeconds").GetInt32())
    Assert.Equal(Settings.defaultTimeouts.ExtraSeconds, (defaultOf "timeouts.extraSeconds").GetInt32())
    Assert.Equal(Settings.DefaultOutput, (defaultOf "output").GetString())
    Assert.Equal(Settings.DefaultConfiguration, (defaultOf "configuration").GetString())

[<Fact>]
let ``the schema forbids keys it doesn't list`` () =
    Assert.False(schema.Value.GetProperty("additionalProperties").GetBoolean())
