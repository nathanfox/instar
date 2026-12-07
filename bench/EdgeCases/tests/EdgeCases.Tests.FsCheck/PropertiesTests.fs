module EdgeCases.Tests.FsCheck.PropertiesTests

open FsCheck.Xunit
open EdgeCases.Core.Properties

[<Property>]
let ``insertSorted keeps a sorted list sorted and adds one element`` (x: int) (xs: int list) =
    let sorted = List.sort xs
    let result = insertSorted x sorted
    result = List.sort (x :: xs)

[<Property>]
let ``dedupe keeps the first occurrence of each element in order`` (xs: int list) =
    let expected =
        xs |> List.fold (fun acc x -> if List.contains x acc then acc else acc @ [ x ]) []
    dedupe xs = expected

[<Property>]
let ``reverse matches List.rev`` (xs: int list) = reverse xs = List.rev xs
