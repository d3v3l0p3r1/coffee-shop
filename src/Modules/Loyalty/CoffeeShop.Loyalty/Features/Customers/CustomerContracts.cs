namespace CoffeeShop.Loyalty.Features.Customers;

/// <summary>
/// Body of <c>PUT /me</c>. The first call creates the profile and must accept the current terms
/// (<see cref="AcceptedTermsVersion"/> = <see cref="LoyaltyOptions.TermsVersion"/>); later calls replace the editable fields.
/// </summary>
internal sealed record ProfileRequest(
    string? FirstName, string? Email, string? Phone, bool MarketingConsent, string? AcceptedTermsVersion, Guid? HomeStoreId);

/// <summary>The customer's own profile with points and the code behind their QR.</summary>
internal sealed record ProfileDto(
    Guid CustomerId,
    string? FirstName,
    string? Email,
    string? Phone,
    string? CardCode,
    bool MarketingConsent,
    DateTimeOffset? ConsentAt,
    string? TermsVersion,
    Guid? HomeStoreId,
    int Points,
    int AvailablePoints,
    DateTimeOffset CreatedAt)
{
    public static ProfileDto From(Customer c, int points, int available) => new(
        c.Id, c.FirstName, c.Email, c.Phone, c.CardCode, c.MarketingConsent, c.ConsentAt, c.TermsVersion, c.HomeStoreId,
        points, available, c.CreatedAt);
}

internal sealed record BalanceDto(int Points, int AvailablePoints);

internal sealed record HistoryEntryDto(Guid Id, DateTimeOffset At, string Reason, int Delta, Guid StoreId, Guid? OrderId, Guid? RedemptionId);

/// <summary>Body of <c>POST /customers/lookup</c>: one of the two.</summary>
internal sealed record LookupRequest(string? Phone, string? Code);

/// <summary>What the counter sees of a looked-up customer: enough to greet them and offer a reward, nothing more.</summary>
internal sealed record LookupDto(Guid CustomerId, string? FirstName, int Points, int AvailablePoints);
