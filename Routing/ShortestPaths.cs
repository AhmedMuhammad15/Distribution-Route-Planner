using System;
using System.Diagnostics;

namespace RoutePlanner.Routing;

// Each trip owns its weights, search results and timing.
internal sealed class ShortestPaths
{
    internal const long Infinity = long.MaxValue / 4;
    private readonly int[][] weights;
    internal long PathCandidatesScanned { get; private set; }

    internal ShortestPaths(int[,] matrix)
    {
        int count = matrix.GetLength(0);
        weights = new int[count][];
        for (int from = 0; from < count; from++)
        {
            weights[from] = new int[count];
            for (int to = 0; to < count; to++)
            {
                int value = matrix[from, to];
                if (value < -1)
                    throw new ArgumentException("Distances must be nonnegative, with -1 reserved for a missing connection.");
                weights[from][to] = value;
            }
        }
    }

    internal sealed record SourcePaths(long[] Distance, int[] Previous);
    internal sealed record AllPaths(long[][] Distance, int[][] Next);

    internal SourcePaths Dijkstra(int source)
    {
        int count = weights.Length;
        long[] distance = new long[count];
        int[] previous = new int[count];
        bool[] settled = new bool[count];
        for (int i = 0; i < count; i++)
        {
            distance[i] = Infinity;
            previous[i] = -1;
        }
        distance[source] = 0;

        for (int step = 0; step < count; step++)
        {
            int from = -1;
            long nearest = Infinity;
            for (int i = 0; i < count; i++)
            {
                if (!settled[i] && distance[i] < nearest)
                {
                    from = i;
                    nearest = distance[i];
                }
            }
            if (from < 0) break;
            settled[from] = true;

            int[] edges = weights[from];
            PathCandidatesScanned += count;
            for (int to = 0; to < count; to++)
            {
                int cost = edges[to];
                if (settled[to] || cost < 0) continue;
                long proposed = nearest + cost;
                if (proposed < distance[to])
                {
                    distance[to] = proposed;
                    previous[to] = from;
                }
            }
        }

        return new SourcePaths(distance, previous);
    }

    internal AllPaths FloydWarshall()
    {
        int count = weights.Length;
        long[][] distance = new long[count][];
        int[][] next = new int[count][];
        for (int from = 0; from < count; from++)
        {
            distance[from] = new long[count];
            next[from] = new int[count];
            for (int to = 0; to < count; to++)
            {
                int edge = weights[from][to];
                distance[from][to] = from == to ? 0 : edge < 0 ? Infinity : edge;
                next[from][to] = distance[from][to] == Infinity ? -1 : to;
            }
        }

        for (int via = 0; via < count; via++)
        {
            long[] onward = distance[via];
            for (int from = 0; from < count; from++)
            {
                long[] row = distance[from];
                long prefix = row[via];
                if (from == via || prefix == Infinity) continue;
                PathCandidatesScanned += count;
                int[] steps = next[from];
                int firstStep = steps[via];
                for (int to = 0; to < count; to++)
                {
                    long candidate = prefix + onward[to];
                    if (candidate < row[to])
                    {
                        row[to] = candidate;
                        steps[to] = firstStep;
                    }
                }
            }
        }

        return new AllPaths(distance, next);
    }
}

// Reuse each source row within this trip so repeated lookups do not rerun Dijkstra.
internal sealed class LegCosts
{
    private readonly ShortestPaths paths;
    private readonly ShortestPaths.SourcePaths?[] local;
    private readonly ShortestPaths.AllPaths? all;
    private readonly int count;
    private readonly Stopwatch algorithmTimer = new();

    internal TimeSpan AlgorithmDuration => algorithmTimer.Elapsed;
    internal int DijkstraSearches { get; private set; }
    internal int FloydPasses => all is null ? 0 : 1;
    internal long PathCandidatesScanned => paths.PathCandidatesScanned;

    internal LegCosts(int[,] matrix, bool floyd)
    {
        count = matrix.GetLength(0);
        paths = new ShortestPaths(matrix);
        local = new ShortestPaths.SourcePaths?[count];
        if (floyd)
        {
            algorithmTimer.Start();
            all = paths.FloydWarshall();
            algorithmTimer.Stop();
        }
    }

    private ShortestPaths.SourcePaths Row(int from)
    {
        if (local[from] is { } existing) return existing;
        algorithmTimer.Start();
        var row = paths.Dijkstra(from);
        algorithmTimer.Stop();
        DijkstraSearches++;
        local[from] = row;
        return row;
    }

    internal long Distance(int from, int to) =>
        all is null ? Row(from).Distance[to] : all.Distance[from][to];

    internal RouteLeg BuildLeg(int from, int to)
    {
        long metres = Distance(from, to);
        if (metres == ShortestPaths.Infinity)
            throw new ArgumentException("A required leg has no path in the selected graph.");

        int[] buffer = new int[count];
        int size = 0;
        bool reverse = all is null;
        int current = reverse ? to : from;
        int target = reverse ? from : to;
        int[]? previous = reverse ? Row(from).Previous : null;
        while (true)
        {
            if (current < 0 || size >= count)
                throw new InvalidOperationException("Shortest path reconstruction did not reach its endpoint.");
            buffer[size++] = current;
            if (current == target) break;
            current = reverse ? previous![current] : all!.Next[current][to];
        }

        int[] path = new int[size];
        for (int i = 0; i < size; i++) path[i] = buffer[reverse ? size - 1 - i : i];
        return new RouteLeg(from, to, metres, path);
    }
}
