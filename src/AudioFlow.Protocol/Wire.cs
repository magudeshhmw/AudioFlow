using System.Text;

namespace AudioFlow.Protocol;

/// <summary>Enum ↔ wire name (PascalCase member → snake_case), cached per enum type.</summary>
public static class Wire
{
    private static class Names<T> where T : struct, Enum
    {
        public static readonly T[] Values = Enum.GetValues<T>();
        public static readonly string[] Wire = Values.Select(v => ToSnake(v.ToString())).ToArray();
        public static readonly Dictionary<string, T> ByName =
            Values.Select((v, i) => (v, i)).ToDictionary(p => Wire[p.i], p => p.v, StringComparer.Ordinal);
    }

    public static string Name<T>(T value) where T : struct, Enum =>
        Names<T>.Wire[Array.IndexOf(Names<T>.Values, value)];

    public static bool TryParse<T>(string name, out T value) where T : struct, Enum =>
        Names<T>.ByName.TryGetValue(name, out value);

    /// <summary>Sorted in declaration (canonical) order, duplicates removed.</summary>
    public static IReadOnlyList<T> Canonical<T>(IEnumerable<T> values) where T : struct, Enum
    {
        var set = values.ToHashSet();
        return Names<T>.Values.Where(set.Contains).ToArray();
    }

    internal static string ToSnake(string pascal)
    {
        var sb = new StringBuilder(pascal.Length + 8);
        for (int i = 0; i < pascal.Length; i++)
        {
            char c = pascal[i];
            if (char.IsUpper(c))
            {
                if (i > 0) sb.Append('_');
                sb.Append(char.ToLowerInvariant(c));
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }
}
