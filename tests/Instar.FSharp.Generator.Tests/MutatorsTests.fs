module Instar.FSharp.Generator.Tests.MutatorsTests

open Xunit
open Instar.FSharp.Generator

[<Fact>]
let ``the registry names PoC 2's eleven mutators and M6's, each described`` () =
    Assert.Equal(11, Mutators.classic.Count)
    Assert.True(Mutators.classic.IsSubsetOf Mutators.names)

    Assert.Equal<Set<string>>(
        set [ "Empty"; "Format"; "List"; "Numeric"; "StringMethod" ],
        Mutators.names - Mutators.classic
    )

    Assert.All(Mutators.all, fun m -> Assert.False(System.String.IsNullOrWhiteSpace m.Description))

[<Fact>]
let ``every operator belongs to a registered mutator`` () =
    for op in Mutators.operatorReplacements.Keys do
        Assert.Contains(Mutators.operatorMutator op, Mutators.names)

[<Fact>]
let ``every arithmetic replacement has a compiled name for the operand-type filter`` () =
    for op in Mutators.arithmeticOperators do
        Assert.True(Mutators.compiledName.ContainsKey op)

        for replacement in Mutators.operatorReplacements[op] do
            Assert.True(Mutators.compiledName.ContainsKey replacement)

[<Fact>]
let ``module function swaps go both ways for each pair`` () =
    for KeyValue(name, replacement) in Mutators.moduleFunctionReplacements do
        if
            replacement.Contains '.'
            && not (name.EndsWith ".truncate" || name.EndsWith ".sum")
        then
            Assert.Equal(Some name, Mutators.moduleFunctionReplacements.TryFind replacement)

[<Fact>]
let ``string method and enum argument swaps go both ways for each pair`` () =
    for KeyValue(name, replacement) in Mutators.stringMethodSwaps do
        Assert.Equal(Some name, Mutators.stringMethodSwaps.TryFind replacement)

    for KeyValue(name, (enum, replacement)) in Mutators.enumArgumentSwaps do
        Assert.Equal(Some(enum, name), Mutators.enumArgumentSwaps.TryFind replacement)
