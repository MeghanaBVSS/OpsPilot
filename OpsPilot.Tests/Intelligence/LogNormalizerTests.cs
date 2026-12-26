using OpsPilot.Application.Utilities;

namespace OpsPilot.Tests.Intelligence;

public class LogNormalizerTests
{
    [Theory]
    [InlineData("Order 1234 timed out", "Order 856 timed out")]
    [InlineData("OrderId=ORD-22 error 500", "OrderId=ORD-456 error 500")]
    [InlineData("request_id: abc-123 failed", "request_id: xyz-789 failed")]
    [InlineData("2025-12-01T02:03:04.112Z x", "2025-10-01 02:03:04+02:00 x")]
    [InlineData("id 12345678-1234-abcd-5678-0123456789ab", "id 99999999-1234-1234-abcd-123456789abc")]
    [InlineData("  timeout\n at   gateway", "timeout at gateway")]
    public void VariableTokensNormalizeDeterministically(string first, string second)
    {
        var normalized = LogNormalizer.Normalize(first);
        Assert.Equal(normalized, LogNormalizer.Normalize(second));
        Assert.Equal(normalized, LogNormalizer.Normalize(normalized));
    }

    [Theory]
    [InlineData("HTTP 503 for order 11", "HTTP 504 for order 22")]
    [InlineData("SQL error 2601", "SQL error 2627")]
    [InlineData("timeout after 30s", "timeout after 60s")]
    [InlineData("Request failed", "Request cancelled")]
    public void KeepsDiagnostics(string a, string b) =>
        Assert.NotEqual(LogNormalizer.Normalize(a), LogNormalizer.Normalize(b));

    [Fact]
    public void ExtractsTypeWithoutExceptionDetails()
    {
        Assert.Equal("System.TimeoutException", LogNormalizer.ExceptionType("System.TimeoutException: example"));
        Assert.Empty(LogNormalizer.ExceptionType(null));
        Assert.Empty(LogNormalizer.ExceptionType("arbitrary text"));
        Assert.Throws<ArgumentNullException>(() => LogNormalizer.Normalize(null!));
    }
}
