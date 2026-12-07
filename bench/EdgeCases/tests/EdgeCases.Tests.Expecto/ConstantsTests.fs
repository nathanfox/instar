module EdgeCases.Tests.Expecto.ConstantsTests

open Expecto
open EdgeCases.Core.Constants

[<Tests>]
let tests =
    testList "Constants" [
        test "retryAllowed" {
            Expect.isTrue (retryAllowed 2) "2"
            Expect.isFalse (retryAllowed 3) "3"
        }
        test "isGreeting" {
            Expect.isTrue (isGreeting "hello") "hello"
            Expect.isFalse (isGreeting "hi") "hi"
        }
        test "levelName" {
            Expect.equal (levelName Level.Low) "low" "low"
            Expect.equal (levelName Level.High) "high" "high"
            Expect.equal (levelName (enum<Level> 99)) "unknown" "unknown"
        }
        test "charKind" {
            for c in [ 'a'; 'e'; 'i'; 'o'; 'u' ] do
                Expect.equal (charKind c) "vowel" (string c)
            Expect.equal (charKind ' ') "space" "space"
            Expect.equal (charKind 'x') "other" "x"
        }
        test "statusText" {
            Expect.equal (statusText 200) "ok" "200"
            Expect.equal (statusText 404) "not found" "404"
            Expect.equal (statusText 500) "other" "500"
        }
    ]
