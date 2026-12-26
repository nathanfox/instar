// Reads one command per line from stdin and answers each with one line on stdout:
//   on <id>     MutantControl.On(id)
//   active      MutantControl.ActiveId
//   cctor       reaches mutant 70 from a static initializer (like an F# module value)
//   lazy <id>   reaches mutant <id> from a Lazy factory
//   lazycctor   reaches mutant 72 from a Lazy factory forced by a static initializer
//   range <a> <b>  MutantControl.On for every id from a up to b (exclusive)
// The process exits when stdin closes, which is when MutantControl writes its coverage file.
string? line;
while ((line = Console.ReadLine()) is not null)
{
    var parts = line.Split(' ');
    var reply = parts[0] switch
    {
        "on" => Instar.MutantControl.On(int.Parse(parts[1])).ToString(),
        "active" => Instar.MutantControl.ActiveId.ToString(),
        "cctor" => CctorSite.Result.ToString(),
        "lazy" => new Lazy<bool>(() => Instar.MutantControl.On(int.Parse(parts[1]))).Value.ToString(),
        "lazycctor" => LazyInCctor.Result.ToString(),
        "range" => Enumerable.Range(int.Parse(parts[1]), int.Parse(parts[2]) - int.Parse(parts[1]))
            .Count(Instar.MutantControl.On).ToString(),
        _ => $"unknown command: {line}",
    };
    Console.WriteLine(reply);
}

/// <summary>A mutant site in a Lazy factory, forced by a static initializer.</summary>
static class LazyInCctor
{
    public static readonly bool Result = new Lazy<bool>(() => Instar.MutantControl.On(72)).Value;
}

/// <summary>A mutant site reached from a static initializer.</summary>
static class CctorSite
{
    public const int Id = 70;
    public static readonly bool Result = Instar.MutantControl.On(Id);
}
