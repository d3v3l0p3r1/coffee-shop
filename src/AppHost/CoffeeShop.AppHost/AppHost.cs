// Local development: `aspire run` (or `dotnet run --project src/AppHost/CoffeeShop.AppHost`) starts Kafka with
// Kafka UI, PostgreSQL with pgAdmin, runs the migrations and then starts the host, all in the Aspire dashboard.
var builder = DistributedApplication.CreateBuilder(args);

var kafka = builder.AddKafka("kafka")
    .WithKafkaUI()
    .WithDataVolume();

var postgres = builder.AddPostgres("pg")
    .WithDataVolume()
    .WithPgAdmin();
var database = postgres.AddDatabase("coffeeshop");

var migrate = builder.AddProject<Projects.CoffeeShop_Host>("migrate")
    .WithArgs("migrate")
    .WithReference(database)
    .WaitFor(database);

builder.AddProject<Projects.CoffeeShop_Host>("host")
    .WithReference(database)
    .WithReference(kafka)
    .WithEnvironment("Kafka__CreateTopics", "true")   // local only: Bicep creates the event hubs in Azure
    .WithEnvironment("Security__DevelopmentIssuer__Enabled", "true")   // local only: POST /dev/token stands in for Entra ID
    .WaitFor(kafka)
    .WaitFor(database)
    .WaitForCompletion(migrate)
    .WithHttpHealthCheck("/health")   // healthy once ready: database, Kafka and Ordering's menu copy (T18)
    .WithExternalHttpEndpoints();

// POS and Admin PWAs join here with T20/T22:
// builder.AddProject<Projects.CoffeeShop_Web_Pos>("pos").WithReference(host);

builder.Build().Run();
