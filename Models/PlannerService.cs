using RoutePlanner.Data;
using RoutePlanner.Routing;

namespace RoutePlanner.Models;

public sealed class PlannerService
{
    private static readonly string[] Vehicles =
        ["70 cc bike", "Suzuki Ravi", "Shehzore", "Auto rickshaw", "Loader rickshaw", "Mazda truck", "Car (800–1000 cc)"];
    private static readonly decimal[] VehicleAverages = [40, 12, 8, 25, 18, 5, 15];
    private readonly DistributionStore store;
    private readonly Location[] locations;
    private readonly string[] hubs;
    private readonly object scopeLock = new();
    private ScopedGraph? lastScope;

    public PlannerService(DistributionStore store)
    {
        this.store = store;
        locations = store.GetLocations();
        var names = new string[locations.Length];
        int count = 0;
        foreach (var location in locations)
            if (!Contains(names, count, location.Hub)) names[count++] = location.Hub;
        hubs = Prefix(names, count);
    }

    private static bool Contains(string[] items, int count, string value)
    {
        for (int i = 0; i < count; i++)
            if (items[i] == value) return true;
        return false;
    }

    private static T[] Prefix<T>(T[] buffer, int count)
    {
        if (buffer.Length == count) return buffer;
        var result = new T[count];
        for (int i = 0; i < count; i++) result[i] = buffer[i];
        return result;
    }

    private static bool Blank(string? value)
    {
        if (value == null) return true;
        foreach (var c in value)
            if (c is not (' ' or '\t' or '\r' or '\n')) return false;
        return true;
    }

    public PlannerPage Page(PlannerInput input, RouteDisplay? result = null, string? error = null)
        => new(input, locations, hubs, Vehicles, VehicleAverages, result, error);

    private static void CheckVehicle(string vehicle, decimal efficiency, decimal price, decimal inventory, string role)
    {
        if (!Contains(Vehicles, Vehicles.Length, vehicle))
            throw new ArgumentException($"Choose a vehicle from the list for the {role}.");
        if (efficiency <= 0 || price <= 0 || inventory < 0)
            throw new ArgumentException($"Check the {role} costs. Fuel average and fuel price must be positive. Inventory value can be zero or greater.");
    }

    private static TravelerCost Estimate(string role, string vehicle, long metres, decimal efficiency,
                                         decimal price, decimal inventory, bool returnsToStart)
    {
        decimal litres = metres / 1000m / efficiency;
        decimal rawFuel = litres * price;
        decimal remainder = rawFuel % 0.01m;
        decimal fuel = rawFuel - remainder + (remainder >= 0.005m ? 0.01m : 0m);
        return new(role, vehicle, metres, efficiency, price, litres, fuel, inventory, fuel + inventory, returnsToStart);
    }

    public PlannerPage Plan(PlannerInput input)
    {
        if (input.Kind is not ("mixed" or "branches" or "customers") ||
            input.Mode is not ("selected" or "all") ||
            input.Algorithm is not ("dijkstra" or "floyd"))
            throw new ArgumentException("Choose a valid location type, visit mode, and algorithm.");
        if (input.Role is not ("Manager" or "Booker" or "Supplier" or "BookerSupplier"))
            throw new ArgumentException("Choose a traveler from the list.");
        if (input.IsPaired) input.Inventory = 0;
        CheckVehicle(input.Vehicle, input.Efficiency, input.FuelPrice, input.Inventory, input.IsPaired ? "booker" : "traveler");
        if (input.IsPaired)
            CheckVehicle(input.SupplierVehicle, input.SupplierEfficiency, input.SupplierFuelPrice, input.SupplierInventory, "supplier");

        var graph = LoadScope(input.Hubs, input.Kind);
        int start = graph.Index(input.Start, "start");
        int end = input.RoundTrip ? start : graph.Index(input.End, "end");
        if (!input.RoundTrip && start == end)
            throw new ArgumentException("Choose a different end location or select a round trip.");

        var intermediate = new int[graph.Nodes.Length];
        int stopCount = 0;
        var isService = new bool[graph.Nodes.Length];
        isService[start] = isService[end] = true;
        if (input.Mode == "all")
        {
            for (int i = 0; i < isService.Length; i++)
            {
                if (!isService[i]) intermediate[stopCount++] = i;
                isService[i] = true;
            }
        }
        else
        {
            foreach (var id in input.Required)
            {
                int index = graph.Index(id, "required");
                if (!isService[index]) intermediate[stopCount++] = index;
                isService[index] = true;
            }
        }

        if (input.RuleBefore.Length != input.RuleKind.Length || input.RuleAfter.Length != input.RuleKind.Length)
            throw new ArgumentException("Complete each visit rule or remove its row.");
        var rules = new VisitRule[input.RuleKind.Length];
        int ruleCount = 0;
        for (int i = 0; i < input.RuleKind.Length; i++)
        {
            var kind = input.RuleKind[i];
            if (Blank(kind) && Blank(input.RuleAfter[i]) && Blank(input.RuleBefore[i])) continue;
            if (kind is not ("after" or "next" or "last"))
                throw new ArgumentException("Choose a valid visit rule.");
            int after = graph.Index(input.RuleAfter[i], "rule");
            int before = kind == "last" ? -1 : graph.Index(input.RuleBefore[i], "rule");
            if (!isService[after] || (before >= 0 && !isService[before]))
                throw new ArgumentException("Include each location used in a rule among this trip’s visits.");
            rules[ruleCount++] = new(kind, before, after);
        }

        bool optionalReturn = !input.RoundTrip && input.UsesReturnAlgorithm;
        var activeRules = Prefix(rules, ruleCount);
        var route = RouteEngine.Plan(graph.Metres, start, end, Prefix(intermediate, stopCount), activeRules,
            input.Algorithm, input.RoundTrip, optionalReturn);
        var certificate = RouteCertificate.Verify(graph.Metres, isService, start, end, input.RoundTrip,
            optionalReturn, activeRules, route);
        if (!certificate.IsValid) return Page(input, error: certificate.Error);
        var stops = graph.LocationsFor(route.ServiceOrder);
        var legs = new DisplayLeg[route.Legs.Length];
        for (int i = 0; i < legs.Length; i++) legs[i] = graph.Display(route.Legs[i]);

        try
        {
            var returnLeg = route.AdditionalReturn is { } extra ? graph.Display(extra) : null;
            long extraMetres = returnLeg?.Metres ?? 0;
            var primary = Estimate(input.IsPaired ? "Booker" : input.Role, input.Vehicle,
                route.TotalMetres + (input.IsPaired && input.BookerReturn ? extraMetres : 0),
                input.Efficiency, input.FuelPrice, input.Inventory,
                input.RoundTrip || input.IsPaired && input.BookerReturn);

            PairedCosts? paired = null;
            if (input.IsPaired)
            {
                var supplier = Estimate("Supplier", input.SupplierVehicle,
                    route.TotalMetres + (input.SupplierReturn ? extraMetres : 0),
                    input.SupplierEfficiency, input.SupplierFuelPrice, input.SupplierInventory,
                    input.RoundTrip || input.SupplierReturn);
                paired = new(primary, supplier, returnLeg);
            }
            var network = NetworkDiagram.ForRoute(graph.Nodes, graph.Tree, route, legs, returnLeg, input);
            return Page(input, new RouteDisplay(stops, legs, route.TotalMetres, route.IsExact,
                paired?.Litres ?? primary.Litres, paired?.FuelCost ?? primary.FuelCost,
                paired?.Total ?? primary.Total, route.AlgorithmDuration, network, paired)
                { Complexity = route.Complexity, Certificate = certificate });
        }
        catch (OverflowException)
        {
            throw new ArgumentException("The cost exceeds the supported numeric range. Check the fuel and inventory inputs.");
        }
    }

    private ScopedGraph LoadScope(string[] chosenHubs, string kind)
    {
        bool all = chosenHubs.Length == 0 || Contains(chosenHubs, chosenHubs.Length, "*");
        foreach (string hub in chosenHubs)
            if (hub != "*" && !Contains(hubs, hubs.Length, hub))
                throw new ArgumentException("Choose a hub from the dataset.");
        string key = kind;
        foreach (var hub in hubs)
            if (all || Contains(chosenHubs, chosenHubs.Length, hub)) key += "|" + hub;

        lock (scopeLock)
        {
            if (lastScope?.Key == key) return lastScope;
            var nodes = new Location[locations.Length];
            int count = 0;
            foreach (var location in locations)
            {
                if (!all && !Contains(chosenHubs, chosenHubs.Length, location.Hub)) continue;
                if (kind == "branches" && !location.IsBranch || kind == "customers" && location.IsBranch) continue;
                nodes[count++] = location;
            }
            if (count == 0) throw new ArgumentException("This hub selection contains no eligible locations.");
            var selected = Prefix(nodes, count);
            lastScope = new(key, selected, store.GetDistances(selected));
            return lastScope;
        }
    }

    private sealed record ScopedGraph(string Key, Location[] Nodes, int[,] Metres)
    {
        internal NetworkEdge[] Tree { get; } = NetworkDiagram.BuildTree(Metres);

        internal int Index(string? id, string field)
        {
            for (int i = 0; i < Nodes.Length; i++)
                if (Nodes[i].Id == id) return i;
            throw new ArgumentException($"Choose a {field} location from the selected hubs and location type.");
        }

        internal DisplayLeg Display(RouteLeg leg)
        {
            var segments = new int[leg.Path.Length - 1];
            for (int step = 0; step < segments.Length; step++)
                segments[step] = Metres[leg.Path[step], leg.Path[step + 1]];
            return new(Nodes[leg.From], Nodes[leg.To], leg.Metres, LocationsFor(leg.Path), segments);
        }

        internal Location[] LocationsFor(int[] indices)
        {
            var result = new Location[indices.Length];
            for (int i = 0; i < indices.Length; i++) result[i] = Nodes[indices[i]];
            return result;
        }
    }
}
