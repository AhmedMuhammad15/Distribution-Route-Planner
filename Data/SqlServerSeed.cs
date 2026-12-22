using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;

namespace RoutePlanner.Data;

internal static class SqlServerSeed
{
    private const string Schema = """
        DECLARE @result int;
        EXEC @result = sp_getapplock @Resource=N'RoutePlanner.Seed', @LockMode=N'Exclusive', @LockOwner=N'Transaction', @LockTimeout=60000;
        IF @result < 0 THROW 50000, 'Could not acquire the route database seed lock.', 1;
        IF SCHEMA_ID(N'RoutePlanner') IS NULL EXEC(N'CREATE SCHEMA RoutePlanner');
        IF OBJECT_ID(N'RoutePlanner.Hubs', 'U') IS NULL
          CREATE TABLE RoutePlanner.Hubs(Id nvarchar(12) PRIMARY KEY, Name nvarchar(128) NOT NULL UNIQUE);
        IF OBJECT_ID(N'RoutePlanner.Locations', 'U') IS NULL
          CREATE TABLE RoutePlanner.Locations(
            Node int PRIMARY KEY, Id nvarchar(12) NOT NULL UNIQUE, Name nvarchar(256) NOT NULL,
            HubId nvarchar(12) NOT NULL REFERENCES RoutePlanner.Hubs(Id), IsBranch bit NOT NULL,
            AssignedBranch int NULL REFERENCES RoutePlanner.Locations(Node), Latitude float NOT NULL, Longitude float NOT NULL,
            Market nvarchar(256) NULL, CustomerType nvarchar(128) NULL, RecordStatus nvarchar(256) NOT NULL,
            SourceUrl nvarchar(1024) NULL, AssignedMetres int NULL);
        IF OBJECT_ID(N'RoutePlanner.Distances', 'U') IS NULL
          CREATE TABLE RoutePlanner.Distances(
            NodeA int NOT NULL REFERENCES RoutePlanner.Locations(Node), NodeB int NOT NULL REFERENCES RoutePlanner.Locations(Node),
            Metres int NOT NULL CHECK(Metres >= 0), PRIMARY KEY (NodeA, NodeB), CHECK(NodeA < NodeB));
        DELETE FROM RoutePlanner.Distances;
        DELETE FROM RoutePlanner.Locations;
        DELETE FROM RoutePlanner.Hubs;
        """;

    internal static void Import(SqliteConnection source, SqlConnection target)
    {
        // Each copy and all schema changes commit together. A failure restores the previous snapshot.
        using var transaction = target.BeginTransaction();
        using (var setup = new SqlCommand(Schema, target, transaction) { CommandTimeout = 180 })
            setup.ExecuteNonQuery();
        Copy(source, target, transaction, "Hubs", "Id,Name", "Id", 20);
        Copy(source, target, transaction, "Locations",
            "Node,Id,Name,HubId,IsBranch,AssignedBranch,Latitude,Longitude,Market,CustomerType,RecordStatus,SourceUrl,AssignedMetres",
            "Node", 1575);
        Copy(source, target, transaction, "Distances", "NodeA,NodeB,Metres", "NodeA,NodeB", 1239525);
        transaction.Commit();
    }

    private static void Copy(SqliteConnection source, SqlConnection target, SqlTransaction transaction,
                             string table, string columns, string order, int expected)
    {
        using var query = source.CreateCommand();
        query.CommandText = $"SELECT {columns} FROM {table} ORDER BY {order}";
        using var reader = query.ExecuteReader();
        using var copy = new SqlBulkCopy(target, SqlBulkCopyOptions.CheckConstraints | SqlBulkCopyOptions.TableLock, transaction)
        {
            DestinationTableName = "RoutePlanner." + table, BulkCopyTimeout = 180, BatchSize = 8192
        };

        // Explicit types match SQL Server's int/bit columns. SQLite stores every integer as Int64.
        using var chunk = new DataTable();
        for (var i = 0; i < reader.FieldCount; i++)
        {
            var name = reader.GetName(i);
            var type = name switch
            {
                "Node" or "NodeA" or "NodeB" or "Metres" or "AssignedBranch" or "AssignedMetres" => typeof(int),
                "IsBranch" => typeof(bool),
                "Latitude" or "Longitude" => typeof(double),
                _ => typeof(string)
            };
            chunk.Columns.Add(name, type);
            copy.ColumnMappings.Add(name, name);
        }
        var count = 0;
        var values = new object[reader.FieldCount];
        while (reader.Read())
        {
            reader.GetValues(values);
            chunk.Rows.Add(values);
            count++;
            if (chunk.Rows.Count < copy.BatchSize) continue;
            copy.WriteToServer(chunk);
            chunk.Clear();
        }
        if (chunk.Rows.Count > 0) copy.WriteToServer(chunk);
        if (count != expected)
            throw new InvalidDataException($"Snapshot {table} contains {count} rows. Expected {expected}.");
    }
}
