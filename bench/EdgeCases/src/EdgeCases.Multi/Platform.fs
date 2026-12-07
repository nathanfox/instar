/// Multi-targeted (net8.0;net10.0). The test project is net10.0, so only the net10 branch runs.
module EdgeCases.Multi.Platform

let runtimeLabel () =
#if NET10_0_OR_GREATER
    "net10" //@ *=killed
#else
    "older" //@ *=none|nocover
#endif

let scaled (x: int) = x * 4 //@ *=killed
