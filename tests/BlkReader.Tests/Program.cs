using HK4E.BlkReader;

int passed = 0;
void Expect(bool condition, string description)
{
    if (!condition) throw new Exception(description);
    Console.WriteLine("PASS " + description);
    passed++;
}

Payload Value(string id) => new(id, () => new MemoryStream(new byte[] { (byte)id[0], 1 }, false));
Location Locate(string key) => new(key.ToLowerInvariant(), "file", key[0] - 'a', 24);
Payload Single(Location item) => Value(item.Id);

var plain = new BlockSource(Locate, Single);
var session = new ReadSession(plain, cacheBytes: 4);
Expect((await session.ReadAsync(Array.Empty<string>())).Length == 0, "empty request");
var ordered = await session.ReadAsync(new[] { "b", "a", "B" });
Expect(ordered.Select(x => x.Id).SequenceEqual(new[] { "b", "a", "b" })
    && session.SingleReads == 2, "canonical aliases, order and duplicates");
using (var a = ordered[0].OpenRead())
using (var b = ordered[2].OpenRead())
    Expect(!a.CanWrite && a.ReadByte() == 'b' && b.Position == 0, "independent read-only streams");

await session.PrefetchAsync(new[] { "b" });
await session.PrefetchAsync(new[] { "c" });
await session.PrefetchAsync(new[] { "b", "a" });
Expect(session.CacheHits == 2 && session.SingleReads == 4 && session.CachedBytes == 4, "byte LRU eviction");
session.ClearCache();
Expect(session.CachedBytes == 0, "clear cache");
var small = new ReadSession(plain, cacheBytes: 1);
await small.PrefetchAsync(new[] { "a" });
Expect(small.CachedBytes == 0, "oversized item bypass");

IEnumerable<Payload> Dense(string block)
{
    yield return Value("other");
    foreach (char id in "cba") yield return Value(id.ToString());
    throw new Exception("Enumerated past last requested payload");
}
var dense = new ReadSession(new BlockSource(Locate, Single, readBlock: Dense));
await dense.PrefetchAsync(new[] { "a", "b", "c" });
Expect(dense.BlockReads == 1 && dense.SingleReads == 0 && dense.CachedBytes == 6,
    "dense block threshold, early exit and no sibling retention");

var sparse = new ReadSession(new BlockSource(k => new Location(k, "file", k[0], 25), Single, readBlock: Dense));
await sparse.PrefetchAsync(new[] { "a", "b", "c" });
Expect(sparse.BlockReads == 0 && sparse.SingleReads == 3, "sparse threshold");

var shared = new ReadSession(new BlockSource(k => new Location(k, "file", 1, 1), Single,
    _ => new[] { Value("a"), Value("b"), Value("c") }, Dense));
await shared.PrefetchAsync(new[] { "a", "b", "c" });
Expect(shared.UnitReads == 1 && shared.BlockReads == 0, "count containers, not files");

var retry = new ReadSession(new BlockSource(Locate, Single, readBlock: _ => new[] { Value("a") }));
try
{
    await retry.PrefetchAsync(new[] { "a", "b", "c" });
    throw new Exception("Partial batch returned successfully.");
}
catch (InvalidDataException) { }
await retry.PrefetchAsync(new[] { "a" });
Expect(retry.SingleReads == 1 && retry.CachedBytes == 2, "failed group can be retried");

using var started = new ManualResetEventSlim();
using var resume = new ManualResetEventSlim();
var concurrent = new ReadSession(new BlockSource(Locate, item =>
{
    started.Set();
    if (!resume.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
    return Single(item);
}), cacheBytes: 0);
var first = concurrent.ReadAsync(new[] { "a" });
if (!started.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
var second = concurrent.ReadAsync(new[] { "A" });
resume.Set();
await Task.WhenAll(first, second);
Expect(concurrent.SingleReads == 1, "concurrent requests share in-flight reads");

int active = 0, peak = 0;
var parallel = new ReadSession(new BlockSource(k => new Location(k, k), item =>
{
    int now = Interlocked.Increment(ref active);
    if (now > 2) throw new Exception("Exceeded concurrency bound");
    Interlocked.Exchange(ref peak, now);
    Thread.Sleep(3);
    Interlocked.Decrement(ref active);
    return Single(item);
}), parallelism: 2);
await parallel.PrefetchAsync(Enumerable.Range(0, 70).Select(i => i.ToString()));
Expect(parallel.SingleReads == 70 && peak <= 2, "bounded workers across prefetch windows");
try
{
    await parallel.PrefetchAsync(new[] { "cancelled" }, new CancellationToken(true));
    throw new Exception("Cancellation ignored");
}
catch (OperationCanceledException) { Expect(parallel.SingleReads == 70, "cancel pending prefetch"); }
Console.WriteLine($"{passed} checks passed.");
