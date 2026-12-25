namespace SchedulerCore.Domain;

public static class DependencyGraph
{
    // Keep the original order among tasks that become ready together.
    public static List<T> Order<T>(IEnumerable<T> nodes, Func<T, IEnumerable<T>> predecessors) where T : notnull
    {
        return TryOrder(nodes, predecessors) ?? throw new InvalidDataException("Duplicate, missing or cyclic dependency");
    }

    public static List<T>? TryOrder<T>(IEnumerable<T> nodes, Func<T, IEnumerable<T>> predecessors) where T : notnull
    {
        var successors = new Dictionary<T, HashSet<T>>();
        foreach (var n in nodes)
        {
            if (!successors.TryAdd(n, new HashSet<T>()))
                return null;
        }
        var counts = new Dictionary<T, int>();
        foreach (var node in successors.Keys)
        {
            counts[node] = 0;
            foreach (var source in predecessors(node))
            {
                if (!successors.TryGetValue(source, out var next) || !next.Add(node))
                    return null;
                counts[node]++;
            }
        }
        var ready = new Queue<T>(counts.Keys.Where(n => counts[n] == 0));
        var result = new List<T>();
        while (ready.TryDequeue(out var node))
        {
            result.Add(node);
            foreach (var child in successors[node])
                if (--counts[child] == 0) ready.Enqueue(child);
        }
        if (result.Count != counts.Count) return null;
        return result;
    }
}
