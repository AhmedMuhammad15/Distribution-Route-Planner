using System;

namespace RoutePlanner.Routing;

// Each "immediately after" chain travels as one block. Precedence edges relate
// whole blocks, while a rule inside a block must agree with its internal order.
internal sealed record VisitGroups(int[][] Chains, bool[,] Precedes, int[] InDegree, int First, int Last, bool FixedOrder)
{
    internal static VisitGroups Build(int graphSize, int start, int end, int[] stops,
                                      VisitRule[] rules, bool roundTrip)
    {
        bool separateEnd = !roundTrip && start != end;
        int serviceCount = 1 + stops.Length + (separateEnd ? 1 : 0);
        int[] location = new int[serviceCount];
        int[] index = new int[graphSize];
        for (int i = 0; i < graphSize; i++) index[i] = -1;

        void Register(int position, int node)
        {
            if (node < 0 || node >= graphSize)
                throw new ArgumentException("One or more stops are outside the selected graph.");
            if (index[node] >= 0)
                throw new ArgumentException("Choose each service stop only once, including the start and end.");
            location[position] = node;
            index[node] = position;
        }

        int ServiceIndex(int node)
        {
            if (node < 0 || node >= graphSize || index[node] < 0)
                throw new ArgumentException("Every location in a rule must be a selected service stop.");
            return index[node];
        }

        Register(0, start);
        for (int i = 0; i < stops.Length; i++) Register(i + 1, stops[i]);
        if (separateEnd) Register(serviceCount - 1, end);

        int[] next = new int[serviceCount];
        int[] previous = new int[serviceCount];
        for (int i = 0; i < serviceCount; i++)
        {
            next[i] = -1;
            previous[i] = -1;
        }
        int last = separateEnd ? serviceCount - 1 : -1;
        foreach (VisitRule rule in rules)
        {
            if (rule is null) throw new ArgumentException("A visit rule is missing.");
            int after = ServiceIndex(rule.After);
            if (rule.Kind == "last")
            {
                if (last >= 0 && last != after)
                    throw new ArgumentException("The requested last stops conflict with each other or the one-way end.");
                last = after;
                continue;
            }
            if (rule.Kind != "after" && rule.Kind != "next")
                throw new ArgumentException("Choose after, immediately after, or last for each rule.");
            int before = ServiceIndex(rule.Before);
            if (before == after)
                throw new ArgumentException("A stop cannot follow itself.");
            if (rule.Kind == "next")
            {
                if ((next[before] >= 0 && next[before] != after) ||
                    (previous[after] >= 0 && previous[after] != before))
                    throw new ArgumentException("The immediate-next rules require incompatible neighbors.");
                next[before] = after;
                previous[after] = before;
            }
        }

        int groupCount = 0;
        for (int i = 0; i < serviceCount; i++)
            if (previous[i] < 0) groupCount++;

        int[][] chains = new int[groupCount][];
        int[] groupOf = new int[serviceCount];
        int[] positionInGroup = new int[serviceCount];
        int assigned = 0;
        int group = 0;
        for (int head = 0; head < serviceCount; head++)
        {
            if (previous[head] >= 0) continue;
            int size = 0;
            for (int node = head; node >= 0; node = next[node]) size++;
            int[] chain = new int[size];
            int position = 0;
            for (int node = head; node >= 0; node = next[node])
            {
                groupOf[node] = group;
                positionInGroup[node] = position;
                chain[position++] = location[node];
            }
            chains[group++] = chain;
            assigned += size;
        }
        if (assigned != serviceCount)
            throw new ArgumentException("The immediate-next rules form a cycle.");
        if (previous[0] >= 0)
            throw new ArgumentException("The starting location cannot have a required predecessor.");
        if (last >= 0 && next[last] >= 0)
            throw new ArgumentException("The last service stop cannot have a required successor.");

        int firstGroup = groupOf[0];
        int lastGroup = last >= 0 ? groupOf[last] : -1;
        if (lastGroup == firstGroup && groupCount > 1)
            throw new ArgumentException("The fixed start and last stop leave no place for the other required stops.");

        bool[,] precedes = new bool[groupCount, groupCount];
        int[] inDegree = new int[groupCount];
        void AddEdge(int before, int after)
        {
            if (before == after || precedes[before, after]) return;
            precedes[before, after] = true;
            inDegree[after]++;
        }
        for (int i = 0; i < groupCount; i++)
        {
            AddEdge(firstGroup, i);
            if (lastGroup >= 0) AddEdge(i, lastGroup);
        }
        foreach (VisitRule rule in rules)
        {
            if (rule.Kind != "after") continue;
            int before = index[rule.Before];
            int after = index[rule.After];
            if (groupOf[before] == groupOf[after] && positionInGroup[before] >= positionInGroup[after])
                throw new ArgumentException("A precedence rule contradicts the immediate-next order.");
            AddEdge(groupOf[before], groupOf[after]);
        }

        // Validate constraints before starting an expensive all-pairs computation.
        int[] remaining = new int[groupCount];
        int[] queue = new int[groupCount];
        int read = 0, write = 0;
        for (int i = 0; i < groupCount; i++)
        {
            remaining[i] = inDegree[i];
            if (remaining[i] == 0) queue[write++] = i;
        }
        bool fixedOrder = true;
        while (read < write)
        {
            // Two eligible groups at the same step give two valid topological orders.
            if (write - read > 1) fixedOrder = false;
            int before = queue[read++];
            for (int i = 0; i < groupCount; i++)
                if (precedes[before, i] && --remaining[i] == 0) queue[write++] = i;
        }
        if (write != groupCount)
            throw new ArgumentException("The visit rules and endpoints form a precedence cycle.");

        return new VisitGroups(chains, precedes, inDegree, firstGroup, lastGroup, fixedOrder);
    }
}
