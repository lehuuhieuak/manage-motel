using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

var builder = DistributedApplication.CreateBuilder(args);

IResourceBuilder<ProjectResource> AddSqlProvisioner(
    string service, IResourceBuilder<SqlServerDatabaseResource> database, IResourceBuilder<ParameterResource> appPassword)
{
    return builder.AddProject<Projects.ManageMotel_LocalProvisioner>($"{service}-db-provisioner")
        .WithReference(database)
        .WithEnvironment("PROVISION_SERVICE", service)
        .WithEnvironment("PROVISION_APP_PASSWORD", appPassword)
        .WaitFor(database);
}

IResourceBuilder<ProjectResource> AddPostgresProvisioner(
    string service, IResourceBuilder<PostgresDatabaseResource> database, IResourceBuilder<ParameterResource> appPassword)
{
    return builder.AddProject<Projects.ManageMotel_LocalProvisioner>($"{service}-db-provisioner")
        .WithReference(database)
        .WithEnvironment("PROVISION_SERVICE", service)
        .WithEnvironment("PROVISION_APP_PASSWORD", appPassword)
        .WaitFor(database);
}

static string BuildPostgresUrl(string host, int port, string database, string username, string password)
{
    var server = new UriBuilder("postgresql", host, port).Uri.Authority;

    return $"postgresql://{Uri.EscapeDataString(username)}:" +
           $"{Uri.EscapeDataString(password)}@{server}/" +
           Uri.EscapeDataString(database);
}

var sqlPassword = builder.AddParameter("sql-password", secret: true);
var sqlServer = builder.AddSqlServer("sql-server", password: sqlPassword)
    .WithDataVolume("manage-motel-local-sqlserver");

var identitySql = sqlServer.AddDatabase("IdentityConnection", "identity_db");
var billingSql = sqlServer.AddDatabase("BillingConnection", "billing_db");
var rentalSql = sqlServer.AddDatabase("RentalConnection", "rental_db");

//SQL-Password1234

var identityAppPassword = builder.AddParameter("identity-app-password", secret: true);
var identityProvisioner = AddSqlProvisioner("identity", identitySql, identityAppPassword);

var billingAppPassword = builder.AddParameter("billing-app-password", secret: true);
var billingProvisioner = AddSqlProvisioner("billing", billingSql, billingAppPassword);

var rentalAppPassword = builder.AddParameter("rental-app-password", secret: true);
var rentalProvisioner = AddSqlProvisioner("rental", rentalSql, rentalAppPassword);

var postgresPassword = builder.AddParameter("postgres-password", secret: true);
var postgreSql = builder.AddPostgres("postgresql", password: postgresPassword)
    .WithDataVolume("manage-motel-local-postgresql");

var meteringPostgreSql = postgreSql.AddDatabase("MeteringConnection", "metering_db");
var paymentPostgreSql = postgreSql.AddDatabase("PaymentConnection", "payment_db");

var meteringAppPassword = builder.AddParameter("metering-app-password", secret: true);
var meteringProvisioner = AddPostgresProvisioner("metering", meteringPostgreSql, meteringAppPassword);

var paymentAppPassword = builder.AddParameter("payment-app-password", secret: true);
var paymentProvisioner = AddPostgresProvisioner("payment", paymentPostgreSql, paymentAppPassword);

var rabbitmqPassword = builder.AddParameter("rabbit-password", secret: true);
var rabbitmq = builder.AddRabbitMQ("rabbitmq", password: rabbitmqPassword)
    .WithDataVolume("manage-motel-local-rabbitmq")
    .WithManagementPlugin();

var identity = builder.AddProject<Projects.Identity_API>("identity-service")
    .WithHttpEndpoint(port: 8001)
    .WithEnvironment("DOTNET_ENVIRONMENT", "Development")
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
    .WithEnvironment(async context =>
    {
        var endpoint = sqlServer.Resource.PrimaryEndpoint;
        var password = await identityAppPassword.Resource.GetValueAsync(context.CancellationToken);

        var connection = new SqlConnectionStringBuilder
        {
            DataSource = $"tcp:127.0.0.1,{endpoint.Port}",
            InitialCatalog = identitySql.Resource.DatabaseName,
            UserID = "identity_app",
            Password = password,
            TrustServerCertificate = true // For local development only, do not use in production
        };

        context.EnvironmentVariables["ConnectionStrings__DefaultConnection"] = connection.ConnectionString;
    })
    .WaitForCompletion(identityProvisioner)
    .WithHttpHealthCheck("/health/ready");

var billing = builder.AddProject<Projects.Billing_API>("billing-service")
    .WithHttpEndpoint(port: 8002)
    .WithEnvironment("DOTNET_ENVIRONMENT", "Development")
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
    .WithEnvironment(async context =>
    {
        var endpoint = sqlServer.Resource.PrimaryEndpoint;
        var password = await billingAppPassword.Resource.GetValueAsync(context.CancellationToken);

        var connection = new SqlConnectionStringBuilder
        {
            DataSource = $"tcp:127.0.0.1,{endpoint.Port}",
            InitialCatalog = billingSql.Resource.DatabaseName,
            UserID = "billing_app",
            Password = password,
            TrustServerCertificate = true // For local development only, do not use in production
        };

        context.EnvironmentVariables["ConnectionStrings__DefaultConnection"] = connection.ConnectionString;
    })
    .WaitForCompletion(billingProvisioner)
    .WithHttpHealthCheck("/health/ready");

var rental = builder.AddProject<Projects.Rental_API>("rental-service")
    .WithHttpEndpoint(port: 8003)
    .WithEnvironment("DOTNET_ENVIRONMENT", "Development")
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
    .WithEnvironment(async context =>
    {
        var endpoint = sqlServer.Resource.PrimaryEndpoint;
        var password = await rentalAppPassword.Resource.GetValueAsync(context.CancellationToken);

        var connection = new SqlConnectionStringBuilder
        {
            DataSource = $"tcp:127.0.0.1,{endpoint.Port}",
            InitialCatalog = rentalSql.Resource.DatabaseName,
            UserID = "rental_app",
            Password = password,
            TrustServerCertificate = true // For local development only, do not use in production
        };

        context.EnvironmentVariables["ConnectionStrings__DefaultConnection"] = connection.ConnectionString;
    })
    .WaitForCompletion(rentalProvisioner)
    .WithHttpHealthCheck("/health/ready");

var gateway = builder.AddProject<Projects.Gateway>("gateway")
    .WithHttpEndpoint(port: 5241)
    .WithEnvironment("DOTNET_ENVIRONMENT", "Development")
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
    .WithHttpHealthCheck("/health/ready");

var metering = builder.AddGoApp(
    name: "metering-service",
    appDirectory: "../services/Metering",
    packagePath: "./cmd/metering")
    .WithEnvironment("ENVIRONMENT", "Development")
    .WithHttpEndpoint(port: 8004, env: "HTTP_PORT")
    .WithEnvironment(async context =>
    {
        var endpoint = postgreSql.Resource.PrimaryEndpoint;
        var password = await meteringAppPassword.Resource.GetValueAsync(context.CancellationToken);

        context.EnvironmentVariables["CONNECTION_STRING"] = BuildPostgresUrl(
            endpoint.Host,
            endpoint.Port,
            meteringPostgreSql.Resource.DatabaseName,
            "metering_app",
            password!);
    })
    .WaitForCompletion(meteringProvisioner)
    .WithExternalHttpEndpoints();

var payment = builder.AddGoApp(
    name: "payment-service",
    appDirectory: "../services/Payment",
    packagePath: "./cmd/payment")
    .WithEnvironment("ENVIRONMENT", "Development")
    .WithHttpEndpoint(port: 8005, env: "HTTP_PORT")
    .WithEnvironment(async context =>
    {
        var endpoint = postgreSql.Resource.PrimaryEndpoint;
        var password = await paymentAppPassword.Resource.GetValueAsync(context.CancellationToken);

        context.EnvironmentVariables["CONNECTION_STRING"] = BuildPostgresUrl(
            endpoint.Host,
            endpoint.Port,
            paymentPostgreSql.Resource.DatabaseName,
            "payment_app",
            password!);
    })
    .WaitForCompletion(paymentProvisioner)
    .WithExternalHttpEndpoints();

gateway
    .WithEnvironment(
        "ReverseProxy__Clusters__identities-cluster__Destinations__identities-api__Address",
        ReferenceExpression.Create($"{identity.GetEndpoint("http")}/api/v1/"))
    .WithEnvironment(
        "ReverseProxy__Clusters__billings-cluster__Destinations__billings-api__Address",
        ReferenceExpression.Create($"{billing.GetEndpoint("http")}/api/v1/"))
    .WithEnvironment(
        "ReverseProxy__Clusters__rentals-cluster__Destinations__rentals-api__Address",
        ReferenceExpression.Create($"{rental.GetEndpoint("http")}/api/v1/"))
    .WithEnvironment(
        "ReverseProxy__Clusters__meterings-cluster__Destinations__meterings-api__Address",
        ReferenceExpression.Create($"{metering.GetEndpoint("http")}/api/v1/"))
    .WithEnvironment(
        "ReverseProxy__Clusters__payments-cluster__Destinations__payments-api__Address",
        ReferenceExpression.Create($"{payment.GetEndpoint("http")}/api/v1/"));

builder.AddViteApp("frontend", "../frontend")
    .WithEnvironment("VITE_DEV_PROXY_TARGET", gateway.GetEndpoint("http"))
    .WithExternalHttpEndpoints();

builder.Build().Run();
