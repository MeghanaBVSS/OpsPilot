using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OpsPilot.Infrastructure.Persistence;

internal static class ContainerDatabase
{
    // Deliberately ignore developer connection strings, even when inherited from the host.
    private static string Required(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
            ? value : throw new InvalidOperationException($"Missing {name}.");

    private static string Connection(string user, string password) => new SqlConnectionStringBuilder
    {
        DataSource = "tcp:sql,1433",
        InitialCatalog = "OpsPilotContainer",
        UserID = user,
        Password = password,
        Encrypt = SqlConnectionEncryptOption.Mandatory,
        TrustServerCertificate = true, // Isolated SQL container uses its generated server certificate.
        ConnectTimeout = 30,
        PersistSecurityInfo = false
    }.ConnectionString;

    public static string RuntimeConnection() => Connection("opspilot_app", Required("OPS_DB_PASSWORD"));

    public static async Task MigrateAsync()
    {
        var options = new DbContextOptionsBuilder<OpsPilotDbContext>()
            .UseSqlServer(Connection("sa", Required("MSSQL_SA_PASSWORD")), sql => sql.CommandTimeout(150))
            .Options;
        await using var db = new OpsPilotDbContext(options);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        var token = timeout.Token;
        await db.Database.MigrateAsync(token);

        // Parameterize the password and quote it inside SQL Server. Never rotate an existing login here.
        await using var connection = new SqlConnection(db.Database.GetConnectionString());
        await connection.OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            IF SUSER_ID(N'opspilot_app') IS NULL
            BEGIN
                DECLARE @ddl nvarchar(max) =
                    N'CREATE LOGIN [opspilot_app] WITH PASSWORD = ' + QUOTENAME(@password, '''') +
                    N', CHECK_POLICY = ON, CHECK_EXPIRATION = OFF';
                EXEC sys.sp_executesql @ddl;
            END;
            IF USER_ID(N'opspilot_app') IS NULL
                CREATE USER [opspilot_app] FOR LOGIN [opspilot_app];
            IF IS_ROLEMEMBER(N'db_datareader', N'opspilot_app') = 0
                ALTER ROLE db_datareader ADD MEMBER [opspilot_app];
            IF IS_ROLEMEMBER(N'db_datawriter', N'opspilot_app') = 0
                ALTER ROLE db_datawriter ADD MEMBER [opspilot_app];
            """;
        var password = Required("OPS_DB_PASSWORD");
        if (password.Length is < 20 or > 128) throw new InvalidOperationException("Invalid SQL password length.");
        command.Parameters.Add("@password", System.Data.SqlDbType.NVarChar, 128).Value = password;
        await command.ExecuteNonQueryAsync(token);
        await using var runtime = new SqlConnection(RuntimeConnection());
        await runtime.OpenAsync(token);
        Console.WriteLine("Container migrations complete. Runtime login verified.");
    }
}
