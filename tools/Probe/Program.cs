using HK4E.BlkReader;
using System.Diagnostics;
using System.Globalization;

if (args.Length < 1)
{
    Console.Error.WriteLine("Probe <cb1.0|0.7.1|2.8.50|3.4.0> [key ...]");
    return 2;
}

#if READERCB10 || READER071 || READER2850 || READER340
string Data(string name) => Path.Combine("local", name, "Data");
#if READER071 || READER2850 || READER340
string Key(int id) => id.ToString(CultureInfo.InvariantCulture);
#endif
BlockSource source;
string[] keys;
switch (args[0])
{
#if READERCB10
    case "cb1.2.0": // Legacy command-line alias.
    case "cb1.0":
    {
        var reader = Hk4e.Assets.ReaderCB10.ReaderCB10.OpenOriginal(Data("ReaderCB10"));
        source = Adapters.From(reader);
        keys = reader.Members.GroupBy(m => m.Block).First(g => g.Count() >= 3)
            .OrderBy(m => m.Size).Take(3).Select(m => m.Name).ToArray();
        break;
    }
#endif
#if READER071
    case "0.7.1":
    {
        var reader = Hk4e.Assets.Reader071.Reader071.OpenOriginal(Data("Reader071"));
        source = Adapters.From(reader);
        keys = reader.Bundles.Where(b => b.IsLocated).GroupBy(b => b.BlockFile)
            .Where(g => g.Count() >= 3 && g.Count() <= 24)
            .OrderBy(g => g.First().Block.Size).First().Take(3).Select(b => Key(b.Id)).ToArray();
        break;
    }
#endif
#if READER2850
    case "2.8.50":
    {
        var reader = Hk4e.Assets.Reader2850.Reader2850.OpenOriginal(Data("Reader2850"));
        source = Adapters.From(reader);
        var containers = reader.Containers.GroupBy(c => c.Block.RelativePath)
            .Where(g => g.Count() >= 3 && g.Count() <= 24 && g.Any(c => c.Files.Count > 1))
            .OrderBy(g => g.First().Block.Size).First().ToArray();
        var pair = containers.First(c => c.Files.Count > 1);
        keys = pair.Files.Take(2).Concat(containers.Where(c => c != pair).Take(2).Select(c => c.Files[0]))
            .Select(f => Key(f.Id)).ToArray();
        break;
    }
#endif
#if READER340
    case "3.4.0":
    {
        var reader = Hk4e.Assets.Reader340.Reader340.OpenOriginal(Data("Reader340"));
        source = Adapters.From(reader);
        var containers = reader.Containers.GroupBy(c => c.Block.RelativePath)
            .Where(g => g.Count() >= 3 && g.Count() <= 24 && g.Any(c => c.Files.Count > 1))
            .OrderBy(g => g.First().Block.Size).First().ToArray();
        var pair = containers.First(c => c.Files.Count > 1);
        keys = pair.Files.Take(2).Concat(containers.Where(c => c != pair).Take(2).Select(c => c.Files[0]))
            .Select(f => Key(f.Id)).ToArray();
        break;
    }
#endif
    default:
        Console.Error.WriteLine("Unknown version or missing reader DLL. See README.md.");
        return 2;
}

if (args.Length > 1) keys = args.Skip(1).ToArray();
else keys = keys.Append(keys[0]).ToArray();
var timer = Stopwatch.StartNew();
var baseline = keys.Select(k => source.ReadOne(source.Resolve(k))).ToArray();
double direct = timer.Elapsed.TotalMilliseconds;
var session = new ReadSession(source);
timer.Restart();
var batch = await session.ReadAsync(keys);
double elapsed = timer.Elapsed.TotalMilliseconds;
timer.Restart();
var again = await session.ReadAsync(keys);
double repeat = timer.Elapsed.TotalMilliseconds;
for (int i = 0; i < keys.Length; i++)
{
    Check(baseline[i], batch[i]);
    Check(baseline[i], again[i]);
}
Console.WriteLine($"{args[0]} OK count={keys.Length} directMs={direct:F2} batchMs={elapsed:F2} " +
    $"repeatMs={repeat:F2} blocks={session.BlockReads} units={session.UnitReads} " +
    $"singles={session.SingleReads} hits={session.CacheHits} bytes={session.CachedBytes}");

#if READER2850 || READER340
if (args.Length == 1 && (args[0] == "2.8.50" || args[0] == "3.4.0"))
{
    var sparse = new ReadSession(source);
    var pair = await sparse.ReadAsync(keys.Take(2));
    Check(baseline[0], pair[0]);
    Check(baseline[1], pair[1]);
    if (sparse.UnitReads != 1) throw new InvalidDataException("Expected a shared container.");
    Console.WriteLine("Shared container OK");
}
#endif
return 0;

static void Check(Payload expected, Payload actual)
{
    if (expected.Id != actual.Id || expected.Length != actual.Length)
        throw new InvalidDataException("ID or length mismatch.");
    using var a = expected.OpenRead();
    using var b = actual.OpenRead();
    Span<byte> left = stackalloc byte[8192];
    Span<byte> right = stackalloc byte[8192];
    int n;
    while ((n = a.Read(left)) > 0)
    {
        b.ReadExactly(right[..n]);
        if (!left[..n].SequenceEqual(right[..n])) throw new InvalidDataException("Content mismatch.");
    }
    if (b.ReadByte() != -1) throw new InvalidDataException("Unexpected trailing bytes.");
}
#else
Console.Error.WriteLine("No reader SDKs found in local/. See README.md.");
return 2;
#endif
