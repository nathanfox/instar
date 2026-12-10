/// The JSON Schema for instar.json, embedded in this assembly so the tool can write it out for editors.
module Instar.Config.Schema

open System.IO
open System.Reflection

let text () =
    use stream =
        Assembly.GetExecutingAssembly().GetManifestResourceStream("Instar.Config.instar.schema.json")

    use reader = new StreamReader(stream)
    reader.ReadToEnd()
