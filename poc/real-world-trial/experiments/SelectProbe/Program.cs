// SelectProbe <test.dll> [filter...]: discovers the tests, prints every property of the first two nodes, then runs
// (a) all tests, (b) the first test by uid, (c) each graph filter given, and reports how many results each returned.
using System.Text.Json;
using System.Reflection;
using Microsoft.Testing.Platform.ServerMode.Client;
using Microsoft.Testing.Platform.ServerMode.Client.Protocol.Extensions.Messages;

var tests = Path.GetFullPath(args[0]);
var options = new MtpServerClientOptions { ClientName = "instar-probe", IsStateful = true };
using var process = await MtpServerProcess.StartAsync(tests, options);
using var client = new MtpServerClient(process.Connection, options);
await client.InitializeAsync();

var nodes = new List<IReadOnlyDictionary<string, object?>>();
void OnDiscover(object? _, MtpTestNodeUpdateEventArgs e) { lock (nodes) foreach (var c in e.Changes) if ((string?)c.Node.GetValueOrDefault("node-type") == "action" || c.Node.ContainsKey("execution-state")) nodes.Add(c.Node); }
client.TestNodesUpdated += OnDiscover;
await client.DiscoverTestsAsync();
client.TestNodesUpdated -= OnDiscover;
Console.WriteLine($"discovered {nodes.Count} nodes");
foreach (var n in nodes.Take(2)) Console.WriteLine(JsonSerializer.Serialize(n));

async Task<int> Count(string label, Func<Task> run)
{
    var finals = new Dictionary<string, string>();
    void OnUpdate(object? _, MtpTestNodeUpdateEventArgs e)
    {
        foreach (var c in e.Changes)
            if (c.Uid is { } uid && c.Node.GetValueOrDefault("execution-state") is { } s && s.ToString() is not ("in-progress" or "discovered"))
                { lock (finals) finals[uid] = s.ToString()!; if (s.ToString() is "failed" or "error") Console.WriteLine("  failed node: " + JsonSerializer.Serialize(c.Node)[..Math.Min(1500, JsonSerializer.Serialize(c.Node).Length)]); }
    }
    client.TestNodesUpdated += OnUpdate;
    try { await run(); } catch (Exception ex) { Console.WriteLine($"{label}: {ex.GetType().Name}: {ex.Message}"); }
    client.TestNodesUpdated -= OnUpdate;
    Console.WriteLine($"{label}: {finals.Count} results {string.Join(",", finals.Values.GroupBy(v => v).Select(g => $"{g.Key}={g.Count()}"))}");
    return finals.Count;
}

await Count("all", () => client.RunTestsAsync());
var first = (string)nodes[0]["uid"]!.ToString()!;
await Count($"uid {first}", () => client.RunTestsAsync([first]));
// The client's RunTestsAsync(uids) sends nodes whose display name is the uid. Send the real display name instead,
// through the client's private RunCoreAsync (the client sources are compiled into this assembly).
var runCore = typeof(MtpServerClient).GetMethod("RunCoreAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
var named = new List<TestNode> { new() { Uid = new TestNodeUid(first), DisplayName = nodes[0]["display-name"]!.ToString()! } };
await Count($"uid+display-name {first}", () => (Task)runCore.Invoke(client, [named, null, CancellationToken.None])!);
// The VSTest bridge turns a GUID uid into `Id=<guid>` (which YoloDev's Expecto adapter can't evaluate: it supports
// FullyQualifiedName and DisplayName only) but any other uid into `FullyQualifiedName=<uid>`. So pass the name.
var fqn = nodes[0]["display-name"]!.ToString()!;
await Count($"fqn-as-uid '{fqn}'", () => client.RunTestsAsync([fqn]));
foreach (var f in args.Skip(1)) await Count($"filter {f}", () => client.RunTestsWithFilterAsync(f));
await client.ExitAsync();
