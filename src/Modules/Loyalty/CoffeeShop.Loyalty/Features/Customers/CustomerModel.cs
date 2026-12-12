using System.Security.Cryptography;
using CoffeeShop.Persistence;

namespace CoffeeShop.Loyalty.Features.Customers;

internal enum CustomerStatus
{
    Active,

    /// <summary>Personal data removed (on request or after inactivity); the row and the anonymous ledger stay.</summary>
    Erased,
}

/// <summary>
/// A loyalty customer (T36). The only place in the system with customer personal data: first name, email, phone.
/// <see cref="Entity.Id"/> is the <c>customerId</c> other modules and events carry; it says nothing about the person.
/// Not store-scoped: customers are known in every store (<see cref="HomeStoreId"/> is where they signed up).
/// </summary>
internal sealed class Customer : Entity, IAggregateRoot
{
    public const int MaxFirstName = 50;
    public const int MaxEmail = 254;
    public const int MaxPhone = 16;
    public const int CardCodeLength = 12;

    /// <summary>Object id in the customer tenant (External ID); the link between the token and the profile. Null after erasure.</summary>
    public Guid? ExternalObjectId { get; set; }

    public Guid? HomeStoreId { get; set; }

    public string? FirstName { get; set; }

    public string? Email { get; set; }

    /// <summary>E.164, e.g. <c>+12125550123</c>; the counter looks customers up by it.</summary>
    public string? Phone { get; set; }

    /// <summary>Random code behind the QR the customer shows at the counter. Not derived from anything personal.</summary>
    public string? CardCode { get; set; }

    public bool MarketingConsent { get; set; }

    public DateTimeOffset? ConsentAt { get; set; }

    public string? TermsVersion { get; set; }

    public CustomerStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset LastActivityAt { get; set; }

    public DateTimeOffset? ErasedAt { get; set; }

    public static string NewCardCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // no 0/O, 1/I
        return string.Create(CardCodeLength, 0, (span, _) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
            }
        });
    }

    /// <summary>Removes every piece of personal data. The id, the status and the anonymous points stay.</summary>
    public void Erase(DateTimeOffset now)
    {
        ExternalObjectId = null;
        FirstName = null;
        Email = null;
        Phone = null;
        CardCode = null;
        MarketingConsent = false;
        ConsentAt = null;
        Status = CustomerStatus.Erased;
        ErasedAt = now;
    }
}

/// <summary>
/// Contact details of a guest who ordered online without an account (for "order ready" and the receipt, T37/T38).
/// Deleted after <see cref="LoyaltyOptions.GuestContactRetention"/>.
/// </summary>
internal sealed class GuestContact : Entity
{
    public Guid OrderId { get; set; }

    public string? Email { get; set; }

    public string? Phone { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }
}
