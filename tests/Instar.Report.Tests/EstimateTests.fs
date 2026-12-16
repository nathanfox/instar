/// Pricing the mutants left from those that have run (M2 decision D6). tools/estimate-check replays real runs.
module Instar.Report.Tests.EstimateTests

open System
open System.Collections.Generic
open Xunit
open Instar.Host
open Instar.Report

/// A mutant expected to take this many seconds, or an incident's.
let private mutant id cost (expected: float) (incident: float) =
    PlannedMutant(id, cost, TimeSpan.FromSeconds expected, TimeSpan.FromSeconds incident)

let private times (each: (int * float) list) =
    Dictionary(
        each
        |> List.map (fun (id, seconds) -> KeyValuePair(id, TimeSpan.FromSeconds seconds))
    )

let private project mutants finished running warmServers processes =
    ProjectSnapshot(
        Nullable DateTime.UtcNow,
        false,
        ResizeArray(mutants: PlannedMutant list),
        times finished,
        times running,
        warmServers,
        processes
    )

/// A hundred mutants of 10 s, 60 s when they hang.
let private hundred = [ for id in 1..100 -> mutant id CostClass.Warm 10.0 60.0 ]

let private close (expected: float) (actual: float) =
    Assert.InRange(actual, 0.9 * expected, 1.1 * expected)

[<Fact>]
let ``what ordinary mutants took prices the rest`` () =
    // Half of their tests' time: 50 left at 5 s, and a few hangs not ruled out.
    let left =
        Estimate.remaining 1 [ project hundred [ for id in 1..50 -> id, 5.0 ] [] 1 1 ]

    Assert.InRange(left.Point, 250.0, 275.0)
    Assert.True(left.Low < left.Point && left.Point < left.High)

[<Fact>]
let ``hangs seen are expected among the rest, and widen the range`` () =
    let quiet = [ for id in 1..50 -> id, 5.0 ]
    let hangs = quiet |> List.map (fun (id, t) -> id, (if id % 5 = 0 then 60.0 else t))
    let without = Estimate.remaining 1 [ project hundred quiet [] 1 1 ]
    let left = Estimate.remaining 1 [ project hundred hangs [] 1 1 ]
    // About a fifth of 50 at 60 s, the others at 5 s; a little less, as hangs were thought rarer to begin with.
    Assert.InRange(left.Point, 680.0, 810.0)
    Assert.True(left.High - left.Point > without.High - without.Point)

[<Fact>]
let ``slow mutants still running count, so the quick ones beside them don't set the price`` () =
    // Five killed at once, five surviving: their full time is still to come. (A hang costs little more here.)
    let suite = [ for id in 1..100 -> mutant id CostClass.Warm 10.0 12.0 ]
    let killed = [ for id in 1..5 -> id, 0.1 ]
    let surviving = [ for id in 6..10 -> id, 3.0 ]
    let left = Estimate.remaining 1 [ project suite killed surviving 1 1 ]
    let blind = Estimate.remaining 1 [ project suite killed [] 1 1 ]
    Assert.True(left.Point > 1.5 * blind.Point, $"{left.Point} against {blind.Point}")

[<Fact>]
let ``a mutant that has only just begun says little`` () =
    let suite = [ for id in 1..100 -> mutant id CostClass.Fresh 100.0 120.0 ]

    let at (seconds: float) =
        (Estimate.remaining 1 [ project suite [] [ 1, seconds; 2, seconds ] 1 1 ]).Point

    let none = (Estimate.remaining 1 [ project suite [] [] 1 1 ]).Point
    close none (at 1.0)
    // Two that have outlived the kills look like survivors.
    Assert.True(at 60.0 > 1.1 * none)

[<Fact>]
let ``with every mutant run, nothing is left`` () =
    let left =
        Estimate.remaining 4 [ project hundred [ for id in 1..100 -> id, 5.0 ] [] 4 4 ]

    Assert.Equal(0.0, left.High)
    Assert.True(Estimate.isEnough 100.0 1.0 left)

[<Fact>]
let ``a project that ended has nothing left, though it stopped without every verdict`` () =
    let ended =
        ProjectSnapshot(Nullable DateTime.UtcNow, true, ResizeArray hundred, times [ 1, 5.0 ], times [], 1, 1)

    Assert.Equal(0.0, (Estimate.remaining 1 [ ended ]).Point)

    let other = project hundred [ for id in 1..50 -> id, 5.0 ] [] 1 1
    Assert.Equal((Estimate.remaining 1 [ other ]).Point, (Estimate.remaining 1 [ ended; other ]).Point)

[<Fact>]
let ``the longest project sets the time, or the processes they share`` () =
    let quiet = [ for id in 1..50 -> id, 5.0 ]

    let wide processes =
        project hundred quiet [] processes processes

    let one = (Estimate.remaining 8 [ wide 1 ]).Point
    // One that runs one process at a time isn't helped by the others' being free.
    close one (Estimate.remaining 8 [ wide 1; wide 8 ]).Point
    // Four that could each use all eight share them.
    Assert.InRange((Estimate.remaining 8 [ wide 8; wide 8; wide 8; wide 8 ]).Point, 0.45 * one, 0.65 * one)

[<Fact>]
let ``a narrower scope costs its own mutants only, those already run included`` () =
    let finished = [ for id in 1..50 -> id, 5.0 ]
    let projects = [ project hundred finished [] 1 1 ]
    close 50.0 (Estimate.scope 1 (fun id -> id <= 10) projects).Point
    Assert.InRange((Estimate.scope 1 (fun id -> id > 90) projects).Point, 45.0, 60.0)
    Assert.Equal(0.0, (Estimate.scope 1 (fun _ -> false) projects).High)

[<Fact>]
let ``costs: what a mutant took, or should take, over the projects that run it`` () =
    let costs =
        Estimate.costs
            [
                project hundred [ for id in 1..50 -> id, 5.0 ] [] 1 1
                project [ mutant 1 CostClass.Fresh 4.0 20.0 ] [ 1, 4.0 ] [] 1 1
            ]

    Assert.Equal(9.0, costs[1], 6)
    Assert.Equal(5.0, costs[2], 6)
    Assert.InRange(costs[100], 4.5, 6.0)

[<Fact>]
let ``calibration ends with a narrow range, or after two minutes, or 5% of a long run`` () =
    let range point half : Estimate.Range =
        {
            Point = point
            Low = point - half
            High = point + half
        }

    Assert.False(Estimate.isEnough 100.0 20.0 (range 100.0 10.0)) // too soon
    Assert.True(Estimate.isEnough 100.0 30.0 (range 100.0 40.0)) // 40 s of 200
    Assert.False(Estimate.isEnough 100.0 60.0 (range 100.0 60.0))
    Assert.True(Estimate.isEnough 100.0 120.0 (range 100.0 60.0))
    Assert.False(Estimate.isEnough 400.0 120.0 (range 7000.0 4000.0))
    Assert.True(Estimate.isEnough 400.0 370.0 (range 7000.0 4000.0))

[<Fact>]
let ``on made-up suites, the mutants' time is mostly within 30%, and within its range as often as it says`` () =
    let outcomes =
        [
            for seed in 1..200 do
                let random = Random seed
                let hangs = 0.02 + 0.1 * random.NextDouble()
                let share = 0.2 + 0.6 * random.NextDouble()

                let suite =
                    [
                        for id in 1..600 do
                            let expected = 0.5 + 10.0 * random.NextDouble() ** 3.0

                            let cost =
                                if random.NextDouble() < hangs then
                                    expected + 40.0
                                else
                                    expected * share * 2.0 * random.NextDouble()

                            mutant id CostClass.Warm expected (expected + 40.0), cost
                    ]

                let ran, left = suite |> List.splitAt 120
                let truth = left |> List.sumBy snd

                let estimate =
                    Estimate.remaining
                        1
                        [
                            project (suite |> List.map fst) (ran |> List.map (fun (m, c) -> m.Id, c)) [] 1 1
                        ]

                abs (estimate.Point / truth - 1.0), estimate.Low <= truth && truth <= estimate.High
        ]

    let within = outcomes |> List.filter (fun (e, _) -> e <= 0.3) |> List.length
    let inRange = outcomes |> List.filter snd |> List.length
    // Of the mutants' time alone: the part of a run that's already known makes the whole nearer.
    Assert.True(within >= 150, $"{within} of 200 within 30%%")
    Assert.InRange(inRange, 140, 195)

[<Theory>]
[<InlineData(0.4, "0 s")>]
[<InlineData(89.0, "89 s")>]
[<InlineData(90.0, "1.5 min")>]
[<InlineData(754.0, "13 min")>]
[<InlineData(3599.0, "1 h")>]
[<InlineData(5100.0, "1 h 25 min")>]
let ``durations read as people say them`` (seconds: float, text: string) =
    Assert.Equal(text, Estimate.duration seconds)

[<Fact>]
let ``hotspots: the bindings whose mutants cost the most, dearest first`` () =
    let costs =
        [
            "A.fs", "parse", 30.0
            "A.fs", "parse", 20.0
            "B.fs", "parse", 10.0
            "A.fs", "print", 39.5
            "A.fs", "tiny", 0.5
        ]

    let found = Hotspots.find 2 costs

    Assert.Equal<string list>(
        [
            "  50%  50 s  A.fs: parse (2 mutants)"
            "  40%  40 s  A.fs: print (1 mutant)"
        ],
        Hotspots.lines found
    )

    Assert.Equal<string list>(
        [ "  100%  5 s  A.fs: (top level) (1 mutant)" ],
        Hotspots.lines (Hotspots.find 1 [ "A.fs", "", 5.0 ])
    )

    // Under 1% isn't worth a line.
    Assert.Equal(3, (Hotspots.find 10 costs).Length)
    Assert.Empty(Hotspots.find 10 [])
