// M2 T4 spike: does each framework report a test's result as it finishes, through Microsoft.Testing.Platform's server
// mode, or only at the end of the run? Stall detection (M2 decision D3, option B) needs results as they finish.
//
//   dotnet run --project spikes/result-streaming -- <test assembly>...
//   dotnet run --project spikes/result-streaming -- --hang <a suite of suites/>...
//
// For each test application: starts one server, runs the whole suite twice in it (the second run is what a warm
// mutant's run is like), and records when each update arrives. Prints how the results spread over the run, the longest
// silence between two results, the slowest test as the framework times it, and how many tests run at once. With --hang,
// runs the suite once with its last test hanging, for 12 seconds, and prints when each finished test's result arrived.

using System.Diagnostics;
using Microsoft.Testing.Platform.ServerMode.Client;

if (args is ["--hang", ..])
{
    foreach (var assembly in args.Skip(1)) await Hang(assembly);
    return;
}

Console.WriteLine("| Test project | Run | Tests | Total | First result | Results in the last 5% of the run | Longest silence between results | ...with no update of any kind | Slowest test (its own time) | `in-progress` reported | Most at once |");
Console.WriteLine("|---|---|---|---|---|---|---|---|---|---|---|");
foreach (var assembly in args)
{
    var options = new MtpServerClientOptions { ClientName = "instar-spike", IsStateful = true };
    var process = await MtpServerProcess.StartAsync(assembly, options);
    var client = new MtpServerClient(process.Connection, options);
    await client.InitializeAsync();
    for (var i = 1; i <= 2; i++)
    {
        var watch = new Stopwatch();
        var finals = new Dictionary<string, TimeSpan>();
        var updates = new List<TimeSpan>();
        var running = new HashSet<string>();
        var (started, most, slowest) = (0, 0, 0.0);
        void OnUpdate(object? _, MtpTestNodeUpdateEventArgs e)
        {
            var at = watch.Elapsed;
            lock (finals)
            {
                updates.Add(at);
                foreach (var c in e.Changes)
                {
                    if (c.Uid is not { } uid || c.ExecutionState is not { } state || state == "discovered") continue;
                    if (state == "in-progress")
                    {
                        started++;
                        running.Add(uid);
                        most = Math.Max(most, running.Count);
                        continue;
                    }

                    running.Remove(uid);
                    finals[uid] = at;
                    if (c.Node.TryGetValue("time.duration-ms", out var d) && double.TryParse(d?.ToString(), out var ms))
                        slowest = Math.Max(slowest, ms);
                }
            }
        }

        client.TestNodesUpdated += OnUpdate;
        watch.Start();
        await client.RunTestsAsync();
        var total = watch.Elapsed;
        client.TestNodesUpdated -= OnUpdate;
        lock (finals)
        {
            var order = finals.Values.Order().ToList();
            var late = order.Count(t => t > total * 0.95);
            Console.WriteLine($"| {Path.GetFileNameWithoutExtension(assembly)} | {i} | {finals.Count} | {Ms(total)} | "
                              + $"{(order.Count > 0 ? Ms(order[0]) : "none")} | {(order.Count > 0 ? 100 * late / order.Count : 0)}% | {Ms(Gap(order, total))} | "
                              + $"{Ms(Gap(updates.Order().ToList(), total))} | {(slowest > 0 ? $"{slowest:F0} ms" : "not reported")} | {started} | {most} |");
        }
    }

    try { await client.ExitAsync().WaitAsync(TimeSpan.FromSeconds(10)); } catch (Exception) { }
    client.Dispose();
    process.Dispose();
}

static async Task Hang(string assembly)
{
    var options = new MtpServerClientOptions { ClientName = "instar-spike", IsStateful = true };
    options.EnvironmentVariables["STREAM_HANG"] = "1";
    var process = await MtpServerProcess.StartAsync(assembly, options);
    var client = new MtpServerClient(process.Connection, options);
    await client.InitializeAsync();
    var watch = new Stopwatch();
    var arrivals = new List<string>();
    client.TestNodesUpdated += (_, e) =>
    {
        lock (arrivals)
            foreach (var c in e.Changes)
                if (c.ExecutionState is { } s && s != "discovered")
                    arrivals.Add($"{c.DisplayName?.Split('.')[^1]} {s} {watch.Elapsed.TotalSeconds:F1}");
    };
    watch.Start();
    var run = Task.Run(() => client.RunTestsAsync());
    _ = run.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
    await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(12)));
    lock (arrivals)
        Console.WriteLine($"- **{Path.GetFileNameWithoutExtension(assembly)}** ({(run.IsCompleted ? "the run ENDED" : "still hanging")}): {string.Join("; ", arrivals)}");
    client.Dispose();
    process.Dispose();
}

// The longest wait for the next arrival, the waits before the first and after the last included.
static TimeSpan Gap(List<TimeSpan> order, TimeSpan total) =>
    order.Prepend(TimeSpan.Zero).Zip(order.Append(total), (a, b) => b - a).Max();

static string Ms(TimeSpan t) => $"{t.TotalMilliseconds:F0} ms";
