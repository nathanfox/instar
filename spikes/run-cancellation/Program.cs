// M2 T5 spike: does each framework stop a run promptly on $/cancelRequest, and is the server fit for the next run
// after it? Stopping a mutant's run at its first failing test (M2 decision D4, option A) needs both.
//
//   dotnet run --project spikes/run-cancellation -- <test assembly>...
//   dotnet run --project spikes/run-cancellation -- --stop-on-error <a suite of suites/>...
//
// The client's own cancellation gives up on the reply at once, so it can't say when the run has ended. This sends
// $/cancelRequest itself and goes on waiting for the run's reply. For each test application, in one server: a whole
// run; a run cancelled at its first result, three times; and whole runs after each, checked against the first. Results
// that arrive after a run's reply, or with an earlier run's id, are counted as strays; the processor time the process
// uses in the two seconds after the reply says whether tests go on running. With --stop-on-error, no run is cancelled:
// NUnit's StopOnError is set through the VSTest bridge's environment variable, and every test fails in alternate runs.

using System.Diagnostics;
using Microsoft.Testing.Platform.ServerMode.Client.Protocol.ServerMode
;
using Microsoft.Testing.Platform.ServerMode.Client;

var stopOnError = args is ["--stop-on-error", ..];
var switchFile = Path.GetTempFileName();
File.Delete(switchFile);
Console.WriteLine("| Test project | Tests | Whole run | Cancelled at | Run ended after the cancel | How it ended | Results by then | Reported as | Next whole run | Same results | Strays | CPU in the 2 s after |");
Console.WriteLine("|---|---|---|---|---|---|---|---|---|---|---|---|");
foreach (var assembly in stopOnError ? args[1..] : args)
{
    var options = new MtpServerClientOptions { ClientName = "instar-spike", IsStateful = true };
    options.EnvironmentVariables["CANCEL_FAIL"] = switchFile;
    if (stopOnError)
        options.EnvironmentVariables["TESTINGPLATFORM_EXPERIMENTAL_VSTEST_RUNSETTINGS"] =
            "<RunSettings><NUnit><StopOnError>true</StopOnError></NUnit></RunSettings>";
    var process = await MtpServerProcess.StartAsync(assembly, options);
    var client = new MtpServerClient(process.Connection, options);
    var requests = 0; // the connection numbers its requests from 1
    requests++;
    await client.InitializeAsync();

    async Task<Outcome> Run(bool cancel)
    {
        var id = ++requests;
        var finals = new Dictionary<string, string>();
        var runs = new HashSet<Guid>();
        var (ended, strays) = (false, 0);
        TimeSpan? cancelled = null;
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var watch = Stopwatch.StartNew();
        void OnUpdate(object? _, MtpTestNodeUpdateEventArgs e)
        {
            lock (finals)
            {
                runs.Add(e.RunId);
                foreach (var c in e.Changes)
                {
                    if (c.Uid is not { } uid || c.ExecutionState is not { } s || s is "discovered" or "in-progress") continue;
                    if (ended || runs.Count > 1) strays++;
                    finals[uid] = s;
                    first.TrySetResult();
                }
            }
        }

        client.TestNodesUpdated += OnUpdate;
        var run = Task.Run(() => client.RunTestsAsync());
        if (cancel && !stopOnError)
        {
            await Task.WhenAny(first.Task, run);
            cancelled = watch.Elapsed;
            await process.Connection.SendNotificationAsync("$/cancelRequest", new CancelRequestArgs(id), CancellationToken.None);
        }

        var how = "reply";
        if (await Task.WhenAny(run, Task.Delay(TimeSpan.FromMinutes(6))) != run) how = "NO REPLY in 6 min";
        else
            try
            {
                await run;
            }
            catch (MtpServerErrorException e)
            {
                how = $"error {e.Message.Split('\n')[0].Trim()}".Trim();
            }
            catch (MtpServerClientException)
            {
                for (var i = 0; i < 50 && process.ExitCode is null; i++) await Task.Delay(100);
                how = $"PROCESS ENDED, exit code {process.ExitCode}";
                var error = process.GetStandardError();
                Console.Error.WriteLine($"{Path.GetFileNameWithoutExtension(assembly)}: {how}\n{error[..Math.Min(error.Length, 3000)]}");
            }

        var total = watch.Elapsed;
        lock (finals) ended = true;
        var busy = Cpu();
        await Task.Delay(2000);
        busy = Cpu() - busy;
        client.TestNodesUpdated -= OnUpdate;
        lock (finals) return new Outcome(new(finals), total, cancelled, how, strays, busy);
    }

    TimeSpan Cpu()
    {
        try { return Process.GetProcessById(process.ProcessId).TotalProcessorTime; } catch (Exception) { return TimeSpan.Zero; }
    }

    var whole = await Run(cancel: false);
    for (var i = 0; i < 3; i++)
    {
        if (stopOnError) File.WriteAllText(switchFile, "");
        var stopped = await Run(cancel: true);
        File.Delete(switchFile);
        var died = stopped.How.StartsWith("PROCESS");
        var next = died ? new Outcome([], TimeSpan.Zero, null, "", 0, TimeSpan.Zero) : await Run(cancel: false);
        var states = string.Join(", ", stopped.Finals.GroupBy(f => f.Value).Select(g => $"{g.Key} {g.Count()}"));
        var same = next.Finals.Count == whole.Finals.Count && next.Finals.All(f => whole.Finals.GetValueOrDefault(f.Key) == f.Value);
        Console.WriteLine($"| {Path.GetFileNameWithoutExtension(assembly)} | {whole.Finals.Count} | {Ms(whole.Total)} | {(stopped.Cancelled is { } at ? Ms(at) : "not")} | "
                          + $"**{Ms(stopped.Total - (stopped.Cancelled ?? TimeSpan.Zero))}** | {stopped.How} | {stopped.Finals.Count} | {states} | {Ms(next.Total)} | "
                          + $"{(same ? "yes" : $"NO: {next.Finals.Count} results")} | {stopped.Strays + next.Strays} | {Ms(stopped.Busy)} |");
        if (died) break;
    }

    try { await client.ExitAsync().WaitAsync(TimeSpan.FromSeconds(10)); } catch (Exception) { }
    client.Dispose();
    process.Dispose();
}

static string Ms(TimeSpan t) => $"{t.TotalMilliseconds:F0} ms";

internal sealed record Outcome(Dictionary<string, string> Finals, TimeSpan Total, TimeSpan? Cancelled, string How, int Strays, TimeSpan Busy);
