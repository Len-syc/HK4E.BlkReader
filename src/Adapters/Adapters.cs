using System.Globalization;
#if READER2850
using R2850 = Hk4e.Assets.Reader2850;
#endif
#if READER340
using R340 = Hk4e.Assets.Reader340;
#endif

namespace HK4E.BlkReader;

public static class Adapters
{
    private static string Key(int id) => id.ToString(CultureInfo.InvariantCulture);

#if READERCB10
    public static BlockSource From(Hk4e.Assets.ReaderCB10.IReaderCB10 reader)
    {
        if (!reader.IsOriginal) throw new ArgumentException("Use OpenOriginal for CB1.0.");
        return new BlockSource(key =>
        {
            var member = reader.Resolve(key);
            return new Location(member.Name, member.Block);
        }, item =>
        {
            var data = reader.Load(item.Id);
            return new Payload(data.Member.Name, data.OpenPayload);
        });
    }
#endif

#if READER071
    public static BlockSource From(Hk4e.Assets.Reader071.IReader071 reader)
    {
        Payload Wrap(Hk4e.Assets.Reader071.BundleData data) => new(Key(data.Bundle.Id), data.OpenPayload);
        return new BlockSource(key =>
        {
            var b = reader.Resolve(key);
            if (!b.IsLocated) throw new FileNotFoundException($"Bundle {b.Id} has no block.");
            return new Location(Key(b.Id), b.BlockFile, b.Id, reader.InBlock(b.BlockFile).Count);
        },
        item => Wrap(reader.Load(item.Id)),
        readBlock: block => reader.LoadBlock(block).Select(Wrap));
    }
#endif

#if READER2850
    public static BlockSource From(R2850.IReader2850 reader)
    {
        Payload Wrap(R2850.FileData data) => new(Key(data.File.Id), data.OpenPayload);
        return new BlockSource(key =>
        {
            var f = int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out int id)
                ? reader.ResolveFile(id) : reader.Resolve(key);
            return new Location(Key(f.Id), f.Block.RelativePath, f.Container.Id, f.Block.ContainerCount);
        },
        item => Wrap(reader.Load(reader.ResolveFile(int.Parse(item.Id, CultureInfo.InvariantCulture)))),
        unit => reader.LoadContainer(unit).Files.Select(Wrap),
        block => reader.LoadBlock(block).SelectMany(c => c.Files).Select(Wrap));
    }
#endif

#if READER340
    public static BlockSource From(R340.IReader340 reader)
    {
        Payload Wrap(R340.FileData data) => new(Key(data.File.Id), data.OpenPayload);
        return new BlockSource(key =>
        {
            var f = int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out int id)
                ? reader.ResolveFile(id) : reader.Resolve(key);
            return new Location(Key(f.Id), f.Block.RelativePath, f.Container.Id, f.Block.ContainerCount);
        },
        item => Wrap(reader.Load(reader.ResolveFile(int.Parse(item.Id, CultureInfo.InvariantCulture)))),
        unit => reader.LoadContainer(unit).Files.Select(Wrap),
        block => reader.LoadBlock(block).SelectMany(c => c.Files).Select(Wrap));
    }
#endif
}
