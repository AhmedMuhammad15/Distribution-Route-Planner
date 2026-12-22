# Distribution Route Planner

**Analysis of Algorithms semester project**  
Hafiz Wildan Ahmed Siddiqui, Ahmed Muhammad, and Muhammad Hunain  
Course instructor — Sir Asif Irshad

Plan one-way or round trips for a manager, booker, supplier, or a booker followed by a supplier. Select one or more distribution hubs, choose branches, customers, or both, then choose specific visits or visit every eligible location. The result shows the service order, individual legs, distance, fuel consumption, and cost.

## Run the app

Install the .NET 9 or 10 SDK and extract the project. Open a terminal in the folder containing `RoutePlanner.csproj`. The first restore downloads the database drivers.

```sh
dotnet restore
dotnet run -c Release -- --urls http://localhost:5000
```

Open **http://localhost:5000** in a browser with JavaScript enabled. The first page loads the Karachi example. The default provider opens the included `Data/distribution.db` SQLite snapshot read-only. Both database providers use the same route engine.

## Try these routes

One-way trips default to Dijkstra and also offer Floyd–Warshall. Round trips automatically use Floyd–Warshall. The result shows the selected algorithm’s execution time in milliseconds. A fresh measurement is taken per calculation. For Dijkstra it sums the searches from each distinct source used by the trip. For Floyd–Warshall it times one all-pairs calculation. Database reads, visit ordering, fuel calculations and page rendering are outside the timed interval. A trip with no travel legs displays zero.

Run each example once with Dijkstra and once with Floyd–Warshall. Use a one-way trip for all three rows.

The **Route network** shows every eligible branch and customer in the selected hubs. The grey links come from a hand-written Prim minimum spanning tree. It connects all eligible nodes with the lowest possible sum of link weights. The green overlay follows the actual shortest-path segments from the trip calculation, including any transit locations. A separately selected booker or supplier return has a dashed overlay. Positions are schematic. Read the actual kilometres by selecting a link. Each dot displays its location ID. Select a dot or use **Inspect location** to focus on its ID and see its full name, hub and role. For dense networks, use **Full screen** or zoom and drag. **Fit** restores the overview. **Route only** keeps the trip and its labels in view.

The two **Leg distances** charts rank the legs in this result. **Shortest legs** lists up to three in ascending order and **Longest legs** lists up to three in descending order. Each bar shows the start, end and kilometres from one scheduled visit to the next, including transit. Both charts use the same scale. Ties follow itinerary order. A separate paired return is counted once and names the returning traveler or travelers. With one or two legs, both charts show all available legs. A stationary trip has no legs to rank.


| Hub and visit selection | Rule | Expected service order | Distance |
|---|---|---|---:|
| Karachi, mixed, start B001, end B002, include C0001 and C0002 | Either customer can come first | B001 → C0002 → C0001 → B002 | 25.550 km |
| Same Karachi selection | C0002 any time after C0001 | B001 → C0001 → C0002 → B002 | 33.281 km |
| Islamabad and Rawalpindi, branches only, visit all, start B031, end B037 | No additional rule | B031 → B034 → B039 → B038 → B041 → B037 | 456.242 km |

For the second route, enter **40 km/L**, **PKR 280/L**, and **PKR 10,000** inventory value. Expect **0.832 L**, **PKR 232.97** fuel cost, and **PKR 10,232.97** combined. The app computes cost from the unrounded litres. The supplied vehicle averages and initial price are illustrative and editable. Trip cost covers fuel. Inventory value adds to the displayed combined amount.

## Read the computational results

The result uses the current trip’s paths, service order and distance matrix. The four class labels refer to the routing tasks. The counts below come from the default Karachi example.

| Calculation | Karachi result |
|---|---|
| P · Shortest paths | Dijkstra ran from 3 sources. Scanning 209 outgoing entries at each of 209 settled locations per source gives 3 × 209² = 131,043 matrix entries scanned. Floyd–Warshall on the same scope makes 209 × 208 × 209 = 9,085,648 path comparisons because it skips rows where the source equals the intermediate location. |
| NP · Verification | The verifier checked all 4 service visits, 0 additional rules and 3 path segments against the database matrix. The reconstructed legs give 4.858 + 8.698 + 11.994 = 25.550 km. |
| NP-complete · General distance-limit decision | Change **Itinerary limit** in the result to try a different budget for the same trip. At 26 km the route fits with 0.450 km to spare. At 25.549 km, the limit is 0.001 km below the exact minimum. |
| NP-hard · General visit-order optimization | The search compared 2 complete orders and pruned 0 branches. It found a minimum of 25.550 km. Adding the rule that C0002 must follow C0001 fixes the order and gives 33.281 km. |

The planner checks whether the endpoints and rules force a single order. A fixed order reduces the task to finding shortest paths between successive stops. Otherwise it searches exactly up to eight unpinned visit groups. Larger searches show the number of eligible candidates scored and the selections made by the heuristic. Counts refer to the executed loops and comparisons. The time in the route overview covers shortest-path searches.

The initial distance limit rounds the verified itinerary up to a whole kilometre. Each change compares integer metres without rerunning the planner. In paired mode the limit applies to the shared itinerary. The verifier checks any additional return separately.

For a heuristic result, the lower bound sums the cheapest possible departure from each required origin, allowing them to choose destinations independently. A verified itinerary within the limit gives **Yes**. A limit below the lower bound gives **No**. If the limit is between the lower bound and the returned distance, **Undetermined** means a different visit order could still fit. When the bounds coincide, the minimum is proven.

## Evaluate booking followed by delivery

Under **Vehicle and costs**, set **Person visiting** to **Booker + supplier**. Both people visit the same stops in the same order. Set the vehicle, km/L and PKR/L for each person. The booker’s inventory value is fixed at zero. Enter the shipment value under **Supplier**.

For a one-way itinerary, select **Booker returns** or **Supplier returns** independently. Each selected person travels a shortest path from the fixed end back to the start. Leave both clear for two one-way journeys. Selecting **Round trip** in the main form includes the return for both. Any return uses Floyd–Warshall. With no return, both shortest-path algorithms are available. A separately selected return appears in the network view, the distance rankings if it qualifies, and the paired cost breakdown.

In the default Karachi example, choose a 70 cc bike at 40 km/L and PKR 280/L for the booker. Set the supplier to a Suzuki Ravi at 10 km/L and PKR 300/L, with PKR 10,000 inventory. Select **Booker returns** only.

| Measure | Booker | Supplier | Combined |
|---|---:|---:|---:|
| Distance | 40.169 km | 25.550 km | 65.719 km |
| Fuel cost | PKR 281.18 | PKR 766.50 | PKR 1,047.68 |
| Inventory | PKR 0.00 | PKR 10,000.00 | PKR 10,000.00 |
| Fuel + inventory | PKR 281.18 | PKR 10,766.50 | PKR 11,047.68 |

The shared service itinerary measures 25.550 km. The booker adds a 14.619 km return from B002 to B001. Each fuel charge uses unrounded litres and is rounded to two decimal places. The combined fuel charge adds the two individual charges.

## Implementation boundary

The ASP.NET Core MVC backend uses C# for the shortest-path algorithms, visit ordering, path verification, trip costs and result measurements. The optional data importer and checks also use C#. The browser uses HTML, CSS and JavaScript for the selectors, saved vehicle settings, network drawing and the interactive distance-limit display. The system clock measures the shortest-path calculations.

## Use SQL Server Express

For the SQL Server version, install SQL Server Express and use a dedicated database. The example below uses the usual local Windows instance and Windows authentication. Change the instance name if yours differs.

1. In SQL Server Management Studio, connect to `.\SQLEXPRESS`. Create a database named `RoutePlannerDemo` if it does not already exist.
2. Stop the running app. From the project folder, use PowerShell to import the snapshot and start the SQL-backed app.

```powershell
$env:ConnectionStrings__SqlServer = 'Server=.\SQLEXPRESS;Database=RoutePlannerDemo;Integrated Security=True;Encrypt=True;TrustServerCertificate=True'
dotnet run -c Release -- --seed-sqlserver
$env:Database__Provider = 'SqlServer'
dotnet run -c Release -- --urls http://localhost:5000
```

The certificate setting is for a local development instance. The import requires permission to create a schema and tables and write rows in the selected database. Running the seed again **replaces all rows** in `RoutePlanner.Hubs`, `RoutePlanner.Locations`, and `RoutePlanner.Distances` in one transaction. A failed import rolls back. Restart the app after a successful refresh to clear cached graphs. To return to SQLite, stop the app, set `$env:Database__Provider = 'Sqlite'`, and run the last command again.

## Data and routing

The research dataset contains **20 hubs, 75 branches, and 1,500 customers**. A hub is a distribution area. For example, the Thatta branch belongs to the Karachi hub. Distances estimate travel using the modeled Haversine distance multiplied by 1.25. The database stores the supplied values in integer metres with one row for each of the **1,239,525** distinct unordered pairs. The distance matrix uses each distance in both directions and assigns zero to self-distance.

The hub and location-type filters determine which nodes a path may use in transit. A service visit occurs at a scheduled stop. Passing through a location on the way to another stop does not complete its service visit. Every visit rule refers to service stops.

| Component | How it works |
|---|---|
| `Routing/ShortestPaths.cs` | Hand-written array-based Dijkstra finds paths from one source in O(V²) time. Floyd–Warshall computes all pairs in O(V³) time and O(V²) space. Each records the information needed to reconstruct the legs. |
| `Routing/VisitGroups.cs` | Chains visits that must be immediately consecutive, applies precedence and last-stop rules, and checks for conflicts. For a one-way trip, “last” is the fixed end. For a round trip, it is the final service visit before returning to the start. |
| `Routing/RouteEngine.cs` | With at most eight unpinned visit groups, it searches feasible orders exactly and prunes orders whose partial cost already exceeds or equals the best. For larger sets, it repeatedly chooses the nearest eligible group. The result reports whether the rules forced a unique order. |

In the Karachi demo, the two algorithms calculate leg distances. The visit-order step decides which customer to serve first. Vehicle and fuel settings determine each traveler’s cost for the calculated distance.

## Run the C# checks

Run this command from the directory containing `RoutePlanner.csproj`. It uses the configured database and exits after the checks.

```sh
dotnet run -c Release -- --check
```

`checks/PlannerChecks.cs` runs 42 scenarios against the C# planning service, covering one-way, round-trip, paired and invalid inputs. It checks route order, distances, fuel, costs, constraints and computation counts. `checks/GraphChecks.cs` runs 10 scenarios to verify the network, path segments, returns and distance rankings against the database and calculated itinerary. These checks run directly on the service and its result models. They do not launch a browser.

## Rebuild the SQLite database from the original data

The app includes a ready-to-use `Data/distribution.db`. Only follow these steps if you want to rebuild it from the original data.

1. Put the six original CSV files, including `README.csv`, in one input folder.
2. Use **Extract All** on `Customer_customer_km_corrected.zip` to place its 16 CSV blocks in the same folder or a subfolder. The importer uses ordinary file input and a handwritten CSV reader.
3. From the project folder, run the C# importer with a separate output filename.

```sh
dotnet run -c Release -- --build-snapshot "path/to/input-folder" "Data/rebuilt.db"
```

`tools/SnapshotCsv.cs` reads the CSV fields. `tools/SnapshotBuilder.cs` checks all 16 customer blocks, matrix IDs, symmetry, self-distances, hub totals, customer assignments and SQLite integrity. A successful import replaces the file at the specified destination. The default is `Data/distribution.db` when the output argument is omitted. Stop the app before replacing the database it uses. To open another snapshot, set `Database__SnapshotPath` to its absolute path. For SQL Server, rerun the seed after rebuilding.
