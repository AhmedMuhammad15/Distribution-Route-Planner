namespace RoutePlanner.Tools;

// Reuse the same field buffer and row for the large distance tables.
internal sealed class SnapshotCsv
{
    private readonly TextReader reader;
    private readonly string name;
    private readonly string[] header;
    private readonly string[] fields;
    private char[] buffer = new char[128];
    private int row;

    internal SnapshotCsv(TextReader reader, string name, int columns)
    {
        this.reader = reader;
        this.name = name;
        header = new string[columns];
        fields = new string[columns];
        if (!ReadRow(header)) throw new InvalidDataException($"Empty input: {name}.");
    }

    internal bool Read() => ReadRow(fields);
    internal string Header(int column) => header[column];
    internal string this[int column] => fields[column];

    internal string this[string field]
    {
        get
        {
            for (int i = 0; i < header.Length; i++)
                if (header[i] == field) return fields[i];
            throw new InvalidDataException($"Missing {field} column in {name}.");
        }
    }

    private bool ReadRow(string[] destination)
    {
        if (reader.Peek() < 0) return false;
        row++;
        for (int column = 0; column < destination.Length; column++)
        {
            int length = 0;
            bool quoted = reader.Peek() == '"';
            if (quoted) reader.Read();
            int symbol;
            while (true)
            {
                symbol = reader.Read();
                if (quoted && symbol == '"')
                {
                    symbol = reader.Read();
                    if (symbol != '"') break;
                }
                else if (!quoted && symbol is -1 or ',' or '\r' or '\n') break;
                else if (symbol < 0 || symbol == '"')
                    throw new InvalidDataException($"Invalid quotes in {name}, row {row}.");

                if (length == buffer.Length)
                {
                    var larger = new char[buffer.Length * 2];
                    for (int i = 0; i < length; i++) larger[i] = buffer[i];
                    buffer = larger;
                }
                buffer[length++] = (char)symbol;
            }

            destination[column] = new string(buffer, 0, length);
            bool last = column == destination.Length - 1;
            if (last ? symbol is not (-1 or '\r' or '\n') : symbol != ',')
                throw new InvalidDataException($"Unexpected columns in {name}, row {row}.");
            if (symbol == '\r' && reader.Peek() == '\n') reader.Read();
        }
        return true;
    }
}
