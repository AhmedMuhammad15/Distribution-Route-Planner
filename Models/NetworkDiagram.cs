using RoutePlanner.Data;
using RoutePlanner.Routing;

namespace RoutePlanner.Models;

public sealed record NetworkEdge(int From, int To, int Metres);

public sealed record NetworkDiagram(Location[] Nodes, NetworkEdge[] Edges, int[] ServiceOrder,
    int[][] RoutePaths, int[][] RouteSegmentMetres, int[] ReturnPath, int[] ReturnSegmentMetres,
    string ReturnTravelers)
{
    // The dataset contains a distance for every unordered pair in the scope.
    // Dense Prim keeps one candidate edge per unvisited node.
    internal static NetworkEdge[] BuildTree(int[,] metres)
    {
        int count = metres.GetLength(0);
        if (count < 2) return [];
        var edges = new NetworkEdge[count - 1];
        var visited = new bool[count];
        var parent = new int[count];
        var best = new int[count];
        visited[0] = true;
        for (int node = 1; node < count; node++)
        {
            best[node] = metres[0, node];
            parent[node] = best[node] >= 0 ? 0 : -1;
        }

        for (int i = 0; i < edges.Length; i++)
        {
            int next = -1;
            for (int node = 1; node < count; node++)
            {
                if (visited[node] || parent[node] < 0) continue;
                if (next < 0 || best[node] < best[next]) next = node;
            }
            if (next < 0)
                throw new InvalidDataException("The selected locations do not form a connected distance network.");
            edges[i] = new(parent[next], next, best[next]);
            visited[next] = true;

            for (int node = 1; node < count; node++)
            {
                int distance = metres[next, node];
                if (visited[node] || distance < 0) continue;
                if (parent[node] < 0 || distance < best[node] ||
                    (distance == best[node] && next < parent[node]))
                {
                    best[node] = distance;
                    parent[node] = next;
                }
            }
        }
        return edges;
    }

    internal static NetworkDiagram ForRoute(Location[] nodes, NetworkEdge[] tree, PlannedRoute route,
        DisplayLeg[] legs, DisplayLeg? returnLeg, PlannerInput input)
    {
        var paths = new int[legs.Length][];
        var segments = new int[legs.Length][];
        for (int i = 0; i < legs.Length; i++)
        {
            paths[i] = route.Legs[i].Path;
            segments[i] = legs[i].SegmentMetres;
        }
        string returnTravelers = "";
        if (returnLeg != null)
            returnTravelers = input.BookerReturn && input.SupplierReturn ? "Booker and supplier"
                : input.BookerReturn ? "Booker" : "Supplier";
        return new(nodes, tree, route.ServiceOrder, paths, segments, route.AdditionalReturn?.Path ?? [],
            returnLeg?.SegmentMetres ?? [], returnTravelers);
    }
}
