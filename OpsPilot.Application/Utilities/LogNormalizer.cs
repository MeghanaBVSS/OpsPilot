using System.Text.RegularExpressions;

namespace OpsPilot.Application.Utilities;

public static class LogNormalizer
{
    private static Regex Pattern(string expression) => new(expression,
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking,
        TimeSpan.FromMilliseconds(250));

    private static readonly Regex Timestamp = Pattern(
        @"\b\d{4}-\d{2}-\d{2}[T ]\d{2}:\d{2}:\d{2}(?:[.,]\d+)?(?:Z|[+-]\d{2}:?\d{2})?\b");
    private static readonly Regex GuidValue = Pattern(
        @"(?i)\b[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}\b");
    private static readonly Regex LabeledId = Pattern(
        @"(?i)\b((?:request|order|trace|span|correlation|transaction|session)[ _-]?id)\b[""']?\s*(?:[:=#]\s*|\s+)[""']?([a-z0-9_./-]+)");
    private static readonly Regex NumberedId = Pattern(
        @"(?i)\b(request|order|transaction)\s*#?\s*\b\d+\b");
    private static readonly Regex Space = Pattern(@"\s+");
    private static readonly Regex TypeName = Pattern(
        @"^\s*([a-zA-Z_][\w.]*?(?:Exception|Error)|Exception|Error)\b");

    public static string Normalize(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var text = Timestamp.Replace(message, "<timestamp>");
        text = LabeledId.Replace(text, m =>
        {
            // Replace only the value. Keep punctuation, field names and diagnostic context.
            var id = m.Groups[2].Value.TrimEnd('.');
            if (id.Length == 0 || (!id.Any(char.IsAsciiDigit) && !m.Value.ContainsAnySeparator()))
                return m.Value;
            return m.Value.Remove(m.Groups[2].Index - m.Index, id.Length)
                .Insert(m.Groups[2].Index - m.Index, "<id>");
        });
        text = NumberedId.Replace(text, "$1 <id>");
        text = GuidValue.Replace(text, "<guid>");
        return Space.Replace(text, " ").Trim();
    }

    private static bool ContainsAnySeparator(this string value) => value.IndexOfAny([':', '=', '#']) >= 0;

    public static string ExceptionType(string? exception) =>
        string.IsNullOrWhiteSpace(exception) ? "" : TypeName.Match(exception).Groups[1].Value;
}
