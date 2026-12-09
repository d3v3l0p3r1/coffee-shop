using System.Text.Json.Serialization;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Messaging;
using CoffeeShop.Modularity;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.Orders;
using CoffeeShop.Payments.Features.Stores;
using CoffeeShop.Payments.Features.Terminals;
using CoffeeShop.Payments.Providers;
using CoffeeShop.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Stripe;

namespace CoffeeShop.Payments;

/// <summary>Payments module: card payments on the store's readers (T23), cash (T24), refunds (T25). Owns the <c>payments</c> schema.</summary>
public sealed class PaymentsModule : IModule
{
    /// <summary>Module name: route prefix, schema and consumer group.</summary>
    public const string Name = "payments";

    string IModule.Name => Name;

    /// <summary>PSP webhooks: anonymous, no CORS, body up to 1 MB; the signature is checked here.</summary>
    public const string WebhookPrefix = "/webhooks/psp";

    /// <inheritdoc />
    public IReadOnlyCollection<string> ExtraRoutePrefixes => [WebhookPrefix];

    /// <inheritdoc />
    public void Register(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.Configure<JsonOptions>(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        var options = builder.Configuration.GetSection(PaymentsOptions.SectionName).Get<PaymentsOptions>() ?? new PaymentsOptions();
        if (options.EnableDevStub && !builder.Environment.IsDevelopment())
        {
            throw new InvalidOperationException("Payments:EnableDevStub is for Development only.");
        }

        builder.Services.Configure<PaymentsOptions>(builder.Configuration.GetSection(PaymentsOptions.SectionName));
        builder.Services.Configure<PspOptions>(builder.Configuration.GetSection(PspOptions.SectionName));
        builder.AddModuleDbContext<PaymentsDbContext>(Name);
        AddProvider(builder);
        builder.Services.AddScoped<PaymentSettlement>();
        builder.Services.AddSingleton<CardPaymentMonitor>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<CardPaymentMonitor>());
        builder.AddModuleConsumer(Name, c => c
            .AddEventHandler<OrderCreated, OrderEventHandlers>()
            .AddEventHandler<OrderCancelled, OrderEventHandlers>()
            .AddEventHandler<StoreSettingsChanged, StoreSettingsChangedHandler>());
    }

    /// <inheritdoc />
    public void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapCardPayments();
        app.MapTerminals();
        app.MapPspWebhook();
        if (app.Services.GetRequiredService<IOptions<PaymentsOptions>>().Value.EnableDevStub)
        {
            app.MapDevPaymentStub();
        }
    }

    // Psp:Provider = Fake (default: local, tests, Azure before go-live) or Stripe (keys from Key Vault, checked at start).
    private static void AddProvider(IHostApplicationBuilder builder)
    {
        var psp = builder.Configuration.GetSection(PspOptions.SectionName).Get<PspOptions>() ?? new PspOptions();
        if (string.Equals(psp.Provider, "Stripe", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrEmpty(psp.Stripe.ApiKey) || string.IsNullOrEmpty(psp.Stripe.WebhookSecret))
            {
                throw new InvalidOperationException("Psp:Provider=Stripe needs the Key Vault secrets Psp--Stripe--ApiKey and Psp--Stripe--WebhookSecret.");
            }

            builder.Services.AddHttpClient(nameof(StripeTerminalProvider));
            builder.Services.AddSingleton(sp => new StripeClient(new StripeClientOptions
            {
                ApiKey = psp.Stripe.ApiKey,
                HttpClient = new SystemNetHttpClient(sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(StripeTerminalProvider))),
            }));
            builder.Services.AddSingleton<IPaymentProvider, StripeTerminalProvider>();
        }
        else if (string.Equals(psp.Provider, "Fake", StringComparison.OrdinalIgnoreCase))
        {
            builder.Services.AddHttpClient(FakePaymentProvider.HttpClientName);
            builder.Services.AddSingleton<FakePaymentProvider>();
            builder.Services.AddSingleton<IPaymentProvider>(sp => sp.GetRequiredService<FakePaymentProvider>());
        }
        else
        {
            throw new InvalidOperationException($"Psp:Provider '{psp.Provider}' is not known (Fake or Stripe).");
        }
    }
}
