using System.Data.Common;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace RoutePlanner.Data;

public sealed record Location(string Id, string Name, string Hub, bool IsBranch);

public sealed class DistributionStore
{
    private readonly bool useSqlServer;
    private readonly string snapshotPath;
    private readonly string? serverConnectionString;

    public DistributionStore(IConfiguration configuration, IWebHostEnvironment env)
    {
        var provider = configuration["Database:Provider"] ?? "Sqlite";
        useSqlServer = provider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase);
        if (!useSqlServer && !provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Database:Provider must be Sqlite or SqlServer.");

        snapshotPath = Path.GetFullPath(configuration["Database:SnapshotPath"] ?? "Data/distribution.db", env.ContentRootPath);
        serverConnectionString = configuration.GetConnectionString("SqlServer");
    }

    private string Prefix => useSqlServer ? "RoutePlanner." : "";

    internal SqliteConnection OpenSnapshot()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = snapshotPath,
            Mode = SqliteOpenMode.ReadOnly
        }.ToString());
        connection.Open();
        return connection;
    }

    private SqlConnection OpenSqlServer()
    {
        if (string.IsNullOrWhiteSpace(serverConnectionString))
            throw new InvalidOperationException("Set ConnectionStrings:SqlServer to the dedicated application database.");
        var settings = new SqlConnectionStringBuilder(serverConnectionString);
        string database = settings.InitialCatalog.Trim();
        if (database.Length == 0 || database.Equals("master", StringComparison.OrdinalIgnoreCase)
            || database.Equals("tempdb", StringComparison.OrdinalIgnoreCase)
            || database.Equals("model", StringComparison.OrdinalIgnoreCase)
            || database.Equals("msdb", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Choose a dedicated application database in Initial Catalog.");
        var connection = new SqlConnection(settings.ConnectionString);
        connection.Open();
        return connection;
    }

    private DbConnection OpenDatabase() => useSqlServer ? OpenSqlServer() : OpenSnapshot();

    public Location[] GetLocations()
    {
        using var connection = OpenDatabase();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT l.Id, l.Name, h.Name, l.IsBranch, COUNT(*) OVER ()
            FROM {Prefix}Locations l JOIN {Prefix}Hubs h ON h.Id = l.HubId
            ORDER BY l.Node
            """;
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return [];
        var result = new Location[reader.GetInt32(4)];
        int count = 0;
        do
        {
            result[count++] = new Location(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3));
        }
        while (reader.Read());
        return result;
    }

    public int[,] GetDistances(Location[] nodes)
    {
        var matrix = new int[nodes.Length, nodes.Length];
        if (nodes.Length == 0) return matrix;

        using var connection = OpenDatabase();
        // Read the selected keys in database order. Keep the caller's original matrix index.
        int[] keys = new int[nodes.Length];
        int[] localIndices = new int[nodes.Length];
        int selected = 0, databaseCount = 0;
        using (var lookup = connection.CreateCommand())
        {
            lookup.CommandText = $"SELECT Id, Node FROM {Prefix}Locations ORDER BY Node";
            using var reader = lookup.ExecuteReader();
            while (reader.Read())
            {
                databaseCount++;
                string id = reader.GetString(0);
                // Normal scopes preserve database order. Other callers may supply any order.
                int local = selected;
                if (local == nodes.Length || nodes[local].Id != id)
                {
                    local = 0;
                    while (local < nodes.Length && nodes[local].Id != id) local++;
                }
                if (local == nodes.Length) continue;
                keys[selected] = reader.GetInt32(1);
                localIndices[selected] = local;
                selected++;
            }
        }
        if (selected != nodes.Length)
            throw new ArgumentException("The selection contains an unknown or repeated location.", nameof(nodes));
        if (selected == 1) return matrix;

        int first = keys[0], last = keys[selected - 1];
        bool contiguous = (long)last - first + 1 == selected;
        int LocalIndex(int key)
        {
            if (contiguous && key >= first && key <= last) return localIndices[key - first];
            int low = 0, high = selected - 1;
            while (low <= high)
            {
                int middle = low + (high - low) / 2;
                if (keys[middle] == key) return localIndices[middle];
                if (keys[middle] < key) low = middle + 1;
                else high = middle - 1;
            }
            throw new InvalidDataException("Distance row refers to an unexpected location.");
        }

        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT NodeA, NodeB, Metres FROM {Prefix}Distances";
        if (selected < databaseCount && contiguous)
        {
            command.CommandText += " WHERE NodeA >= @first AND NodeB <= @last";
            AddParameter(command, "@first", first);
            AddParameter(command, "@last", last);
        }
        else if (selected < databaseCount)
        {
            string parameters = "";
            for (int i = 0; i < selected; i++)
            {
                string name = "@n" + i;
                AddParameter(command, name, keys[i]);
                parameters += (i == 0 ? "" : ",") + name;
            }
            command.CommandText += $" WHERE NodeA IN ({parameters}) AND NodeB IN ({parameters})";
        }

        using var edges = command.ExecuteReader();
        var seen = 0;
        while (edges.Read())
        {
            int a = LocalIndex(edges.GetInt32(0)), b = LocalIndex(edges.GetInt32(1));
            var distance = edges.GetInt32(2);
            if (distance < 0) throw new InvalidDataException("Negative database distance.");
            matrix[a, b] = distance;
            matrix[b, a] = distance;
            seen++;
        }
        // The database primary key and check constraint allow one row per unordered pair.
        if (seen != (long)nodes.Length * (nodes.Length - 1) / 2)
            throw new InvalidDataException("Missing distance between requested locations. Rebuild or reseed the database.");
        return matrix;
    }

    private static void AddParameter(DbCommand command, string name, int value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    public void SeedSqlServer()
    {
        using var snapshot = OpenSnapshot();
        using var target = OpenSqlServer();
        SqlServerSeed.Import(snapshot, target);
    }
}
