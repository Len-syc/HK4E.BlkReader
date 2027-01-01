namespace HK4E.BlkReader;

public sealed class ReadSession
{
    private readonly BlockSource source;
    private readonly SemaphoreSlim slots;
    private readonly PayloadCache cache;
    private readonly Dictionary<string, TaskCompletionSource<Payload>> pending = new();
    private readonly object sync = new();
    private long cacheHits, blocks, units, singles;

    public long CacheHits { get { lock (sync) return cacheHits; } }
    public long CachedBytes { get { lock (sync) return cache.Bytes; } }
    public long BlockReads => Interlocked.Read(ref blocks);
    public long UnitReads => Interlocked.Read(ref units);
    public long SingleReads => Interlocked.Read(ref singles);

    public ReadSession(BlockSource source, long cacheBytes = 64L << 20, int parallelism = 2)
    {
        if (cacheBytes < 0) throw new ArgumentOutOfRangeException(nameof(cacheBytes));
        if (parallelism < 1) throw new ArgumentOutOfRangeException(nameof(parallelism));
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        slots = new SemaphoreSlim(parallelism, parallelism);
        cache = new PayloadCache(cacheBytes);
    }

    public void ClearCache() { lock (sync) cache.Clear(); }

    public async Task<Payload[]> ReadAsync(IEnumerable<string> keys)
    {
        // Finish resolving before reserving work so a bad key cannot strand pending requests.
        var items = keys.Select(source.Resolve).ToArray();
        var fresh = new List<Location>();
        var results = new Task<Payload>[items.Length];
        var batch = new Dictionary<string, Task<Payload>>();
        lock (sync)
        {
            for (int i = 0; i < items.Length; ++i)
            {
                var item = items[i];
                if (!batch.TryGetValue(item.Id, out var task))
                {
                    var hit = cache.Find(item.Id);
                    if (hit != null)
                    {
                        cacheHits++;
                        task = Task.FromResult(hit);
                    }
                    else
                    {
                        if (!pending.TryGetValue(item.Id, out var completion))
                        {
                            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
                            pending.Add(item.Id, completion);
                            fresh.Add(item);
                        }
                        task = completion.Task;
                    }
                    batch.Add(item.Id, task);
                }
                results[i] = task;
            }
        }
        foreach (var group in fresh.GroupBy(x => x.Block))
            _ = RunGroupAsync(group.ToArray());

        return await Task.WhenAll(results).ConfigureAwait(false);
    }

    // Bound the number of results retained by the caller while warming a large catalog.
    // Cancellation does not abort work shared with another request.
    public async Task PrefetchAsync(IEnumerable<string> keys, CancellationToken token = default)
    {
        var window = new List<string>(64);
        foreach (var key in keys)
        {
            token.ThrowIfCancellationRequested();
            window.Add(key);
            if (window.Count < 64) continue;
            await ReadAsync(window).ConfigureAwait(false);
            window.Clear();
        }
        token.ThrowIfCancellationRequested();
        if (window.Count != 0) await ReadAsync(window).ConfigureAwait(false);
    }

    private async Task RunGroupAsync(Location[] group)
    {
        await slots.WaitAsync().ConfigureAwait(false);
        try
        {
            var found = await Task.Run(() => Load(group)).ConfigureAwait(false);
            lock (sync)
            {
                foreach (var entry in group)
                {
                    var value = found[entry.Id];
                    cache.Add(value);
                    pending[entry.Id].SetResult(value);
                    pending.Remove(entry.Id);
                }
            }
        }
        catch (Exception error)
        {
            lock (sync)
            {
                foreach (var entry in group)
                    if (pending.Remove(entry.Id, out var completion))
                        completion.TrySetException(error);
            }
        }
        finally { slots.Release(); }
    }

    private Dictionary<string, Payload> Load(Location[] group)
    {
        var found = new Dictionary<string, Payload>();
        var units = group.GroupBy(x => x.Unit).ToArray();
        var n = units.Length;
        if (source.ReadBlock != null && n >= 3 && (n * 8L >= group[0].UnitsInBlock || n >= 12))
        {
            Interlocked.Increment(ref blocks);
            Collect(source.ReadBlock(group[0].Block), group, found);
        }
        else
        {
            foreach (var unit in units)
            {
                if (source.ReadUnit != null && unit.Count() > 1)
                {
                    Interlocked.Increment(ref this.units);
                    Collect(source.ReadUnit(unit.Key), unit, found);
                    continue;
                }
                foreach (var entry in unit)
                {
                    Interlocked.Increment(ref singles);
                    var value = source.ReadOne(entry);
                    if (value.Id != entry.Id) throw new InvalidDataException("Unexpected payload ID.");
                    found.Add(entry.Id, value);
                }
            }
        }
        return found;
    }

    private static void Collect(IEnumerable<Payload> sequence, IEnumerable<Location> requested,
        Dictionary<string, Payload> found)
    {
        var missing = new HashSet<string>(requested.Select(x => x.Id));
        foreach (var value in sequence)
        {
            if (!missing.Remove(value.Id)) continue;
            found.Add(value.Id, value);
            if (missing.Count == 0) return;
        }
        throw new InvalidDataException($"Source omitted {missing.Count} requested item(s).");
    }
}
