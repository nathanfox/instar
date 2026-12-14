// M2 T3 spike: can each framework's tests be grouped (class, fixture, Expecto list) from what Microsoft.Testing.Platform's
// server mode reports, and can a fresh server run one group's tests by selector?
//
//   dotnet run --project spikes/test-groups -- <test assembly>...
//
// For each test application: discovers its tests in server mode, prints the node properties the framework reports,
// groups the tests three ways (location.namespace + location.type, the parent node, the display name's prefix), then
// starts a second, fresh server and runs one group's tests by uid (by display name if uids select nothing).

using System.Diagnostics;
using Microsoft.Testing.Platform.ServerMode.Client;

foreach (var assembly in args)
{
    Console.WriteLine($"## {Path.GetFileNameWithoutExtension(assembly)}");
    Console.WriteLine();
    var nodes = await Discover(assembly);
    var actions = nodes.Values.Where(n => n.Get("node-type") is "action" or null).ToList();
    Console.WriteLine($"- **Tests discovered:** {actions.Count}");
    var keys = actions.SelectMany(n => n.Props.Keys).Distinct().Order().ToList();
    Console.WriteLine($"- **Node properties:** {string.Join(", ", keys.Select(k => $"`{k}`"))}");
    foreach (var n in actions.Take(2))
        Console.WriteLine($"- **Example:** {string.Join("; ", n.Props.Where(kv => kv.Key != "execution-state").Select(kv => $"{kv.Key}={Short(kv.Value)}"))}");

    var byType = Groups(actions, n => n.Get("location.type") is { } t ? $"{n.Get("location.namespace")}.{t}" : null);
    var byParent = Groups(actions, n => n.Parent);
    var byPrefix = Groups(actions, n => n.Name is { } d && Cut(d) is { } p ? p : null);
    Console.WriteLine($"- **Groups:** by location.type {Describe(byType, actions.Count)}; by parent {Describe(byParent, actions.Count)}; by display-name prefix {Describe(byPrefix, actions.Count)}");

    var best = new[] { ("location.type", byType), ("parent", byParent), ("prefix", byPrefix) }
        .FirstOrDefault(g => g.Item2.Count > 1 && g.Item2.Values.Sum(v => v.Count) == actions.Count);
    if (best.Item2 is null)
    {
        Console.WriteLine("- **Fresh group run:** no grouping covers every test");
        Console.WriteLine();
        continue;
    }

    var group = best.Item2.OrderBy(g => Math.Abs(g.Value.Count - 3)).First();
    var uids = group.Value.Select(n => n.Uid).ToList();
    var (ran, launch, run) = await RunFresh(assembly, uids);
    var how = "uid";
    if (ran.Count == 0)
    {
        (ran, launch, run) = await RunFresh(assembly, group.Value.Select(n => n.Name!).ToList());
        how = "display name";
    }

    var states = ran.GroupBy(kv => kv.Value).Select(g => $"{g.Key} {g.Count()}");
    var exact = ran.Keys.ToHashSet().SetEquals(uids);
    Console.WriteLine($"- **Fresh group run** (grouped by {best.Item1}, group `{group.Key}`, {uids.Count} tests, selected by {how}): {ran.Count} results ({string.Join(", ", states)}), {(exact ? "exactly the group's uids" : "NOT exactly the group's uids")}; launch {launch.TotalMilliseconds:F0} ms, run {run.TotalMilliseconds:F0} ms");
    Console.WriteLine();
}

static string? Cut(string name)
{
    // Expecto: "list/sub/test"; xUnit-style: "Namespace.Type.Method".
    var slash = name.LastIndexOf('/');
    if (slash > 0) return name[..slash];
    var dot = name.LastIndexOf('.');
    return dot > 0 ? name[..dot] : null;
}

static string Short(object? v) => v?.ToString() is { } s ? (s.Length > 70 ? s[..70] + "…" : s) : "null";

static Dictionary<string, List<Node>> Groups(List<Node> nodes, Func<Node, string?> key)
{
    var groups = new Dictionary<string, List<Node>>();
    foreach (var n in nodes)
        if (key(n) is { } k)
            (groups.TryGetValue(k, out var l) ? l : groups[k] = []).Add(n);
    return groups;
}

static string Describe(Dictionary<string, List<Node>> g, int total)
{
    var covered = g.Values.Sum(v => v.Count);
    return g.Count == 0 ? "none" : $"{g.Count} groups over {covered} of {total} tests (largest {g.Values.Max(v => v.Count)})";
}

static async Task<(MtpServerProcess, MtpServerClient)> Launch(string assembly)
{
    var options = new MtpServerClientOptions { ClientName = "instar-spike", IsStateful = true };
    var process = await MtpServerProcess.StartAsync(assembly, options);
    var client = new MtpServerClient(process.Connection, options);
    await client.InitializeAsync();
    return (process, client);
}

static async Task<Dictionary<string, Node>> Discover(string assembly)
{
    var (process, client) = await Launch(assembly);
    var nodes = new Dictionary<string, Node>();
    client.TestNodesUpdated += (_, e) =>
    {
        lock (nodes)
            foreach (var c in e.Changes)
                if (c.Uid is { } uid)
                    nodes[uid] = new Node(uid, c.DisplayName, c.ParentUid,
                        c.Node.ToDictionary(kv => kv.Key, kv => kv.Value));
    };
    await client.DiscoverTestsAsync();
    await Stop(process, client);
    return nodes;
}

static async Task<(Dictionary<string, string>, TimeSpan, TimeSpan)> RunFresh(string assembly, List<string> selectors)
{
    var watch = Stopwatch.StartNew();
    var (process, client) = await Launch(assembly);
    var launch = watch.Elapsed;
    var finals = new Dictionary<string, string>();
    client.TestNodesUpdated += (_, e) =>
    {
        lock (finals)
            foreach (var c in e.Changes)
                if (c.Uid is { } uid && c.ExecutionState is { } s && s is not ("in-progress" or "discovered"))
                    finals[uid] = s;
    };
    watch.Restart();
    await client.RunTestsAsync(selectors);
    var run = watch.Elapsed;
    await Stop(process, client);
    return (finals, launch, run);
}

static async Task Stop(MtpServerProcess process, MtpServerClient client)
{
    try { await client.ExitAsync().WaitAsync(TimeSpan.FromSeconds(10)); } catch (Exception) { }
    client.Dispose();
    process.Dispose();
}

internal sealed record Node(string Uid, string? Name, string? Parent, Dictionary<string, object?> Props)
{
    public string? Get(string key) => Props.TryGetValue(key, out var v) ? v?.ToString() : null;
}
