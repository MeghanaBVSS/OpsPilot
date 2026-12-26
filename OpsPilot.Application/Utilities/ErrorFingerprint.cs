using System.Text.Json;

namespace OpsPilot.Application.Utilities;

public static class ErrorFingerprint
{
    public static string Generate(Guid serviceId, string message, string? exception, string? source)
    {
        // A versioned ordered array preserves field boundaries even when text contains delimiters.
        var fields = new[]
        {
            "v1", serviceId.ToString("D"), LogNormalizer.Normalize(message),
            LogNormalizer.ExceptionType(exception), source?.Trim() ?? ""
        };
        return FingerprintHash.Compute(JsonSerializer.Serialize(fields));
    }
}
