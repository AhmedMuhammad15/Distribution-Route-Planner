using RoutePlanner.Data;
using RoutePlanner.Models;

namespace RoutePlanner.Checks;

internal static class GraphChecks
{
    internal static int Run(PlannerService planner, DistributionStore store)
    {
        var locations = store.GetLocations();
        int passed = 0;
        void Check(string name, PlannerInput input, string returns = "")
        {
            var page = planner.Plan(input);
            var route = page.Result ?? throw new InvalidOperationException(name + " failed. " + page.Error);
            var graph = route.Network;
            CheckScope(input, locations, graph.Nodes);
            var weights = store.GetDistances(graph.Nodes);
            CheckTree(graph, weights);
            CheckPaths(route, weights, returns);
            CheckRankings(route, returns);
            Console.WriteLine("PASS  " + name);
            passed++;
        }

        Check("Three shared legs", new PlannerInput
        {
            Hubs = ["Karachi"], Start = "B001", End = "B002", Required = ["C0001", "C0002"]
        });
        Check("One leg with transit", new PlannerInput { Hubs = ["Karachi"], Start = "B001", End = "C0014" });
        Check("More than three legs across two hubs", new PlannerInput
        {
            Hubs = ["Islamabad", "Rawalpindi"], Kind = "branches", Mode = "all", Start = "B031", End = "B037"
        });
        Check("Customer-only network", new PlannerInput
        {
            Hubs = ["Karachi"], Kind = "customers", Start = "C0001", End = "C0004", Required = ["C0002"]
        });
        Check("Stationary round trip", new PlannerInput { Hubs = ["Karachi"], Start = "B001", RoundTrip = true });
        Check("Stable ties in a round trip", new PlannerInput
        {
            Hubs = ["Karachi"], Start = "B001", RoundTrip = true, Required = ["B002"]
        });

        PlannerInput Paired(bool booker, bool supplier, bool roundTrip = false) => new()
        {
            Hubs = ["Karachi"], Start = "B001", End = roundTrip ? "" : "B002",
            Required = roundTrip ? ["B002"] : ["C0001", "C0002"], Role = "BookerSupplier",
            BookerReturn = booker, SupplierReturn = supplier, RoundTrip = roundTrip,
            SupplierEfficiency = 10, SupplierFuelPrice = 300, SupplierInventory = 10000
        };
        Check("Booker returns", Paired(true, false), "Booker");
        Check("Supplier returns", Paired(false, true), "Supplier");
        Check("Shared return counted once", Paired(true, true), "Booker and supplier");
        Check("Redundant returns on round trip", Paired(true, true, true));
        return passed;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Graph check failed. " + message);
    }

    private static void CheckScope(PlannerInput input, Location[] locations, Location[] nodes)
    {
        int index = 0;
        foreach (var location in locations)
        {
            bool selected = input.Hubs.Length == 0;
            foreach (var hub in input.Hubs)
                if (hub == location.Hub) selected = true;
            if (!selected || (input.Kind == "branches" && !location.IsBranch) ||
                (input.Kind == "customers" && location.IsBranch)) continue;
            Require(index < nodes.Length && nodes[index] == location, "Wrong location or details for " + location.Id);
            index++;
        }
        Require(nodes.Length == index, "Unexpected locations in network.");
    }

    private static void CheckTree(NetworkDiagram graph, int[,] weights)
    {
        int count = graph.Nodes.Length;
        Require(graph.Edges.Length == count - 1, "Wrong tree edge count.");
        int[] degree = new int[count];
        foreach (var edge in graph.Edges)
        {
            Require(edge.From != edge.To && edge.Metres == weights[edge.From, edge.To], "Incorrect network link.");
            degree[edge.From]++;
            degree[edge.To]++;
        }
        var neighbors = new int[count][];
        for (int i = 0; i < count; i++) neighbors[i] = new int[degree[i]];
        foreach (var edge in graph.Edges)
        {
            neighbors[edge.From][--degree[edge.From]] = edge.To;
            neighbors[edge.To][--degree[edge.To]] = edge.From;
        }

        // A cheaper direct link than the heaviest edge on a tree path would
        // allow a strictly lighter spanning tree. Test every path independently.
        int[] queue = new int[count], seen = new int[count], heaviest = new int[count];
        for (int source = 0; source < count; source++)
        {
            int length = 1;
            queue[0] = source;
            seen[source] = source + 1;
            heaviest[source] = 0;
            for (int i = 0; i < length; i++)
            {
                int from = queue[i];
                foreach (int to in neighbors[from])
                {
                    if (seen[to] == source + 1) continue;
                    seen[to] = source + 1;
                    queue[length++] = to;
                    int weight = weights[from, to];
                    heaviest[to] = weight > heaviest[from] ? weight : heaviest[from];
                    Require(heaviest[to] <= weights[source, to], "A cheaper spanning tree exists.");
                }
            }
            Require(length == count, "Disconnected tree.");
        }
    }

    private static void CheckPaths(RouteDisplay route, int[,] weights, string returns)
    {
        var graph = route.Network;
        var order = graph.ServiceOrder;
        Require(order.Length == route.Stops.Length && order.Length == route.Legs.Length + 1 &&
                graph.RoutePaths.Length == route.Legs.Length && graph.RouteSegmentMetres.Length == route.Legs.Length,
                "Incorrect service order or leg count.");
        for (int i = 0; i < order.Length; i++)
            Require(graph.Nodes[order[i]] == route.Stops[i], "Wrong service stop.");

        void CheckLeg(DisplayLeg leg, int from, int to, int[] path, int[] segments)
        {
            Require(path.Length >= 2 && path[0] == from && path[path.Length - 1] == to &&
                    path.Length == leg.Path.Length && path.Length == segments.Length + 1, "Invalid leg endpoints or path.");
            long sum = 0;
            for (int i = 0; i < segments.Length; i++)
            {
                int distance = weights[path[i], path[i + 1]];
                Require(path[i] != path[i + 1] && segments[i] == distance &&
                        graph.Nodes[path[i]] == leg.Path[i], "Wrong transit stop or segment distance.");
                sum += distance;
            }
            Require(leg.Metres == sum && leg.From == graph.Nodes[from] && leg.To == graph.Nodes[to],
                    "Itinerary and network disagree.");
        }
        for (int i = 0; i < route.Legs.Length; i++)
            CheckLeg(route.Legs[i], order[i], order[i + 1], graph.RoutePaths[i], graph.RouteSegmentMetres[i]);

        Require(graph.ReturnTravelers == returns, "Wrong return travelers.");
        if (route.Paired?.ReturnLeg is { } extra)
        {
            Require(returns != "", "Unexpected return.");
            CheckLeg(extra, order[order.Length - 1], order[0], graph.ReturnPath, graph.ReturnSegmentMetres);
        }
        else
            Require(returns == "" && graph.ReturnPath.Length == 0 && graph.ReturnSegmentMetres.Length == 0,
                    "Incorrect return path.");
    }

    private static void CheckRankings(RouteDisplay route, string returns)
    {
        var rankings = LegRankings.From(route);
        int total = route.Legs.Length + (returns == "" ? 0 : 1);
        int size = total < 3 ? total : 3;
        Require(rankings.TotalLegs == total && rankings.Shortest.Length == size && rankings.Longest.Length == size,
                "Incorrect chart size.");
        DisplayLeg Leg(int index) => index < route.Legs.Length ? route.Legs[index] : route.Paired!.ReturnLeg!;
        // Count how many legs should precede each entry. Equal distances keep itinerary order.
        for (int i = 0; i < total; i++)
        {
            var leg = Leg(i);
            int shorter = 0, longer = 0;
            for (int j = 0; j < total; j++)
            {
                long other = Leg(j).Metres;
                bool earlierTie = other == leg.Metres && j < i;
                if (other < leg.Metres || earlierTie) shorter++;
                if (other > leg.Metres || earlierTie) longer++;
            }
            string? label = null;
            if (i == route.Legs.Length) label = returns + " return";
            else if (i == total - 1 && leg.To == route.Stops[0]) label = "Return to start";
            var expected = new RankedLeg(leg, i + 1, label);
            if (shorter < size) Require(rankings.Shortest[shorter] == expected, "Shortest ranking mismatch.");
            if (longer < size) Require(rankings.Longest[longer] == expected, "Longest ranking mismatch.");
        }
    }
}
