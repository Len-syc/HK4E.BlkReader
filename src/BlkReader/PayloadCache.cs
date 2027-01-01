namespace HK4E.BlkReader;

// Session owns synchronization. Keep one node per cached canonical ID.
internal sealed class PayloadCache
{
    private readonly Dictionary<string, LinkedListNode<Payload>> byId = new();
    private readonly LinkedList<Payload> recent = new();
    private readonly long budget;
    internal long Bytes { get; private set; }

    internal PayloadCache(long budget) => this.budget = budget;

    internal Payload? Find(string id)
    {
        if (!byId.TryGetValue(id, out var node)) return null;
        recent.Remove(node);
        recent.AddFirst(node);
        return node.Value;
    }

    internal void Add(Payload data)
    {
        if (data.Length == 0 || data.Length > budget) return;
        while (Bytes > budget - data.Length)
        {
            var oldest = recent.Last!.Value;
            byId.Remove(oldest.Id);
            recent.RemoveLast();
            Bytes -= oldest.Length;
        }
        byId.Add(data.Id, recent.AddFirst(data));
        Bytes += data.Length;
    }

    internal void Clear()
    {
        byId.Clear();
        recent.Clear();
        Bytes = 0;
    }
}
