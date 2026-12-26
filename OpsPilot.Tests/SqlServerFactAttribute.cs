namespace OpsPilot.Tests;

internal sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPSPILOT_TEST_SQLSERVER")))
            Skip = "Set OPSPILOT_TEST_SQLSERVER to a migrated test database to run this test.";
    }
}
