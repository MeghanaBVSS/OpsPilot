using System.Security.Cryptography;
using System.Text;
using OpsPilot.Application.Utilities;

namespace OpsPilot.Tests.Intelligence;

public class FingerprintTests
{
    [Fact]
    public void PatternKeyUsesServiceDiagnosticTypeAndSource()
    {
        var id = Guid.NewGuid();
        var key = ErrorFingerprint.Generate(id, "Order 11 failed", "TimeoutException: first", " API ");
        Assert.Matches("^[a-f0-9]{64}$", key);
        Assert.Equal(key, ErrorFingerprint.Generate(id, "Order 22 failed", "TimeoutException: second", "API"));
        Assert.NotEqual(key, ErrorFingerprint.Generate(Guid.NewGuid(), "Order 11 failed", "TimeoutException", "API"));
        Assert.NotEqual(key, ErrorFingerprint.Generate(id, "Order 11 failed", "SqlException", "API"));
        Assert.NotEqual(key, ErrorFingerprint.Generate(id, "Order 11 failed", "TimeoutException", "DB"));
        Assert.NotEqual(key, ErrorFingerprint.Generate(id, "Order 11 rejected", "TimeoutException", "API"));
    }

    [Fact]
    public void AlertHashStillUsesOriginalCanonicalForm()
    {
        var id = Guid.NewGuid();
        var bytes = Encoding.UTF8.GetBytes($"{id:D}|service_down");
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)),
            AlertFingerprintGenerator.Generate(id, " SERVICE_DOWN "));
    }
}
