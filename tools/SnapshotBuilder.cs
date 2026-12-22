using Microsoft.Data.Sqlite;

namespace RoutePlanner.Tools;

public static class SnapshotBuilder
{
    private const int Branches = 75;
    private const int Customers = 1500;
    private const int Locations = Branches + Customers;
    private const int Block = 375;

    private sealed record Hub(string Id, string Name, int BranchCount, int CustomerCount);
    private sealed record Place(string Id, string Name, int HubIndex, double Latitude, double Longitude,
        string Status, string? Url, int? AssignedNode, int? AssignedMetres, string? Market, string? Type);

    public static void Build(string inputRoot, string outputPath)
    {
        var hubs = ReadHubs(inputRoot);
        var places = new Place[Locations];
        ReadPlaces(inputRoot, hubs, places, branches: true);
        ReadPlaces(inputRoot, hubs, places, branches: false);
        int[,] distances = ReadDistances(inputRoot);
        Validate(hubs, places, distances);

        // Build beside the destination, then publish the checked database in one move.
        string output = Path.GetFullPath(outputPath);
        string directory = Path.GetDirectoryName(output)!;
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, Path.GetRandomFileName());
        using (File.Open(temporary, FileMode.CreateNew, FileAccess.Write)) { }
        try
        {
            WriteDatabase(temporary, hubs, places, distances);
            File.Move(temporary, output, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
        Console.WriteLine($"Saved {hubs.Length} hubs, {Locations} locations and {Locations * (Locations - 1) / 2} distances to {output}.");
    }

    private static string Source(string root, string name)
    {
        var files = Directory.GetFiles(root, name, SearchOption.AllDirectories);
        if (files.Length != 1) throw new InvalidDataException($"Expected one {name}, found {files.Length}.");
        return files[0];
    }

    private static Hub[] ReadHubs(string root)
    {
        using var reader = File.OpenText(Source(root, "Cities.csv"));
        var csv = new SnapshotCsv(reader, "Cities.csv", 8);
        var hubs = new Hub[20];
        int count = 0;
        while (csv.Read())
        {
            string id = csv["City_ID"], name = csv["City_hub"];
            if (count == hubs.Length || id.Length == 0 || name.Length == 0)
                throw new InvalidDataException("Unexpected hub in Cities.csv.");
            for (int i = 0; i < count; i++)
                if (hubs[i].Name == name || hubs[i].Id == id)
                    throw new InvalidDataException($"Duplicate hub {name} or {id}.");
            hubs[count++] = new Hub(id, name, Integer(csv["Total_branches"]), Integer(csv["Total_customers"]));
        }
        if (count != hubs.Length) throw new InvalidDataException("Expected 20 city hubs.");
        return hubs;
    }

    private static void ReadPlaces(string root, Hub[] hubs, Place[] places, bool branches)
    {
        string file = branches ? "Branches.csv" : "Customers.csv";
        using var reader = File.OpenText(Source(root, file));
        var csv = new SnapshotCsv(reader, file, branches ? 7 : 10);
        int count = 0;
        while (csv.Read())
        {
            string id = csv[branches ? "Branch_ID" : "Customer_ID"];
            int index = NodeIndex(id, branches);
            if (places[index] != null) throw new InvalidDataException($"Duplicate location {id}.");
            int hub = 0;
            string name = csv["City_hub"];
            while (hub < hubs.Length && hubs[hub].Name != name) hub++;
            if (hub == hubs.Length) throw new InvalidDataException($"Unknown hub for {id}.");
            if (branches)
            {
                string url = csv["Source_URL"];
                places[index] = new Place(id, csv["Published_branch_name"], hub,
                    Coordinate(csv["Approx_latitude"]), Coordinate(csv["Approx_longitude"]), csv["Record_status"],
                    url.Length == 0 ? null : url, null, null, null, null);
            }
            else
            {
                int branch = NodeIndex(csv["Assigned_branch"], branches: true);
                places[index] = new Place(id, csv["Customer_name"], hub,
                    Coordinate(csv["Synthetic_latitude"]), Coordinate(csv["Synthetic_longitude"]), csv["Record_status"],
                    null, branch + 1, Metres(csv["Assigned_distance_km"]), csv["Market"], csv["Type"]);
            }
            count++;
        }
        if (count != (branches ? Branches : Customers))
            throw new InvalidDataException($"Missing locations in {file}.");
    }

    private static int Integer(string value, int start = 0)
    {
        if (start >= value.Length) throw new InvalidDataException($"Missing digits in '{value}'.");
        int result = 0;
        for (int i = start; i < value.Length; i++)
        {
            int digit = value[i] - '0';
            if (digit < 0 || digit > 9) throw new InvalidDataException($"Expected digits in '{value}'.");
            result = checked(result * 10 + digit);
        }
        return result;
    }

    // The supplied IDs are contiguous. Database keys are one-based, arrays zero-based.
    private static int NodeIndex(string id, bool branches)
    {
        if (id.Length != (branches ? 4 : 5) || id[0] != (branches ? 'B' : 'C'))
            throw new InvalidDataException($"Unexpected location ID '{id}'.");
        int number = Integer(id, 1);
        if (number < 1 || number > (branches ? Branches : Customers))
            throw new InvalidDataException($"Location ID '{id}' is out of range.");
        return (branches ? 0 : Branches) + number - 1;
    }

    private static double Coordinate(string value)
    {
        long digits = 0, scale = 1;
        bool fractional = false;
        if (value.Length == 0 || value[0] < '0' || value[0] > '9')
            throw new InvalidDataException($"Invalid coordinate '{value}'.");
        foreach (char c in value)
        {
            if (c == '.' && !fractional) { fractional = true; continue; }
            if (c < '0' || c > '9') throw new InvalidDataException($"Invalid coordinate '{value}'.");
            digits = checked(digits * 10 + (c - '0'));
            if (fractional) scale = checked(scale * 10);
        }
        return digits / (double)scale;
    }

    // Accumulate whole metres directly so all supplied decimal distances remain exact.
    private static int Metres(string value)
    {
        int result = 0, decimals = -1;
        if (value.Length == 0 || value[0] < '0' || value[0] > '9')
            throw new InvalidDataException($"Invalid distance '{value}'.");
        foreach (char c in value)
        {
            if (c == '.' && decimals < 0) { decimals = 0; continue; }
            if (c < '0' || c > '9' || decimals == 3)
                throw new InvalidDataException($"Invalid distance '{value}'.");
            result = checked(result * 10 + (c - '0'));
            if (decimals >= 0) decimals++;
        }
        if (decimals < 0) decimals = 0;
        for (int i = decimals; i < 3; i++) result = checked(result * 10);
        return result;
    }

    private static void CheckDistanceModel(string root)
    {
        using var reader = File.OpenText(Source(root, "README.csv"));
        var csv = new SnapshotCsv(reader, "README.csv", 2);
        const string model = "Haversine";
        while (csv.Read())
        {
            if (csv["Item"] != "Distance") continue;
            string description = csv["Description"];
            for (int start = 0; start + model.Length <= description.Length; start++)
            {
                int i = 0;
                while (i < model.Length && description[start + i] == model[i]) i++;
                if (i == model.Length) return;
            }
        }
        throw new InvalidDataException("The supplied symmetric distance model is required.");
    }

    private static int[,] ReadDistances(string root)
    {
        CheckDistanceModel(root);
        var distances = new int[Locations, Locations];
        const string branchFile = "Branch_branch_km.csv";
        const string customerFile = "Branch_customer_km.csv";
        using (var reader = File.OpenText(Source(root, branchFile)))
            ReadBlock(reader, branchFile, distances, 0, Branches, 0, Branches);
        using (var reader = File.OpenText(Source(root, customerFile)))
            ReadBlock(reader, customerFile, distances, Branches, Customers, 0, Branches);
        for (int customer = Branches; customer < Locations; customer++)
            for (int branch = 0; branch < Branches; branch++)
                distances[branch, customer] = distances[customer, branch];

        // The 16 customer blocks are ordinary CSV inputs after extracting the supplied archive.
        var blocks = Directory.GetFiles(root, "Customer_customer_rows_*.csv", SearchOption.AllDirectories);
        if (blocks.Length != (Customers / Block) * (Customers / Block))
            throw new InvalidDataException("Extract all 16 CSV blocks from Customer_customer_km_corrected.zip into the input folder first.");
        for (int row = 0; row < Customers; row += Block)
        {
            for (int col = 0; col < Customers; col += Block)
            {
                string name = $"Customer_customer_rows_{row + 1:D4}-{row + Block:D4}_cols_{col + 1:D4}-{col + Block:D4}.csv";
                using var reader = File.OpenText(Source(root, name));
                ReadBlock(reader, name, distances, Branches + row, Block, Branches + col, Block);
            }
        }
        return distances;
    }

    private static void ReadBlock(TextReader reader, string file, int[,] distances,
        int rowStart, int rows, int columnStart, int columns)
    {
        var csv = new SnapshotCsv(reader, file, columns + 1);
        int[] destinations = new int[columns];
        bool[] seenColumns = new bool[columns];
        bool[] seenRows = new bool[rows];
        for (int i = 0; i < columns; i++)
        {
            int column = NodeIndex(csv.Header(i + 1), columnStart == 0);
            if (column < columnStart || column >= columnStart + columns || seenColumns[column - columnStart])
                throw new InvalidDataException($"Repeated or unexpected column in {file}.");
            seenColumns[column - columnStart] = true;
            destinations[i] = column;
        }
        int count = 0;
        while (csv.Read())
        {
            int row = NodeIndex(csv[0], rowStart == 0);
            if (row < rowStart || row >= rowStart + rows || seenRows[row - rowStart])
                throw new InvalidDataException($"Repeated or unexpected row in {file}.");
            seenRows[row - rowStart] = true;
            for (int i = 0; i < columns; i++)
                distances[row, destinations[i]] = Metres(csv[i + 1]);
            count++;
        }
        if (count != rows) throw new InvalidDataException($"Missing rows in {file}.");
    }

    private static void Validate(Hub[] hubs, Place[] places, int[,] distances)
    {
        int[] branches = new int[hubs.Length], customers = new int[hubs.Length];
        for (int i = 0; i < places.Length; i++)
        {
            var place = places[i];
            if (place.AssignedNode is int node)
            {
                customers[place.HubIndex]++;
                if (places[node - 1].HubIndex != place.HubIndex || distances[i, node - 1] != place.AssignedMetres)
                    throw new InvalidDataException($"Invalid assignment for {place.Id}.");
            }
            else branches[place.HubIndex]++;
            if (distances[i, i] != 0) throw new InvalidDataException($"Nonzero diagonal at {place.Id}.");
            for (int j = i + 1; j < places.Length; j++)
                if (distances[i, j] != distances[j, i])
                    throw new InvalidDataException($"Asymmetric distance for {place.Id} and {places[j].Id}.");
        }
        for (int i = 0; i < hubs.Length; i++)
            if (branches[i] != hubs[i].BranchCount || customers[i] != hubs[i].CustomerCount)
                throw new InvalidDataException($"Hub counts disagree for {hubs[i].Id}.");
    }

    private const string Schema = """
        CREATE TABLE Hubs (Id TEXT PRIMARY KEY, Name TEXT NOT NULL UNIQUE) WITHOUT ROWID;
        CREATE TABLE Locations (
            Node INTEGER PRIMARY KEY, Id TEXT NOT NULL UNIQUE, Name TEXT NOT NULL,
            HubId TEXT NOT NULL REFERENCES Hubs(Id), IsBranch INTEGER NOT NULL CHECK(IsBranch IN (0,1)),
            AssignedBranch INTEGER REFERENCES Locations(Node), Latitude REAL NOT NULL, Longitude REAL NOT NULL,
            Market TEXT, CustomerType TEXT, RecordStatus TEXT NOT NULL, SourceUrl TEXT, AssignedMetres INTEGER
        );
        CREATE TABLE Distances (
            NodeA INTEGER NOT NULL REFERENCES Locations(Node), NodeB INTEGER NOT NULL REFERENCES Locations(Node),
            Metres INTEGER NOT NULL CHECK(Metres >= 0), PRIMARY KEY(NodeA,NodeB), CHECK(NodeA < NodeB)
        ) WITHOUT ROWID;
        """;

    private static void WriteDatabase(string path, Hub[] hubs, Place[] places, int[,] distances)
    {
        var options = new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true, Pooling = false };
        using var connection = new SqliteConnection(options.ToString());
        connection.Open();
        using (var transaction = connection.BeginTransaction())
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = Schema;
            command.ExecuteNonQuery();
            command.CommandText = "INSERT INTO Hubs VALUES ($id, $name)";
            foreach (var hub in hubs)
            {
                command.Parameters.Clear();
                command.Parameters.AddWithValue("$id", hub.Id);
                command.Parameters.AddWithValue("$name", hub.Name);
                command.ExecuteNonQuery();
            }
            command.CommandText = """
                INSERT INTO Locations VALUES ($node, $id, $name, $hub, $branch, $assigned,
                    $latitude, $longitude, $market, $type, $status, $url, $metres)
                """;
            for (int i = 0; i < places.Length; i++)
            {
                var location = places[i];
                command.Parameters.Clear();
                command.Parameters.AddWithValue("$node", i + 1);
                command.Parameters.AddWithValue("$id", location.Id);
                command.Parameters.AddWithValue("$name", location.Name);
                command.Parameters.AddWithValue("$hub", hubs[location.HubIndex].Id);
                command.Parameters.AddWithValue("$branch", i < Branches ? 1 : 0);
                command.Parameters.AddWithValue("$assigned", (object?)location.AssignedNode ?? DBNull.Value);
                command.Parameters.AddWithValue("$latitude", location.Latitude);
                command.Parameters.AddWithValue("$longitude", location.Longitude);
                command.Parameters.AddWithValue("$market", (object?)location.Market ?? DBNull.Value);
                command.Parameters.AddWithValue("$type", (object?)location.Type ?? DBNull.Value);
                command.Parameters.AddWithValue("$status", location.Status);
                command.Parameters.AddWithValue("$url", (object?)location.Url ?? DBNull.Value);
                command.Parameters.AddWithValue("$metres", (object?)location.AssignedMetres ?? DBNull.Value);
                command.ExecuteNonQuery();
            }
            command.CommandText = "INSERT INTO Distances VALUES ($a, $b, $distance)";
            command.Parameters.Clear();
            var a = command.Parameters.Add("$a", SqliteType.Integer);
            var b = command.Parameters.Add("$b", SqliteType.Integer);
            var distance = command.Parameters.Add("$distance", SqliteType.Integer);
            command.Prepare();
            for (int i = 0; i < Locations; i++)
            {
                a.Value = i + 1;
                for (int j = i + 1; j < Locations; j++)
                {
                    b.Value = j + 1;
                    distance.Value = distances[i, j];
                    command.ExecuteNonQuery();
                }
            }
            transaction.Commit();
        }
        using var check = connection.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM Distances";
        if ((long)check.ExecuteScalar()! != (long)Locations * (Locations - 1) / 2)
            throw new InvalidDataException("Incorrect number of distance pairs.");
        check.CommandText = "PRAGMA integrity_check";
        if ((string?)check.ExecuteScalar() != "ok") throw new InvalidDataException("SQLite integrity check failed.");
    }
}
