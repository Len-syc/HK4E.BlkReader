namespace HK4E.BlkReader;

/// <summary>Id is the canonical key. A unit is one bundle or container inside a block.</summary>
public sealed class Location
{
    public string Id { get; }
    public string Block { get; }
    public int Unit { get; }
    public int UnitsInBlock { get; }

    public Location(string id, string block, int unit = 0, int unitsInBlock = 1)
    {
        Id = id;
        Block = block;
        Unit = unit;
        UnitsInBlock = unitsInBlock;
    }
}

/// <summary>The factory must open a new read-only stream at position zero on every call.</summary>
public sealed class Payload
{
    public string Id { get; }
    public long Length { get; }
    private readonly Func<Stream> open;

    public Payload(string id, Func<Stream> open)
    {
        Id = id;
        this.open = open;
        using var stream = open();
        Length = stream.Length;
    }

    public Stream OpenRead() => open();
}

/// <summary>Bind one immutable catalog. Different blocks may be read concurrently.</summary>
public sealed class BlockSource
{
    public Func<string, Location> Resolve { get; }
    public Func<Location, Payload> ReadOne { get; }
    public Func<int, IEnumerable<Payload>>? ReadUnit { get; }
    public Func<string, IEnumerable<Payload>>? ReadBlock { get; }

    public BlockSource(Func<string, Location> resolve, Func<Location, Payload> readOne,
        Func<int, IEnumerable<Payload>>? readUnit = null,
        Func<string, IEnumerable<Payload>>? readBlock = null)
    {
        Resolve = resolve;
        ReadOne = readOne;
        ReadUnit = readUnit;
        ReadBlock = readBlock;
    }
}
