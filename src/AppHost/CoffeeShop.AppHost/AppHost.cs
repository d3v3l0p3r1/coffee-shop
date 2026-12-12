// Local development: `aspire run` (or `dotnet run --project src/AppHost/CoffeeShop.AppHost`) starts Kafka with
// Kafka UI, PostgreSQL with pgAdmin, runs the migrations and then starts the host, all in the Aspire dashboard.
using Microsoft.Extensions.Configuration;

var builder = DistributedApplication.CreateBuilder(args);

// Data survives restarts locally; tests pass CoffeeShop:PersistData=false and start from empty containers, so they
// neither see nor leave behind your local menu and orders.
var persistData = builder.Configuration.GetValue("CoffeeShop:PersistData", defaultValue: true);

var kafka = builder.AddKafka("kafka")
    .WithKafkaUI();
var postgres = builder.AddPostgres("pg")
    .WithPgAdmin();
if (persistData)
{
    kafka.WithDataVolume();
    postgres.WithDataVolume();
}

var database = postgres.AddDatabase("coffeeshop");

// No launch profile: migrate needs no HTTP endpoint, and the profile's port 5000 belongs to the host.
var migrate = builder.AddProject<Projects.CoffeeShop_Host>("migrate", launchProfileName: null)
    .WithArgs("migrate")
    .WithEnvironment("DOTNET_ENVIRONMENT", "Development")
    .WithEnvironment("Modules__Loyalty__Enabled", "true")   // phase 2 (T36): on locally, off in Azure until the owner switches it on
    .WithReference(database)
    .WaitFor(database);

// The Manhattan shop, seeded by migrate (T17): local POS and KDS tablets belong to it.
const string ManhattanStoreId = "019b0000-0000-7000-8000-000000000001";

var host = builder.AddProject<Projects.CoffeeShop_Host>("host")
    .WithReference(database)
    .WithReference(kafka)
    .WithEnvironment("Kafka__CreateTopics", "true")   // local only: Bicep creates the event hubs in Azure
    .WithEnvironment("Security__DevelopmentIssuer__Enabled", "true")   // local only: POST /dev/token stands in for Entra ID
    .WithEnvironment("Psp__Provider", "Fake")             // card payments on a pretend reader: tap after 2 s, magic totals .13 decline, .14 timeout, .18 tip
    .WithEnvironment("Modules__Loyalty__Enabled", "true")
    .WaitFor(kafka)
    .WaitFor(database)
    .WaitForCompletion(migrate)
    .WithHttpHealthCheck("/health")   // healthy once ready: database, Kafka and Ordering's menu copy (T18)
    .WithExternalHttpEndpoints();

// Counter POS PWA (T20): its static host hands the API URL and the store to the app; the API allows its origin (CORS).
var pos = builder.AddProject<Projects.CoffeeShop_Pos_Host>("pos")
    .WithEnvironment("Pos__ApiBaseUrl", host.GetEndpoint("http"))
    .WithEnvironment("Pos__Auth__Mode", "Development")
    .WithEnvironment("Pos__Auth__StoreId", ManhattanStoreId)
    .WithExternalHttpEndpoints();
host.WithEnvironment("Api__AllowedOrigins__0", pos.GetEndpoint("http"));

// Back office (T22): same pattern; locally the sign-in page picks Manager or Owner on the development issuer.
// The barista display (T21) is the POS app's /kds route.
var admin = builder.AddProject<Projects.CoffeeShop_Admin_Host>("admin")
    .WithEnvironment("Admin__ApiBaseUrl", host.GetEndpoint("http"))
    .WithEnvironment("Admin__Auth__Mode", "Development")
    .WithEnvironment("Admin__Auth__StoreId", ManhattanStoreId)
    .WithExternalHttpEndpoints();
host.WithEnvironment("Api__AllowedOrigins__1", admin.GetEndpoint("http"));

builder.Build().Run();
