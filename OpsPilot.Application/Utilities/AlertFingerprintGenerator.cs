
using System.Security.Cryptography;
using System.Text;

namespace OpsPilot.Application.Utilities;

public static class AlertFingerprintGenerator
{
    public static string Generate(
        Guid serviceId,
        string alertType)
    {
        var input =
            $"{serviceId:D}|{alertType.Trim().ToLowerInvariant()}";

        return FingerprintHash.Compute(input);
    }
}

internal static class FingerprintHash
{
    public static string Compute(string input) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
}
