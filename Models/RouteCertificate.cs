using RoutePlanner.Routing;

namespace RoutePlanner.Models;

public readonly record struct RouteCertificate(bool IsValid, string? Error, int VisitsChecked,
    int RulesChecked, int SegmentsChecked, long VerifiedMetres, int ReturnSegmentsChecked, long ReturnMetres)
{
    internal static RouteCertificate Verify(int[,] weights, bool[] required, int start, int end,
        bool roundTrip, bool expectsExtraReturn, VisitRule[] rules, PlannedRoute route)
    {
        int visits = 0, rulesChecked = 0, segments = 0, returnSegments = 0;
        long distance = 0, returnDistance = 0;
        RouteCertificate Fail(string error) =>
            new(false, error, visits, rulesChecked, segments, distance, returnSegments, returnDistance);

        var order = route.ServiceOrder;
        if (order.Length == 0 || order[0] != start || order[order.Length - 1] != (roundTrip ? start : end))
            return Fail("The calculated itinerary has different endpoints from the requested trip.");
        if (route.Legs.Length != order.Length - 1)
            return Fail("The leg count does not match the calculated visit order.");

        int requiredCount = 0;
        for (int i = 0; i < required.Length; i++)
            if (required[i]) requiredCount++;
        int repeatedStart = roundTrip && requiredCount > 1 ? 1 : 0;
        if (order.Length != requiredCount + repeatedStart)
            return Fail("The visit count does not match the requested service locations.");

        // One-based positions leave zero for locations outside the service order.
        var position = new int[required.Length];
        for (int i = 0; i < requiredCount; i++)
        {
            int node = order[i];
            if (node < 0 || node >= required.Length || !required[node] || position[node] != 0)
                return Fail("The itinerary contains an unexpected or repeated service visit.");
            position[node] = i + 1;
            visits++;
        }

        foreach (var rule in rules)
        {
            int after = position[rule.After];
            bool satisfied = rule.Kind switch
            {
                "last" => after == requiredCount,
                "after" => after > position[rule.Before],
                "next" => after == position[rule.Before] + 1,
                _ => false
            };
            rulesChecked++;
            if (!satisfied) return Fail("The calculated visit order violates a requested visit rule.");
        }

        for (int i = 0; i < route.Legs.Length; i++)
            if (!CheckLeg(weights, order[i], order[i + 1], route.Legs[i], ref segments, ref distance))
                return Fail("A shared itinerary leg disagrees with its endpoints or its stored segment distances.");
        if (distance != route.TotalMetres)
            return Fail("The sum of the shared itinerary segments differs from the reported distance.");

        if (expectsExtraReturn != (route.AdditionalReturn != null))
            return Fail("The additional return leg differs from the requested travel settings.");
        if (route.AdditionalReturn is { } extra &&
            !CheckLeg(weights, end, start, extra, ref returnSegments, ref returnDistance))
            return Fail("The additional return leg disagrees with its endpoints or its stored segment distances.");

        return new(true, null, visits, rulesChecked, segments, distance, returnSegments, returnDistance);
    }

    private static bool CheckLeg(int[,] weights, int from, int to, RouteLeg leg, ref int segments, ref long total)
    {
        var path = leg.Path;
        if (leg.From != from || leg.To != to || path.Length < 2 || path[0] != from || path[path.Length - 1] != to)
            return false;
        long legMetres = 0;
        int nodeCount = weights.GetLength(0);
        for (int step = 1; step < path.Length; step++)
        {
            int a = path[step - 1], b = path[step];
            if (a < 0 || a >= nodeCount || b < 0 || b >= nodeCount) return false;
            int metres = weights[a, b];
            if (metres < 0) return false;
            legMetres += metres;
            segments++;
        }
        total += legMetres;
        return legMetres == leg.Metres;
    }
}
