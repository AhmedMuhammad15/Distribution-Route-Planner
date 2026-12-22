using System;

namespace RoutePlanner.Routing;

public sealed record VisitRule(string Kind, int Before, int After);
public sealed record RouteLeg(int From, int To, long Metres, int[] Path);
public readonly record struct RouteComplexity(bool FixedOrder, int VertexCount, int FreeGroups,
    int DijkstraSearches, int FloydPasses)
{
    public long CompleteOrdersEvaluated { get; init; }
    public long OrderBranchesPruned { get; init; }
    public long HeuristicCandidatesScored { get; init; }
    public int HeuristicSelections { get; init; }
    public long PathCandidatesScanned { get; init; }
    public long LowerBoundMetres { get; init; }
}
public sealed record PlannedRoute(int[] ServiceOrder, RouteLeg[] Legs, long TotalMetres, bool IsExact)
{
    public RouteComplexity Complexity { get; init; }
    public RouteLeg? AdditionalReturn { get; init; }
    public TimeSpan AlgorithmDuration { get; init; }
}

public static class RouteEngine
{
    public const int ExactOrderLimit = 8;

    private sealed class OrderCounts
    {
        internal long CompleteOrders;
        internal long PrunedBranches;
        internal long Candidates;
        internal int Selections;
    }

    internal static string AlgorithmForTrip(string selected, bool roundTrip) => roundTrip ? "floyd" : selected;

    public static PlannedRoute Plan(int[,] metres, int start, int end, int[] stops,
                                    VisitRule[] rules, string algorithm, bool roundTrip, bool includeReturnFromEnd = false)
    {
        if (metres is null || metres.GetLength(0) == 0 || metres.GetLength(0) != metres.GetLength(1))
            throw new ArgumentException("Select a nonempty square distance graph.");
        if (stops is null || rules is null)
            throw new ArgumentException("The list of stops or visit rules is missing.");
        algorithm = AlgorithmForTrip(algorithm, roundTrip || includeReturnFromEnd);
        if (algorithm != "dijkstra" && algorithm != "floyd")
            throw new ArgumentException("Choose Dijkstra or Floyd–Warshall.");
        if (!roundTrip && start == end && stops.Length > 0)
            throw new ArgumentException("Choose return to start for a trip between stops that ends at its origin.");

        int vertexCount = metres.GetLength(0);
        var groups = VisitGroups.Build(vertexCount, start, end, stops, rules, roundTrip);
        if (groups.Chains.Length == 1 && groups.Chains[0].Length == 1)
            return new PlannedRoute(new[] { start }, new RouteLeg[0], 0, true)
            {
                Complexity = new(true, vertexCount, 0, 0, 0)
            };

        var costs = new LegCosts(metres, algorithm == "floyd");
        int freeGroups = groups.Chains.Length - 1;
        if (groups.Last >= 0 && groups.Last != groups.First) freeGroups--;
        bool exact = freeGroups <= ExactOrderLimit;
        var counts = new OrderCounts();
        int[] chainOrder = OrderChains(groups, costs, start, roundTrip, exact, counts);

        int size = 0;
        foreach (int group in chainOrder) size += groups.Chains[group].Length;
        if (roundTrip) size++;
        int[] service = new int[size];
        int cursor = 0;
        foreach (int group in chainOrder)
            foreach (int stop in groups.Chains[group]) service[cursor++] = stop;
        if (roundTrip) service[cursor] = start;

        long total = 0;
        RouteLeg[] legs = new RouteLeg[size - 1];
        for (int i = 0; i < legs.Length; i++)
        {
            legs[i] = costs.BuildLeg(service[i], service[i + 1]);
            total += legs[i].Metres;
        }
        // A fixed one-way end makes its return cost independent of the service order.
        var additionalReturn = includeReturnFromEnd && !roundTrip ? costs.BuildLeg(end, start) : null;
        long lowerBound = exact || groups.FixedOrder ? total : MinimumDepartures(service, costs);
        return new PlannedRoute(service, legs, total, exact)
        {
            Complexity = new(groups.FixedOrder, vertexCount, freeGroups, costs.DijkstraSearches, costs.FloydPasses)
            {
                CompleteOrdersEvaluated = counts.CompleteOrders,
                OrderBranchesPruned = counts.PrunedBranches,
                HeuristicCandidatesScored = counts.Candidates,
                HeuristicSelections = counts.Selections,
                PathCandidatesScanned = costs.PathCandidatesScanned,
                LowerBoundMetres = lowerBound
            },
            AdditionalReturn = additionalReturn, AlgorithmDuration = costs.AlgorithmDuration
        };
    }

    // Each origin needs a departure. Allowing it to pick its cheapest destination
    // independently relaxes the visit rules and gives a lower bound on every legal order.
    // BuildLeg has already populated the shortest-path row for every origin here.
    private static long MinimumDepartures(int[] service, LegCosts costs)
    {
        long bound = 0;
        for (int i = 0; i + 1 < service.Length; i++)
        {
            long cheapest = ShortestPaths.Infinity;
            for (int j = 1; j < service.Length; j++)
            {
                if (service[i] == service[j]) continue;
                long distance = costs.Distance(service[i], service[j]);
                if (distance < cheapest) cheapest = distance;
            }
            bound += cheapest;
        }
        return bound;
    }

    private static int[] OrderChains(VisitGroups groups, LegCosts costs, int start, bool roundTrip,
                                     bool exact, OrderCounts counts)
    {
        int count = groups.Chains.Length;
        int[] degree = groups.InDegree;  // This instance belongs to the current plan.
        bool[] used = new bool[count];
        int[] order = new int[count];
        order[0] = groups.First;

        void Mark(int group, bool selected)
        {
            used[group] = selected;
            int adjustment = selected ? -1 : 1;
            for (int i = 0; i < count; i++)
                if (groups.Precedes[group, i]) degree[i] += adjustment;
        }
        int Head(int group) => groups.Chains[group][0];
        int Tail(int group)
        {
            int[] chain = groups.Chains[group];
            return chain[chain.Length - 1];
        }
        Mark(groups.First, true);

        if (!exact)
        {
            for (int position = 1; position < count; position++)
            {
                int chosen = -1;
                long nearest = ShortestPaths.Infinity;
                int from = Tail(order[position - 1]);
                for (int candidate = 0; candidate < count; candidate++)
                {
                    if (used[candidate] || degree[candidate] != 0) continue;
                    long distance = costs.Distance(from, Head(candidate));
                    counts.Candidates++;
                    if (distance < nearest)
                    {
                        chosen = candidate;
                        nearest = distance;
                    }
                }
                if (chosen < 0)
                    throw new ArgumentException("Nearest-eligible ordering could not reach the remaining service stops.");
                order[position] = chosen;
                counts.Selections++;
                Mark(chosen, true);
            }
            return order;
        }

        // Each feasible route contains the same internal chain legs. Only the
        // bridges between chains and the return leg can change the winning order.
        long bestCost = ShortestPaths.Infinity;
        int[] bestOrder = new int[count];
        void Enumerate(int position, long cost)
        {
            // At a complete one-way leaf the accumulated cost is already the full comparison.
            if ((position < count || roundTrip) && cost >= bestCost)
            {
                counts.PrunedBranches++;
                return;
            }
            int from = Tail(order[position - 1]);
            if (position == count)
            {
                if (roundTrip) cost += costs.Distance(from, start);
                counts.CompleteOrders++;
                if (cost >= bestCost) return;
                bestCost = cost;
                for (int i = 0; i < count; i++) bestOrder[i] = order[i];
                return;
            }
            for (int candidate = 0; candidate < count; candidate++)
            {
                if (used[candidate] || degree[candidate] != 0) continue;
                long bridge = costs.Distance(from, Head(candidate));
                if (bridge == ShortestPaths.Infinity) continue;
                order[position] = candidate;
                Mark(candidate, true);
                Enumerate(position + 1, cost + bridge);
                Mark(candidate, false);
            }
        }
        Enumerate(1, 0);
        if (bestCost == ShortestPaths.Infinity)
            throw new ArgumentException("No reachable route satisfies all selected stops, endpoints, and rules.");
        return bestOrder;
    }
}
