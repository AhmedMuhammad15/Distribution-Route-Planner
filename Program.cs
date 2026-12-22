using RoutePlanner.Checks;
using RoutePlanner.Data;
using RoutePlanner.Models;
using RoutePlanner.Tools;

if (args.Length > 0 && args[0] == "--build-snapshot")
{
    if (args.Length is < 2 or > 3)
    {
        Console.Error.WriteLine("Usage: --build-snapshot <input-folder> [output.db]");
        Environment.ExitCode = 2;
        return;
    }
    var destination = args.Length == 3 ? args[2] : "Data/distribution.db";
    try
    {
        SnapshotBuilder.Build(args[1], destination);
    }
    catch (Exception error)
    {
        Console.Error.WriteLine($"Database import failed. {error.Message}");
        Environment.ExitCode = 1;
    }
    return;
}

bool runChecks = false, seedSqlServer = false;
foreach (string argument in args)
{
    if (argument == "--check") runChecks = true;
    if (argument == "--seed-sqlserver") seedSqlServer = true;
}
if ((runChecks || seedSqlServer) && args.Length != 1)
{
    Console.Error.WriteLine("Run --check or --seed-sqlserver separately, with no other arguments.");
    Environment.ExitCode = 2;
    return;
}
var builder = WebApplication.CreateBuilder(seedSqlServer || runChecks ? [] : args);
builder.Services.AddControllersWithViews(options =>
{
    options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
    options.MaxModelBindingCollectionSize = 6000;
});
builder.Services.AddSingleton<DistributionStore>();
builder.Services.AddSingleton<PlannerService>();
var app = builder.Build();

if (runChecks)
{
    try
    {
        var store = app.Services.GetRequiredService<DistributionStore>();
        var planner = app.Services.GetRequiredService<PlannerService>();
        int plannerCount = PlannerChecks.Run(planner);
        int graphCount = GraphChecks.Run(planner, store);
        Console.WriteLine($"Passed {plannerCount} planner checks and {graphCount} graph checks.");
    }
    catch (Exception error)
    {
        Console.Error.WriteLine($"Check failed. {error.Message}");
        Environment.ExitCode = 1;
    }
    return;
}

if (seedSqlServer)
{
    app.Services.GetRequiredService<DistributionStore>().SeedSqlServer();
    Console.WriteLine("SQL Server import completed.");
    return;
}

app.UseStaticFiles();
app.MapControllers();
app.Run();
