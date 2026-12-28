module Instar.Cli.Tests.FollowTests

open System
open System.Collections.Generic
open System.Diagnostics
open System.Threading
open Xunit
open Instar.Host
open Instar.Cli

let private snapshot (ids: int list) processes =
    ProjectSnapshot(
        Nullable DateTime.UtcNow,
        false,
        ResizeArray
            [
                for id in ids -> PlannedMutant(id, CostClass.Warm, TimeSpan.FromSeconds 2.0, TimeSpan.FromSeconds 2.0)
            ],
        Dictionary [ for id in ids -> KeyValuePair(id, TimeSpan.FromSeconds 2.0) ],
        Dictionary(),
        processes,
        processes
    )

[<Fact>]
let ``a few mutants' scope runs the whole suite for each, where that's cheaper than mapping every test`` () =
    let before: Follow.Fixed =
        {
            Coverage = 10.0
            WarmBaseline = 5.0
            TestMap = 60.0
            FreshMap = 0.0
        }

    let time ids =
        let range, count =
            Follow.scopeTime
                1
                20.0
                [ before, snapshot [ 1..100 ] 1 ]
                {
                    Name = "some"
                    Mutants = Set.ofList ids
                }

        Assert.Equal(List.length ids, count)
        range.Point

    // Builds and coverage, then one run of the suite instead of the map, then the mutant.
    Assert.Equal(20.0 + 10.0 + 5.0 + 2.0, time [ 7 ], 3)
    Assert.Equal(20.0 + 10.0 + 60.0 + 200.0, time [ 1..100 ], 3)
    // Coverage tells that nothing is reached.
    Assert.Equal(30.0, time [], 3)

[<Theory>]
[<InlineData(60.0, 60.2, "60 s")>]
[<InlineData(50.0, 70.0, "60 s (50 s to 70 s)")>]
let ``a range is given only when there is one`` (low: float, high: float, text: string) =
    Assert.Equal(text, Follow.rangeText 60.0 low high)

[<Fact>]
let ``nothing is estimated while a project's costs aren't known, and watching ends when asked`` () =
    use ended = new CancellationTokenSource()
    let said = ResizeArray<string>()
    let mutable made = 0

    let following =
        Follow.projects
            said.Add
            false
            2
            (Stopwatch.StartNew())
            [ ProjectProgress() ]
            (fun _ -> made <- made + 1)
            ended.Token

    Assert.False(following.Wait 1500)
    ended.Cancel()
    // It ends at once, as soon as the thread pool runs it: a minute, as a loaded Windows runner took over 5 s (M5 T3).
    Assert.True(
        following.Wait(TimeSpan.FromMinutes 1.0),
        $"thread pool: {ThreadPool.ThreadCount} threads, {ThreadPool.PendingWorkItemCount} items waiting"
    )

    Assert.Empty said
    Assert.Equal(0, made)

[<Fact>]
let ``an estimate is made even when the projects end before it's looked for`` () =
    use ended = new CancellationTokenSource()
    let progress = ProjectProgress()
    progress.End()
    ended.Cancel()
    let mutable made = 0

    Follow.projects ignore true 2 (Stopwatch.StartNew()) [ progress ] (fun _ -> made <- made + 1) ended.Token
    |> _.Wait()

    Assert.Equal(1, made)

[<Fact>]
let ``a project with nothing to run is complete at once`` () =
    use ended = new CancellationTokenSource()
    let progress = ProjectProgress()
    progress.End()
    use made = new ManualResetEventSlim()

    let following =
        Follow.projects
            ignore
            false
            2
            (Stopwatch.StartNew())
            [ progress ]
            (fun c ->
                Assert.Equal(c.Estimate.After, c.Estimate.High)
                made.Set())
            ended.Token

    // The first look is half a second in. A minute, as on a loaded machine a timer can be 10 seconds late (Windows CI,
    // 2026-12-27).
    Assert.True(
        made.Wait(TimeSpan.FromMinutes 1.0),
        $"thread pool: {ThreadPool.ThreadCount} threads, {ThreadPool.PendingWorkItemCount} items waiting"
    )

    ended.Cancel()
    following.Wait()
