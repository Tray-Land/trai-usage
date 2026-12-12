namespace TraiUsage.Usage;

/// <summary>Stable keys and storage format for per-card settings.</summary>
internal static class UsageCardSelection
{
    public static string KeyOf(UsageProvider provider, UsageLimit limit) =>
        string.Join(':', provider, limit.Kind, Uri.EscapeDataString(limit.Model ?? string.Empty));

    public static IReadOnlyList<string> Parse(string? stored) =>
        string.IsNullOrEmpty(stored)
            ? Array.Empty<string>()
            : [.. stored.Split('|', StringSplitOptions.RemoveEmptyEntries).Distinct()];

    public static string Format(IEnumerable<string> cards) =>
        cards.Any() ? string.Join('|', cards) : string.Empty;

    public static IReadOnlyList<string> Set(
        IReadOnlyCollection<string> cards,
        string key,
        bool selected) =>
        selected
            ? cards.Append(key).Distinct().ToArray()
            : cards.Where(value => value != key).ToArray();
}
