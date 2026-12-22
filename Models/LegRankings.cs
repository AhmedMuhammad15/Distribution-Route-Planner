namespace RoutePlanner.Models;

public readonly record struct RankedLeg(DisplayLeg Leg, int Number, string? ReturnLabel);

public sealed record LegRankings(RankedLeg[] Shortest, RankedLeg[] Longest, int TotalLegs)
{
    public static LegRankings From(RouteDisplay route)
    {
        var extra = route.Paired?.ReturnLeg;
        int total = route.Legs.Length + (extra == null ? 0 : 1);
        int capacity = total < 3 ? total : 3;
        var shortest = new RankedLeg[capacity];
        var longest = new RankedLeg[capacity];

        for (int index = 0; index < total; index++)
        {
            bool extraReturn = index == route.Legs.Length;
            var leg = extraReturn ? extra! : route.Legs[index];
            string? label = null;
            if (extraReturn)
            {
                var pair = route.Paired!;
                label = pair.Booker.ReturnsToStart && pair.Supplier.ReturnsToStart
                    ? "Booker and supplier return"
                    : pair.Booker.ReturnsToStart ? "Booker return" : "Supplier return";
            }
            else if (index == route.Legs.Length - 1 && leg.To.Id == route.Stops[0].Id)
                label = "Return to start";

            var entry = new RankedLeg(leg, index + 1, label);
            int filled = index < capacity ? index : capacity;
            Insert(shortest, filled, entry, ascending: true);
            Insert(longest, filled, entry, ascending: false);
        }
        return new(shortest, longest, total);
    }

    private static void Insert(RankedLeg[] slots, int filled, RankedLeg entry, bool ascending)
    {
        int position = 0;
        while (position < filled)
        {
            long previous = slots[position].Leg.Metres;
            long candidate = entry.Leg.Metres;
            if (ascending ? candidate < previous : candidate > previous) break;
            position++; // An equal distance retains its earlier itinerary position.
        }
        if (position == slots.Length) return;
        int last = filled < slots.Length ? filled : slots.Length - 1;
        for (int i = last; i > position; i--) slots[i] = slots[i - 1];
        slots[position] = entry;
    }
}
