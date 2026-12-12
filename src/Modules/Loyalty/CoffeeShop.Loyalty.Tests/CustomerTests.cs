using System.Net;
using CoffeeShop.Loyalty.Contracts;
using CoffeeShop.Loyalty.Features.Customers;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Loyalty.Tests;

/// <summary>Profile, counter lookup, export, deletion and the 24-month erasure (T36 acceptance 1 and 4).</summary>
[Trait("Category", "Integration")]
[Collection(LoyaltyAppCollection.Name)]
public sealed class CustomerTests(LoyaltyApp loyalty)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_profile_needs_the_current_terms_and_valid_contact_details()
    {
        var customer = TestCaller.Customer();

        using var noTerms = await loyalty.SendAsync(customer, HttpMethod.Put, "/api/loyalty/me", new { firstName = "Dana", marketingConsent = false });
        using var badPhone = await loyalty.SendAsync(customer, HttpMethod.Put, "/api/loyalty/me", new
        {
            firstName = "Dana",
            phone = "12345",
            email = "not-an-email",
            marketingConsent = false,
            acceptedTermsVersion = "2026-12",
        });
        using var none = await loyalty.SendAsync(customer, HttpMethod.Get, "/api/loyalty/me");

        Assert.Equal(HttpStatusCode.BadRequest, noTerms.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badPhone.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
    }

    [Fact]
    public async Task Sign_up_then_the_counter_finds_the_customer_by_phone_or_card_code()
    {
        var (customer, customerId, code) = await loyalty.SignUpAsync("(212) 555-0147");
        var cashier = TestCaller.User(CoffeeShopRoles.Cashier, Guid.CreateVersion7());

        var me = await loyalty.JsonAsync(customer, HttpMethod.Get, "/api/loyalty/me");
        var byPhone = await loyalty.JsonAsync(cashier, HttpMethod.Post, "/api/loyalty/customers/lookup", new { phone = "212.555.0147" });
        var byCode = await loyalty.JsonAsync(cashier, HttpMethod.Post, "/api/loyalty/customers/lookup", new { code = code.ToLowerInvariant() });

        Assert.Equal("+12125550147", me.GetProperty("phone").GetString());
        Assert.Equal(12, code.Length);
        Assert.Equal(customerId, byPhone.GetProperty("customerId").GetGuid());
        Assert.Equal("Dana", byPhone.GetProperty("firstName").GetString());
        Assert.Equal(customerId, byCode.GetProperty("customerId").GetGuid());
        Assert.False(byPhone.TryGetProperty("email", out _)); // the counter sees a first name and points, nothing else

        using var taken = await loyalty.SendAsync(TestCaller.Customer(), HttpMethod.Put, "/api/loyalty/me", new
        {
            firstName = "Sam",
            phone = "+12125550147",
            marketingConsent = false,
            acceptedTermsVersion = "2026-12",
        });
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
    }

    [Fact]
    public async Task Export_returns_all_personal_data_and_delete_erases_it()
    {
        var store = Guid.CreateVersion7();
        var phone = LoyaltyApp.RandomPhone();
        var (customer, customerId, code) = await loyalty.SignUpAsync(phone, "Robin");
        await loyalty.EarnAsync(store, customerId, 42);
        await loyalty.DeliverAsync(LoyaltyApp.Refund(LoyaltyApp.Completed(store, customerId, 0m), 0m, 0m), customerId);

        var export = await loyalty.JsonAsync(customer, HttpMethod.Get, "/api/loyalty/me/export");
        var profile = export.GetProperty("profile");
        Assert.Equal("Robin", profile.GetProperty("firstName").GetString());
        Assert.Equal(phone, profile.GetProperty("phone").GetString());
        Assert.Equal($"{customer.ObjectId:N}@example.test", profile.GetProperty("email").GetString());
        Assert.Equal(code, profile.GetProperty("cardCode").GetString());
        Assert.Equal(42, Assert.Single(export.GetProperty("pointsHistory").EnumerateArray()).GetProperty("delta").GetInt32());

        using (var deleted = await loyalty.SendAsync(customer, HttpMethod.Delete, "/api/loyalty/me"))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        var cashier = TestCaller.User(CoffeeShopRoles.Cashier, store);
        using (var lookup = await loyalty.SendAsync(cashier, HttpMethod.Post, "/api/loyalty/customers/lookup", new { phone }))
        {
            Assert.Equal(HttpStatusCode.NotFound, lookup.StatusCode);
        }

        using (var me = await loyalty.SendAsync(customer, HttpMethod.Get, "/api/loyalty/me"))
        {
            Assert.Equal(HttpStatusCode.NotFound, me.StatusCode);
        }

        var row = await loyalty.WithDbAsync(db => db.Customers.AsNoTracking().SingleAsync(c => c.Id == customerId, Ct));
        Assert.Equal(CustomerStatus.Erased, row.Status);
        Assert.All(new object?[] { row.ExternalObjectId, row.FirstName, row.Email, row.Phone, row.CardCode, row.ConsentAt }, Assert.Null);
        var (balance, sum) = await loyalty.WithDbAsync(async db => (
            await db.Balances.Where(b => b.CustomerId == customerId).Select(b => b.Points).SingleAsync(Ct),
            await db.PointsEntries.Where(e => e.CustomerId == customerId).SumAsync(e => e.Delta, Ct)));
        Assert.Equal((42, 42), (balance, sum)); // the anonymous ledger still adds up
        Assert.Null(await ContactAsync(customerId));

        // Signing in again later starts a new, empty profile.
        var again = await loyalty.JsonAsync(customer, HttpMethod.Put, "/api/loyalty/me", new { marketingConsent = false, acceptedTermsVersion = "2026-12" });
        Assert.NotEqual(customerId, again.GetProperty("customerId").GetGuid());
        Assert.Equal(0, again.GetProperty("points").GetInt32());
    }

    [Fact]
    public async Task Customers_inactive_for_24_months_are_erased_and_expired_guest_contacts_deleted()
    {
        var (_, active, _) = await loyalty.SignUpAsync();
        var (_, idle, _) = await loyalty.SignUpAsync();
        var now = loyalty.Clock.GetUtcNow();
        var orderId = Guid.CreateVersion7();
        await loyalty.WithDbAsync(async db =>
        {
            await db.Customers.Where(c => c.Id == idle).ExecuteUpdateAsync(s => s.SetProperty(c => c.LastActivityAt, now.AddDays(-731)), Ct);
            await db.Customers.Where(c => c.Id == active).ExecuteUpdateAsync(s => s.SetProperty(c => c.LastActivityAt, now.AddDays(-729)), Ct);
            db.GuestContacts.Add(new GuestContact { OrderId = orderId, Email = "guest@example.test", ExpiresAt = now.AddMinutes(-1) });
            return await db.SaveChangesAsync(Ct);
        });
        Assert.NotNull(await GuestAsync(orderId));

        var (_, erased, guests) = await loyalty.Housekeeping.RunAsync(Ct);

        Assert.True(erased >= 1);
        Assert.True(guests >= 1);
        Assert.Null(await ContactAsync(idle));
        Assert.Equal("Dana", (await ContactAsync(active))!.FirstName);
        Assert.Null(await GuestAsync(orderId));
        var row = await loyalty.WithDbAsync(db => db.Customers.AsNoTracking().SingleAsync(c => c.Id == idle, Ct));
        Assert.Equal((CustomerStatus.Erased, null, null), (row.Status, row.Email, row.Phone));
    }

    [Fact]
    public async Task Earning_counts_as_activity()
    {
        var (_, customerId, _) = await loyalty.SignUpAsync();
        var old = loyalty.Clock.GetUtcNow().AddDays(-700);
        await loyalty.WithDbAsync(db => db.Customers.Where(c => c.Id == customerId).ExecuteUpdateAsync(s => s.SetProperty(c => c.LastActivityAt, old), Ct));

        await loyalty.EarnAsync(Guid.CreateVersion7(), customerId, 5);

        var last = await loyalty.WithDbAsync(db => db.Customers.Where(c => c.Id == customerId).Select(c => c.LastActivityAt).SingleAsync(Ct));
        Assert.Equal(loyalty.Clock.GetUtcNow(), last, TimeSpan.FromMilliseconds(1)); // Postgres keeps microseconds
    }

    private async Task<ContactDto?> ContactAsync(Guid customerId)
    {
        await using var scope = loyalty.App.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ILoyaltyQueries>().GetCustomerContactAsync(customerId, Ct);
    }

    private async Task<ContactDto?> GuestAsync(Guid orderId)
    {
        await using var scope = loyalty.App.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ILoyaltyQueries>().GetGuestContactAsync(orderId, Ct);
    }
}
