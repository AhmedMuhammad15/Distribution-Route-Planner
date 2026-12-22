using RoutePlanner.Data;
using RoutePlanner.Routing;

namespace RoutePlanner.Models;

public sealed class PlannerInput
{
    public string[] Hubs { get; set; } = [];
    public string Kind { get; set; } = "mixed";
    public string Mode { get; set; } = "selected";
    public string Start { get; set; } = "";
    public string End { get; set; } = "";
    public string[] Required { get; set; } = [];
    public string[] RuleKind { get; set; } = [];
    public string[] RuleBefore { get; set; } = [];
    public string[] RuleAfter { get; set; } = [];
    public bool RoundTrip { get; set; }
    private string oneWayAlgorithm = "dijkstra";
    public string Algorithm
    {
        get => RouteEngine.AlgorithmForTrip(oneWayAlgorithm, UsesReturnAlgorithm);
        set => oneWayAlgorithm = value;
    }
    public string Role { get; set; } = "Manager";
    public string Vehicle { get; set; } = "70 cc bike";
    public decimal Efficiency { get; set; } = 40;
    public decimal FuelPrice { get; set; } = 280;
    public decimal Inventory { get; set; }
    public string SupplierVehicle { get; set; } = "Suzuki Ravi";
    public decimal SupplierEfficiency { get; set; } = 12;
    public decimal SupplierFuelPrice { get; set; } = 280;
    public decimal SupplierInventory { get; set; }
    public bool BookerReturn { get; set; }
    public bool SupplierReturn { get; set; }
    public bool IsPaired => Role == "BookerSupplier";
    public bool UsesReturnAlgorithm => RoundTrip || IsPaired && (BookerReturn || SupplierReturn);
}

public sealed record DisplayLeg(Location From, Location To, long Metres, Location[] Path, int[] SegmentMetres);
public sealed record TravelerCost(string Role, string Vehicle, long Metres, decimal Efficiency,
    decimal FuelPrice, decimal Litres, decimal FuelCost, decimal Inventory, decimal Total, bool ReturnsToStart);
public sealed record PairedCosts(TravelerCost Booker, TravelerCost Supplier, DisplayLeg? ReturnLeg)
{
    public long Metres => Booker.Metres + Supplier.Metres;
    public decimal Litres => Booker.Litres + Supplier.Litres;
    public decimal FuelCost => Booker.FuelCost + Supplier.FuelCost;
    public decimal Inventory => Supplier.Inventory;
    public decimal Total => Booker.Total + Supplier.Total;
}
public sealed record RouteDisplay(Location[] Stops, DisplayLeg[] Legs, long Metres, bool Exact,
    decimal Litres, decimal FuelCost, decimal Combined, TimeSpan AlgorithmDuration, NetworkDiagram Network,
    PairedCosts? Paired = null)
{
    public RouteComplexity Complexity { get; init; }
    public RouteCertificate Certificate { get; init; }
}
public sealed record PlannerPage(PlannerInput Input, Location[] Locations, string[] Hubs,
    string[] Vehicles, decimal[] VehicleAverages, RouteDisplay? Result, string? Error);
