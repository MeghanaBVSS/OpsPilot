namespace OpsPilot.Domain.Rules;

/// <summary>A → B means A depends on B. Input order breaks ties between equivalent paths.</summary>
public sealed class DependencyGraph
{
    private readonly Dictionary<Guid, List<Guid>> _dependencies = [];
    private readonly Dictionary<Guid, List<Guid>> _dependents = [];

    public DependencyGraph(IEnumerable<(Guid ServiceId, Guid DependsOnServiceId)> edges)
    {
        foreach (var (service, dependency) in edges)
        {
            Add(_dependencies, service, dependency);
            Add(_dependents, dependency, service);
        }
    }

    private static void Add(Dictionary<Guid, List<Guid>> adjacency, Guid from, Guid to)
    {
        if (!adjacency.TryGetValue(from, out var neighbors))
            adjacency[from] = neighbors = [];
        neighbors.Add(to);
    }

    public sealed class Visit(Guid serviceId, Visit? parent)
    {
        public Guid ServiceId { get; } = serviceId;
        public Visit? Parent { get; } = parent;
        public int Depth { get; } = (parent?.Depth ?? -1) + 1;

        // BFS parents point toward the failed service, in the original dependency direction.
        public IEnumerable<Guid> PathToRoot()
        {
            for (Visit? step = this; step != null; step = step.Parent)
                yield return step.ServiceId;
        }
    }

    /// <summary>Reverse BFS. First discovery gives the minimum number of edges.</summary>
    public IEnumerable<Visit> FindDependents(Guid failedServiceId, CancellationToken token = default)
    {
        var seen = new HashSet<Guid> { failedServiceId };
        var queue = new Queue<Visit>();
        queue.Enqueue(new Visit(failedServiceId, null));

        while (queue.TryDequeue(out var current))
        {
            token.ThrowIfCancellationRequested();
            if (!_dependents.TryGetValue(current.ServiceId, out var neighbors))
                continue;

            foreach (var id in neighbors)
            {
                if (!seen.Add(id)) continue;
                var next = new Visit(id, current);
                queue.Enqueue(next);
                yield return next;
            }
        }
    }

    public bool WouldCreateCycle(Guid serviceId, Guid dependsOnServiceId, CancellationToken token = default)
        => Explore(dependsOnServiceId, token).Any(step => step.ServiceId == serviceId);

    public bool HasCycle(CancellationToken token = default)
        => Walk(_dependencies.Keys, token).Any(step => step.BackEdge);

    /// <summary>Forward DFS discovery tree, including the root at depth zero.</summary>
    public IEnumerable<Visit> Explore(Guid root, CancellationToken token = default)
        => Walk([root], token).Where(step => !step.BackEdge).Select(step => step.Visit);

    private IEnumerable<(Visit Visit, bool BackEdge)> Walk(IEnumerable<Guid> roots, CancellationToken token)
    {
        var seen = new HashSet<Guid>();
        var active = new HashSet<Guid>();
        // Each frame remembers where to resume the parent's adjacency list after a child finishes.
        var stack = new Stack<(Visit Visit, int Index)>();
        foreach (var root in roots)
        {
            if (!seen.Add(root)) continue;
            var start = new Visit(root, null);
            active.Add(root);
            stack.Push((start, 0));
            yield return (start, false);

            while (stack.TryPop(out var frame))
            {
                token.ThrowIfCancellationRequested();
                var (current, index) = frame;
                if (!_dependencies.TryGetValue(current.ServiceId, out var neighbors)
                    || index == neighbors.Count)
                {
                    active.Remove(current.ServiceId);
                    continue;
                }

                stack.Push((current, index + 1));
                var next = neighbors[index];
                if (active.Contains(next))
                {
                    // Only an edge to an active ancestor closes a directed cycle.
                    yield return (current, true);
                }
                else if (seen.Add(next))
                {
                    var child = new Visit(next, current);
                    active.Add(next);
                    stack.Push((child, 0));
                    yield return (child, false);
                }
            }
        }
    }
}
