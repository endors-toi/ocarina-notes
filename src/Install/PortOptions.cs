namespace OcarinaNotes;

public static class PortOptions
{
    public static IReadOnlyDictionary<string, string> Read(string path)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var toml = path.EndsWith(".toml", StringComparison.OrdinalIgnoreCase);
        var table = "";
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        while (reader.ReadLine() is { } raw)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or ';')
                continue;
            if (toml && line[0] == '[')
            {
                var close = line.LastIndexOf(']');
                table = close > 0 ? Unquoted(line[1..close].Trim()) : "";
                continue;
            }
            var cut = line.IndexOf('=');
            if (cut <= 0)
                continue;
            var key = line[..cut].Trim();
            var value = line[(cut + 1)..].Trim();
            values[toml && table.Length > 0 ? $"{table}/{Unquoted(key)}" : key] = toml ? Bare(value) : value;
        }
        return values;
    }

    public static bool On(string value) => value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) || string.Equals(value, "on", StringComparison.OrdinalIgnoreCase);

    static string Bare(string value)
    {
        if (value.Length > 0 && value[0] is '"' or '\'')
        {
            var close = value.IndexOf(value[0], 1);
            return close > 0 ? value[1..close] : value;
        }
        var note = value.IndexOf('#');
        return note < 0 ? value : value[..note].TrimEnd();
    }

    static string Unquoted(string text) => text.Length > 1 && text[0] is '"' or '\'' && text[^1] == text[0] ? text[1..^1] : text;
}
