using Microsoft.Data.SqlClient;
using Npgsql;
using System.Data;

var provisionService = Environment.GetEnvironmentVariable("PROVISION_SERVICE");

if (provisionService is "metering" or "payment")
{
    await ProvisionPostgresAsync(provisionService);
    return;
}

if (provisionService is "identity" or "billing" or "rental")
{
    await ProvisionSqlServerAsync(provisionService);
    return;
}

throw new InvalidOperationException("Unknown service to provision.");

static async Task ProvisionPostgresAsync(string provisionService)
{
    var (connectionName, database, role) = provisionService switch
    {
        "metering" => ("MeteringConnection", "metering_db", "metering_app"),
        "payment" => ("PaymentConnection", "payment_db", "payment_app"),
        _ => throw new InvalidOperationException("Unknown PostgreSQL service.")
    };

    var adminConnectionString =
        Environment.GetEnvironmentVariable($"ConnectionStrings__{connectionName}")
        ?? throw new InvalidOperationException($"Missing {connectionName}.");

    var password = Environment.GetEnvironmentVariable("PROVISION_APP_PASSWORD");
    if (string.IsNullOrWhiteSpace(password))
        throw new InvalidOperationException("Missing application password.");

    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    var ct = timeout.Token;

    await using var admin = new NpgsqlConnection(adminConnectionString);
    await admin.OpenAsync(ct);

    if (admin.Database != database)
        throw new InvalidOperationException($"Expected database {database}.");

    await using var transaction = await admin.BeginTransactionAsync(ct);

    // PostgreSQL quotes the role name and password for the CREATE ROLE statement.
    await using var buildRoleCommand = new NpgsqlCommand("""
        SELECT CASE
            WHEN EXISTS (SELECT 1 FROM pg_roles WHERE rolname = @role)
                THEN NULL
            ELSE format('CREATE ROLE %I LOGIN PASSWORD %L', @role, @password)
        END
        """, admin, transaction);
    buildRoleCommand.Parameters.AddWithValue("role", role);
    buildRoleCommand.Parameters.AddWithValue("password", password);

    if (await buildRoleCommand.ExecuteScalarAsync(ct) is string createRoleSql)
    {
        await using var createRole = new NpgsqlCommand(createRoleSql, admin, transaction);
        await createRole.ExecuteNonQueryAsync(ct);
    }

    // The database and role names come from the fixed mapping above.
    await using var grant = new NpgsqlCommand($"""
        REVOKE CONNECT ON DATABASE "{database}" FROM PUBLIC;
        GRANT CONNECT ON DATABASE "{database}" TO "{role}";
        """, admin, transaction);
    await grant.ExecuteNonQueryAsync(ct);
    await transaction.CommitAsync(ct);

    var applicationConnection = new NpgsqlConnectionStringBuilder(adminConnectionString)
    {
        Username = role,
        Password = password
    };

    await using var probe = new NpgsqlConnection(applicationConnection.ConnectionString);
    await probe.OpenAsync(ct);
    Console.WriteLine($"Verified {role} on {database}.");
}

static async Task ProvisionSqlServerAsync(string provisionService)
{

    var (connectionName, databaseName, loginName) =
    provisionService switch
    {
        "identity" => ("IdentityConnection", "identity_db", "identity_app"),
        "billing" => ("BillingConnection", "billing_db", "billing_app"),
        "rental" => ("RentalConnection", "rental_db", "rental_app"),
        _ => throw new InvalidOperationException("Unknown service to provision.")
    };

    var adminConnectionString =
        Environment.GetEnvironmentVariable($"ConnectionStrings__{connectionName}")
        ?? throw new InvalidOperationException($"Missing {connectionName} database connection.");

    var password = Environment.GetEnvironmentVariable("PROVISION_APP_PASSWORD");
    if (string.IsNullOrWhiteSpace(password) || password.Length > 128)
    {
        throw new InvalidOperationException($"Invalid {loginName} application password.");
    }

    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    var cancellationToken = timeout.Token;

    await using var adminConnection = new SqlConnection(adminConnectionString);
    await adminConnection.OpenAsync(cancellationToken);

    await using var command = adminConnection.CreateCommand();
    command.CommandText = $"""
    IF SUSER_ID(N'{loginName}') IS NULL
    BEGIN
        DECLARE @statement nvarchar(512) =
            N'CREATE LOGIN [{loginName}] WITH PASSWORD = '
            + QUOTENAME(@password, '''')
            + N', DEFAULT_DATABASE = [{databaseName}], CHECK_POLICY = ON;';
        EXEC sys.sp_executesql @statement;
    END;

    IF USER_ID(N'{loginName}') IS NULL
        CREATE USER [{loginName}] FOR LOGIN [{loginName}];

    GRANT CONNECT TO [{loginName}];
    """;
    command.Parameters.Add("@password", SqlDbType.NVarChar, 128).Value = password;
    await command.ExecuteNonQueryAsync(cancellationToken);

    var applicationConnectionString = new SqlConnectionStringBuilder(adminConnectionString)
    {
        UserID = loginName,
        Password = password,
    };

    await using var applicationConnection =
        new SqlConnection(applicationConnectionString.ConnectionString);
    await applicationConnection.OpenAsync(cancellationToken);

    Console.WriteLine($"{loginName} database login verified.");
}