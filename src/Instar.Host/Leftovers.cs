namespace Instar.Host;

/// <summary>
/// When each test project's leftovers check moved files aside, shared by the projects of a run. They watch the same
/// sources, so one project's check can move what another project's cut-off run left there, and that project's own check
/// then finds nothing, though its tests may have failed because of the file meanwhile.
/// </summary>
public sealed class MovedAside
{
    private readonly object _gate = new();
    private readonly List<(object By, DateTime At)> _moves = [];

    internal void Add(object by)
    {
        lock (_gate) _moves.Add((by, DateTime.UtcNow));
    }

    /// <summary>Whether a project other than <paramref name="by" /> moved files aside since <paramref name="since" /> (UTC).</summary>
    internal bool ByOthersSince(object by, DateTime since)
    {
        lock (_gate) return _moves.Exists(m => !ReferenceEquals(m.By, by) && m.At >= since);
    }
}

/// <summary>
/// Files that tests leave behind when their process is stopped in the middle (a crash, a time limit), which a later run
/// would find: FSharpLint's InvalidConfig writes a broken configuration file among the sources and deletes it at its end,
/// so a run cut off in between would fail every run after it, and kill every mutant falsely (M2 T7).
/// </summary>
/// <remarks>
/// Only files that weren't there when the project's run began, written since the run that was cut off, are ever touched,
/// only once the tests have failed with no mutant active, and they're moved into Instar's folder, not deleted: a file
/// the user adds meanwhile looks the same. A file that was there before is never changed back: the project then gives no
/// further verdict (<see cref="Changed" /> says which). Folders of build output, hidden version control and packages
/// among the sources aren't watched; the test application's own folder is watched whole.
/// </remarks>
internal sealed class Leftovers
{
    private static readonly HashSet<string> Skipped =
        new(["bin", "obj", "node_modules", ".git", ".hg", ".svn", ".vs", ".idea"], StringComparer.OrdinalIgnoreCase);

    // Hidden files are watched (dot files on Unix); links aren't followed.
    private static readonly EnumerationOptions All = new()
    { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    /// <summary>A file changed this often with the tests still passing is one they write to each time.</summary>
    private const int WrittenEachTime = 3;

    /// <summary>File systems keep times as coarse as 2 s.</summary>
    private static readonly TimeSpan Slack = TimeSpan.FromSeconds(2);

    private readonly object _gate = new();
    private readonly string _testFolder;
    private readonly string? _sourceRoot;
    private readonly string? _outputFolder;
    private readonly string _aside;
    private readonly Action<string> _log;
    private readonly MovedAside _moved;
    private readonly HashSet<string> _folders = [];
    private readonly Dictionary<string, (DateTime Written, long Length)> _before;
    private readonly HashSet<(string Folder, string Extension)> _harmless = [];
    private readonly Dictionary<string, int> _rewritten = []; // how often the tests passed with a file that had changed
    private int _moves;

    /// <summary>Records the files there now.</summary>
    /// <param name="testFolder">The test application's folder.</param>
    /// <param name="sourceRoot">The user's sources, if known.</param>
    /// <param name="outputFolder">Instar's folder, left out of the sources.</param>
    /// <param name="aside">Where files are moved to.</param>
    /// <param name="log">Receives files that can't be moved.</param>
    /// <param name="moved">Where the run's test projects record what they move aside (null: this project alone).</param>
    public Leftovers(string testFolder, string? sourceRoot, string? outputFolder, string aside, Action<string> log,
        MovedAside? moved = null)
    {
        _moved = moved ?? new MovedAside();
        _testFolder = Path.GetFullPath(testFolder);
        _sourceRoot = sourceRoot is null ? null : Path.GetFullPath(sourceRoot);
        _outputFolder = outputFolder is null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(outputFolder));
        _aside = aside;
        _log = log;
        _before = [];
        foreach (var file in Files(_folders)) _before[file.FullName] = (file.LastWriteTimeUtc, file.Length);
    }

    /// <summary>
    /// The files added since <paramref name="since" /> (UTC) that are still there, but for kinds found harmless (see
    /// <see cref="Accept" />).
    /// </summary>
    public IReadOnlyList<string> Since(DateTime since)
    {
        lock (_gate)
            return Files().Where(f => !_before.ContainsKey(f.FullName) && !_harmless.Contains(Kind(f)) &&
                                      (f.CreationTimeUtc >= since - Slack || f.LastWriteTimeUtc >= since - Slack))
                .Select(f => f.FullName).Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>Those of the sources only, relative to their folder: for telling the user.</summary>
    public IReadOnlyList<string> AmongSources(DateTime since) =>
        _sourceRoot is null
            ? []
            : Since(since).Where(f => !IsUnder(f, _testFolder))
                .Select(f => Path.GetRelativePath(_sourceRoot, f).Replace('\\', '/')).ToList();

    /// <summary>
    /// Takes the files as they are now for how they should be: the tests pass with them. Files added are then harmless,
    /// and so are later ones like them (the same extension in the same folder, or in new ones below it), so a suite that
    /// writes a log with a new name each run isn't checked after every mutant that is cut off; nor, after a
    /// few times, is one that writes to the same file each run, which is then no longer watched.
    /// </summary>
    public void Accept()
    {
        lock (_gate)
        {
            var now = Files().ToList();
            foreach (var file in now)
                if (!_before.TryGetValue(file.FullName, out var was)) _harmless.Add(Kind(file));
                else if (was != (file.LastWriteTimeUtc, file.Length)) _rewritten[file.FullName] = _rewritten.GetValueOrDefault(file.FullName) + 1;
            _before.Clear();
            foreach (var file in now) _before[file.FullName] = (file.LastWriteTimeUtc, file.Length);
        }
    }

    private (string Folder, string Extension) Kind(FileInfo file)
    {
        var folder = file.DirectoryName!;
        while (!_folders.Contains(folder) && Path.GetDirectoryName(folder) is { } parent) folder = parent;
        return (folder, file.Extension);
    }

    /// <summary>
    /// Moves the files added since <paramref name="since" /> into Instar's folder, with the folders that leaves empty
    /// removed. Returns those moved; one that can't be is logged.
    /// </summary>
    public IReadOnlyList<string> MoveAside(DateTime since)
    {
        lock (_gate)
        {
            var moved = new List<string>();
            var found = Since(since);
            if (found.Count == 0) return moved;
            var to = Path.Combine(_aside, (++_moves).ToString());
            foreach (var file in found)
            {
                var (root, part) = _sourceRoot is not null && !IsUnder(file, _testFolder)
                    ? (_sourceRoot, "sources")
                    : (_testFolder, "tests");
                var target = Path.Combine(to, part, Path.GetRelativePath(root, file));
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Move(file, target);
                    moved.Add(file);
                    RemoveEmpty(Path.GetDirectoryName(file)!);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    _log($"  can't move {file}, left by a test that was cut off: {e.Message}");
                }
            }

            if (moved.Count > 0)
            {
                _log($"  moved to {to}: {string.Join(", ", moved)}");
                _moved.Add(this);
            }

            return moved;
        }
    }

    /// <summary>
    /// The files there at the start, or when last accepted, that have changed or gone since: what the tests did, or the
    /// user.
    /// </summary>
    public IReadOnlyList<string> Changed()
    {
        lock (_gate)
        {
            var now = Files().ToDictionary(f => f.FullName, f => (f.LastWriteTimeUtc, f.Length));
            return _before.Where(b => _rewritten.GetValueOrDefault(b.Key) < WrittenEachTime && (!now.TryGetValue(b.Key, out var file) || file != b.Value))
                .Select(b => b.Key).Order(StringComparer.Ordinal).ToList();
        }
    }

    /// <summary>
    /// Whether another test project of the run moved files aside since <paramref name="since" /> (UTC): they may have been
    /// left by this project's tests.
    /// </summary>
    public bool MovedByOthersSince(DateTime since) => _moved.ByOthersSince(this, since);

    /// <summary>Whether one of those <see cref="Changed" /> was written since then (UTC).</summary>
    public bool ChangedSince(DateTime since) => Changed().Any(f => File.GetLastWriteTimeUtc(f) >= since - Slack);

    /// <summary>The first few files' names for a message, with how many more.</summary>
    public static string Names(IReadOnlyCollection<string> files) =>
        string.Join(", ", files.Take(3).Select(f => Path.GetFileName(f))) + (files.Count > 3 ? $" and {files.Count - 3} more" : "");

    private void RemoveEmpty(string folder)
    {
        while (!_folders.Contains(folder) && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
        {
            Directory.Delete(folder);
            if (Path.GetDirectoryName(folder) is not { } parent) return;
            folder = parent;
        }
    }

    private static bool IsUnder(string path, string folder) =>
        path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    /// <summary>The files watched, adding the folders walked to <paramref name="folders" />.</summary>
    private IEnumerable<FileInfo> Files(HashSet<string>? folders = null)
    {
        var pending = new Stack<(DirectoryInfo Folder, bool Sources)>();
        var tests = new DirectoryInfo(_testFolder);
        if (tests.Exists) pending.Push((tests, false));
        if (_sourceRoot is not null) pending.Push((new DirectoryInfo(_sourceRoot), true));
        while (pending.TryPop(out var at))
        {
            folders?.Add(at.Folder.FullName);
            foreach (var entry in Entries(at.Folder))
                if (entry is FileInfo file)
                {
                    yield return file;
                }
                else if (entry is DirectoryInfo folder && !(at.Sources && IsSkipped(folder)))
                {
                    pending.Push((folder, at.Sources));
                }
        }
    }

    private bool IsSkipped(DirectoryInfo folder) =>
        Skipped.Contains(folder.Name) || folder.FullName == _outputFolder || folder.FullName == _testFolder;

    // A folder or file can go while it's being read: tests run meanwhile.
    private static List<FileSystemInfo> Entries(DirectoryInfo folder)
    {
        try
        {
            return folder.EnumerateFileSystemInfos("*", All).Where(e => e.Exists).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
