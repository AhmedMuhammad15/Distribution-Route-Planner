using RoutePlanner.Models;

namespace RoutePlanner.Checks;

// Exercise the same service, database and result models used by the MVC controller.
public static class PlannerChecks
{
    public static int Run(PlannerService planner)
    {
        int passed = 0;

        RouteDisplay Calculate(string scenario, PlannerInput input, string expectedAlgorithm = "dijkstra")
        {
            var page = planner.Plan(input);
            var route = page.Result ?? throw new InvalidOperationException($"{scenario} failed. {page.Error}");
            Require(page.Error == null && page.Input.Algorithm == expectedAlgorithm, scenario + " algorithm");
            VerifyRoute(scenario, input, route, expectedAlgorithm);
            passed++;
            return route;
        }

        void Reject(string scenario, PlannerInput input)
        {
            try
            {
                var page = planner.Plan(input);
                Require(page.Result == null && page.Error is { Length: > 0 }, scenario);
            }
            catch (ArgumentException error)
            {
                Require(error.Message.Length > 0, scenario);
            }
            passed++;
        }

        foreach (string algorithm in new[] { "dijkstra", "floyd" })
        {
            var mixed = Karachi(algorithm);
            CheckStops(Calculate("Mixed visits", mixed, algorithm), 25550, "B001", "C0002", "C0001", "B002");

            var direct = Karachi(algorithm);
            direct.End = "C0014";
            direct.Required = [];
            var transit = Calculate("Transit customer", direct, algorithm);
            CheckStops(transit, 9667, "B001", "C0014");
            Require(transit.Legs[0].Path.Length > 2, "Transit customer missing from path");

            OneRule(mixed, "after", "C0001", "C0002");
            CheckStops(Calculate("Mixed precedence", mixed, algorithm), 33281, "B001", "C0001", "C0002", "B002");

            var customers = Karachi(algorithm);
            customers.Kind = "customers";
            customers.Start = "C0001";
            customers.End = "C0004";
            customers.Required = ["C0002", "C0003"];
            CheckStops(Calculate("Customer visits", customers, algorithm), 19557, "C0001", "C0003", "C0002", "C0004");
            OneRule(customers, "after", "C0002", "C0003");
            CheckStops(Calculate("Customer precedence", customers, algorithm), 21662, "C0001", "C0002", "C0003", "C0004");

            var branches = new PlannerInput
            {
                Hubs = ["Islamabad", "Rawalpindi"], Kind = "branches", Mode = "all",
                Start = "B031", End = "B037", Algorithm = algorithm, FuelPrice = 250, Inventory = 10000
            };
            var intercity = Calculate("All intercity branches", branches, algorithm);
            CheckStops(intercity, 456242, "B031", "B034", "B039", "B038", "B041", "B037");
            Require(intercity.Complexity.CompleteOrdersEvaluated == 13 && intercity.Complexity.OrderBranchesPruned == 11,
                "Intercity search counts");
        }

        var extra = Karachi();
        extra.End = "B003";
        extra.Required = ["C0002", "C0001", "B002"];
        OneRule(extra, "after", "C0002", "B002");
        CheckStops(Calculate("Any time after", extra), 36010, "B001", "C0002", "C0001", "B002", "B003");
        OneRule(extra, "next", "C0002", "B002");
        CheckStops(Calculate("Immediately after", extra), 43741, "B001", "C0001", "C0002", "B002", "B003");

        var round = Karachi();
        RoundTrip(round);
        CheckStops(Calculate("Forced Floyd", round, "floyd"), 40169, "B001", "C0002", "C0001", "B002", "B001");
        round.Algorithm = "floyd";
        CheckStops(Calculate("Repeated round trip", round, "floyd"), 40169, "B001", "C0002", "C0001", "B002", "B001");
        var stationary = Karachi();
        stationary.RoundTrip = true;
        stationary.End = "";
        stationary.Required = [];
        CheckStops(Calculate("Single stop", stationary, "floyd"), 0, "B001");

        var cycle = Karachi();
        cycle.RuleKind = ["after", "after"];
        cycle.RuleBefore = ["C0001", "C0002"];
        cycle.RuleAfter = ["C0002", "C0001"];
        Reject("Precedence cycle", cycle);
        Reject("Zero efficiency", new PlannerInput { Efficiency = 0, Start = "B001", End = "B002" });
        Reject("Negative fuel price", new PlannerInput { FuelPrice = -1, Start = "B001", End = "B002" });
        Reject("Negative inventory", new PlannerInput { Inventory = -1, Start = "B001", End = "B002" });

        void Pair(bool bookerReturn, bool supplierReturn, bool sharedRound = false, bool checkRounding = false)
        {
            var input = Paired();
            input.BookerReturn = bookerReturn;
            input.SupplierReturn = supplierReturn;
            if (sharedRound) RoundTrip(input);
            if (checkRounding)
            {
                input.Algorithm = "floyd";
                input.Efficiency = 10;
                input.FuelPrice = 201;
                input.SupplierFuelPrice = 199;
                input.SupplierVehicle = input.Vehicle;
            }
            bool anyReturn = sharedRound || bookerReturn || supplierReturn;
            var route = Calculate("Booking and delivery", input, anyReturn || checkRounding ? "floyd" : "dijkstra");
            if (sharedRound) CheckStops(route, 40169, "B001", "C0002", "C0001", "B002", "B001");
            else CheckStops(route, 25550, "B001", "C0002", "C0001", "B002");

            var pair = route.Paired ?? throw new InvalidOperationException("Missing booking and delivery costs.");
            bool extraReturn = !sharedRound && anyReturn;
            Require((pair.ReturnLeg != null) == extraReturn, "Unexpected return settings");
            Require(route.Certificate.ReturnMetres == (extraReturn ? 14619 : 0), "Return distance");
            if (pair.ReturnLeg is { } leg)
                Require(leg.From.Id == "B002" && leg.To.Id == "B001" && leg.Metres == 14619, "Return path");
            CheckTraveler(pair.Booker, "Booker", input.Vehicle, sharedRound || bookerReturn,
                input.Efficiency, input.FuelPrice, 0);
            CheckTraveler(pair.Supplier, "Supplier", input.SupplierVehicle, sharedRound || supplierReturn,
                input.SupplierEfficiency, input.SupplierFuelPrice, 10000);
            Require(pair.Metres == pair.Booker.Metres + pair.Supplier.Metres &&
                    pair.Litres == pair.Booker.Litres + pair.Supplier.Litres &&
                    pair.FuelCost == pair.Booker.FuelCost + pair.Supplier.FuelCost &&
                    pair.Inventory == 10000 && pair.Total == pair.FuelCost + 10000, "Combined travel costs");
            Require(route.Litres == pair.Litres && route.FuelCost == pair.FuelCost && route.Combined == pair.Total,
                "Combined result totals");
            if (checkRounding) Require(pair.FuelCost == 1022.01m, "Round each charge before adding");
        }

        Pair(false, false);
        Pair(true, false);
        Pair(false, true);
        Pair(true, true);
        Pair(false, false, sharedRound: true);
        Pair(true, true, sharedRound: true);
        Pair(false, false, checkRounding: true);

        var invalid = Paired();
        invalid.SupplierEfficiency = 0;
        Reject("Zero supplier efficiency", invalid);
        invalid = Paired();
        invalid.SupplierFuelPrice = -1;
        Reject("Negative supplier price", invalid);
        invalid = Paired();
        invalid.SupplierInventory = -1;
        Reject("Negative supplier inventory", invalid);
        invalid = Paired();
        invalid.SupplierVehicle = "Missing vehicle";
        Reject("Unknown supplier vehicle", invalid);
        Reject("Unknown traveler", new PlannerInput { Role = "Other", Start = "B001", End = "B002" });

        foreach (string role in new[] { "Booker", "Supplier" })
        {
            var solo = Karachi();
            solo.Role = role;
            solo.BookerReturn = role == "Booker";
            solo.SupplierReturn = role == "Supplier";
            CheckStops(Calculate("Solo " + role, solo), 25550, "B001", "C0002", "C0001", "B002");
        }

        var large = Karachi();
        large.Kind = "customers";
        large.Start = "C0001";
        large.End = "C0020";
        large.Required = Customers(18);
        OneRule(large, "next", "C0007", "C0008");
        var tour = Calculate("Large customer request", large);
        Require(tour.Metres > 0 && tour.Stops.Length == 20 && tour.Stops[0].Id == large.Start &&
                tour.Stops[19].Id == large.End, "Large request endpoints");
        foreach (string id in large.Required)
        {
            int index = 1;
            while (index < 19 && tour.Stops[index].Id != id) index++;
            Require(index < 19, $"Missing customer {id}");
            if (id == "C0007") Require(tour.Stops[index + 1].Id == "C0008", "Large request adjacency");
        }

        void Search(PlannerInput input, bool fixedOrder, int free, int searches, int complete, int scored = 0)
        {
            var route = Calculate("Search counters", input, input.RoundTrip ? "floyd" : "dijkstra");
            var facts = route.Complexity;
            Require(facts.FixedOrder == fixedOrder && facts.FreeGroups == free && facts.DijkstraSearches == searches,
                "Visit groups and source searches");
            Require(route.Exact == (free <= 8) && facts.CompleteOrdersEvaluated == complete &&
                    facts.OrderBranchesPruned == 0 && facts.HeuristicCandidatesScored == scored &&
                    facts.HeuristicSelections == (free == 9 ? 10 : 0), "Search mode and work counts");
            if (free == 9 && !fixedOrder) Require(facts.LowerBoundMetres == 24725, "Heuristic distance bound");
        }

        Search(Karachi(), false, 2, 3, 2);
        var directTrip = Karachi();
        directTrip.Required = [];
        Search(directTrip, true, 0, 1, 1);
        var forced = Karachi();
        OneRule(forced, "after", "C0001", "C0002");
        Search(forced, true, 2, 3, 1);
        var nine = Karachi();
        nine.Required = Customers(9);
        Search(nine, false, 9, 10, 0, 46);
        nine.RuleKind = new string[8];
        nine.RuleBefore = new string[8];
        nine.RuleAfter = new string[8];
        for (int i = 0; i < 8; i++)
        {
            nine.RuleKind[i] = "after";
            nine.RuleBefore[i] = nine.Required[i];
            nine.RuleAfter[i] = nine.Required[i + 1];
        }
        Search(nine, true, 9, 10, 0, 10);
        Search(stationary, true, 0, 0, 0);
        return passed;
    }

    private static PlannerInput Karachi(string algorithm = "dijkstra") => new()
    {
        Hubs = ["Karachi"], Start = "B001", End = "B002", Required = ["C0001", "C0002"],
        Algorithm = algorithm, Efficiency = 40, FuelPrice = 250, Inventory = 10000
    };

    private static PlannerInput Paired()
    {
        var input = Karachi();
        input.Role = "BookerSupplier";
        input.SupplierVehicle = "Suzuki Ravi";
        input.SupplierEfficiency = 10;
        input.FuelPrice = 280;
        input.SupplierFuelPrice = 300;
        input.SupplierInventory = 10000;
        input.Inventory = 15000; // The server must force the booking inventory to zero.
        return input;
    }

    private static void RoundTrip(PlannerInput input)
    {
        input.RoundTrip = true;
        input.End = "";
        input.Required = ["C0002", "C0001", "B002"];
        OneRule(input, "last", "", "B002");
    }

    private static void OneRule(PlannerInput input, string kind, string before, string after)
    {
        input.RuleKind = [kind];
        input.RuleBefore = [before];
        input.RuleAfter = [after];
    }

    private static string[] Customers(int count)
    {
        var ids = new string[count];
        for (int i = 0; i < count; i++) ids[i] = $"C{i + 2:0000}";
        return ids;
    }

    private static void VerifyRoute(string scenario, PlannerInput input, RouteDisplay route, string algorithm)
    {
        var network = route.Network;
        var certificate = route.Certificate;
        var facts = route.Complexity;
        long vertices = network.Nodes.Length;
        bool traveled = route.Legs.Length > 0;
        bool floyd = traveled && algorithm == "floyd";
        Require((route.Stops[0].Id == route.Stops[^1].Id) == input.RoundTrip, scenario + " endpoints");
        Require(route.AlgorithmDuration.Ticks >= 0 && (route.AlgorithmDuration.Ticks > 0) == traveled,
            scenario + " algorithm time");
        Require(facts.VertexCount == vertices && facts.FloydPasses == (floyd ? 1 : 0), scenario + " graph size or passes");
        Require(facts.DijkstraSearches <= vertices && (facts.DijkstraSearches > 0) == (traveled && !floyd),
            scenario + " Dijkstra searches");
        long scans = vertices * vertices * (floyd ? vertices - 1 : facts.DijkstraSearches);
        Require(facts.PathCandidatesScanned == scans, scenario + " matrix scans");
        Require(facts.LowerBoundMetres >= 0 && facts.LowerBoundMetres <= route.Metres, scenario + " distance bound");
        if (route.Exact || facts.FixedOrder)
            Require(facts.LowerBoundMetres == route.Metres, scenario + " proven minimum");

        Require(network.ServiceOrder.Length == route.Stops.Length && network.RoutePaths.Length == route.Legs.Length &&
                network.RouteSegmentMetres.Length == route.Legs.Length, scenario + " network dimensions");
        int segments = 0;
        long metres = 0;
        for (int i = 0; i < route.Stops.Length; i++)
        {
            Require(network.Nodes[network.ServiceOrder[i]].Id == route.Stops[i].Id, scenario + " network stop");
            if (i == route.Legs.Length) break;
            var path = network.RoutePaths[i];
            var weights = network.RouteSegmentMetres[i];
            Require(path.Length == weights.Length + 1 && path[0] == network.ServiceOrder[i] &&
                    path[^1] == network.ServiceOrder[i + 1], scenario + " network path");
            long legMetres = 0;
            foreach (int weight in weights) legMetres += weight;
            Require(legMetres == route.Legs[i].Metres, scenario + " leg distance");
            segments += weights.Length;
            metres += legMetres;
        }
        int visits = route.Stops.Length - (input.RoundTrip && traveled ? 1 : 0);
        long returnMetres = 0;
        foreach (int weight in network.ReturnSegmentMetres) returnMetres += weight;
        Require(certificate.IsValid && certificate.VisitsChecked == visits && certificate.RulesChecked == input.RuleKind.Length &&
                certificate.SegmentsChecked == segments && certificate.VerifiedMetres == metres && route.Metres == metres &&
                certificate.ReturnSegmentsChecked == network.ReturnSegmentMetres.Length && certificate.ReturnMetres == returnMetres,
                scenario + " route verification");

        if (input.IsPaired) return;
        decimal litres = metres / 1000m / input.Efficiency;
        decimal fuel = Charge(litres, input.FuelPrice);
        Require(route.Paired == null && route.Litres == litres && route.FuelCost == fuel &&
                route.Combined == fuel + input.Inventory, scenario + " solo costs");
    }

    private static void CheckStops(RouteDisplay route, long metres, params string[] order)
    {
        Require(route.Metres == metres && route.Stops.Length == order.Length, $"Expected {metres} m and {order.Length} stops");
        for (int i = 0; i < order.Length; i++)
            Require(route.Stops[i].Id == order[i], $"Expected {order[i]} at visit {i + 1}");
    }

    private static void CheckTraveler(TravelerCost cost, string role, string vehicle, bool returns,
                                      decimal efficiency, decimal price, decimal inventory)
    {
        long metres = returns ? 40169 : 25550;
        decimal litres = metres / 1000m / efficiency;
        decimal fuel = Charge(litres, price);
        Require(cost.Role == role && cost.Vehicle == vehicle && cost.ReturnsToStart == returns && cost.Metres == metres,
            role + " travel details");
        Require(cost.Efficiency == efficiency && cost.FuelPrice == price && cost.Litres == litres &&
                cost.FuelCost == fuel && cost.Inventory == inventory && cost.Total == fuel + inventory, role + " costs");
    }

    private static decimal Charge(decimal litres, decimal price) => (long)(litres * price * 100m + 0.5m) / 100m;

    private static void Require(bool condition, string check)
    {
        if (!condition) throw new InvalidOperationException("Planner check failed. " + check);
    }
}
