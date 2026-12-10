using CoffeeShop.Catalog.Contracts;
using CoffeeShop.Ordering.Contracts;

namespace CoffeeShop.Admin.Api;

// Client copies of the Catalog admin API bodies (the server types are internal to the module): camelCase, enums as
// strings. Requests send every field; the server validates and answers field errors keyed like "sizes[1].price".

public sealed record CategoryRequest(Guid? Id, string Name, int SortOrder, bool IsActive);

public sealed record Category(Guid Id, string Name, int SortOrder, bool IsActive);

public sealed record SizeRequest(string SizeCode, string Name, decimal Price);

public sealed record ItemRequest(
    Guid? Id,
    Guid CategoryId,
    string Name,
    string? Description,
    TaxCategory TaxCategory,
    Station Station,
    bool IsCombo,
    int? Calories,
    IReadOnlyList<string> Allergens,
    IReadOnlyList<SizeRequest> Sizes,
    IReadOnlyList<Guid> ModifierGroupIds,
    IReadOnlyList<MenuComboComponentDto> ComboComponents);

/// <summary>An item as managers see it (<c>GET /api/catalog/admin/items</c>).</summary>
public sealed record Item(
    Guid Id,
    Guid CategoryId,
    string Name,
    string? Description,
    TaxCategory TaxCategory,
    Station Station,
    bool IsCombo,
    int? Calories,
    IReadOnlyList<string> Allergens,
    IReadOnlyList<MenuSizeDto> Sizes,
    IReadOnlyList<Guid> ModifierGroupIds,
    IReadOnlyList<MenuComboComponentDto> ComboComponents,
    MenuImageDto? Image,
    bool IsAvailable,
    string? AvailabilityReason,
    string? AvailabilityNote,
    bool IsDeleted,
    long Version);

public sealed record AvailabilityRequest(bool IsAvailable, string? Reason);

public sealed record ModifierOptionRequest(Guid? Id, string Name, decimal PriceDelta, IReadOnlyList<string> Allergens, bool IsAvailable);

public sealed record ModifierGroupRequest(Guid? Id, string Name, int MinSelect, int MaxSelect, IReadOnlyList<ModifierOptionRequest> Options);

public sealed record ModifierGroup(Guid Id, string Name, int MinSelect, int MaxSelect, IReadOnlyList<MenuModifierOptionDto> Options);

public sealed record ImageResponse(string Url, string ThumbnailUrl);

public sealed record OpeningHours(DayOfWeek Day, TimeOnly Opens, TimeOnly Closes);

public sealed record TaxRate(decimal Rate, DateOnly EffectiveFrom);

public sealed record TaxRule(TaxCategory TaxCategory, ConsumptionMode ConsumptionMode, bool Taxable);

/// <summary>A store with its settings, tax rates and rule table (<c>GET /api/catalog/stores/current</c>).</summary>
public sealed record Store(
    Guid Id,
    string Name,
    string? AddressLine1,
    string? City,
    string? State,
    string? PostalCode,
    string TimeZone,
    string Currency,
    string TaxJurisdiction,
    string? CertificateOfAuthority,
    string? ReceiptFooter,
    decimal CashMaxBill,
    decimal CashRoundingIncrement,
    TimeOnly BusinessDayStartsAt,
    IReadOnlyList<OpeningHours> OpeningHours,
    bool IsActive,
    DateOnly BusinessDate,
    TaxRate? CurrentTaxRate,
    IReadOnlyList<TaxRate> TaxRates,
    IReadOnlyList<TaxRule> TaxRules,
    long Version,
    string? Code = null,
    string? Phone = null);

public sealed record StoreRequest(
    Guid Id,
    string Name,
    string? AddressLine1,
    string? City,
    string? State,
    string? PostalCode,
    string TimeZone,
    string Currency,
    string TaxJurisdiction,
    string? CertificateOfAuthority,
    string? ReceiptFooter,
    decimal CashMaxBill,
    decimal CashRoundingIncrement,
    TimeOnly BusinessDayStartsAt,
    IReadOnlyList<OpeningHours> OpeningHours,
    bool IsActive,
    string? Code = null,
    string? Phone = null);

public sealed record TaxRulesRequest(IReadOnlyList<TaxRule> Rules);

/// <summary>A staff profile; never carries PIN data.</summary>
public sealed record StaffMember(Guid Id, string DisplayName, string Role, bool IsActive, Guid? EntraObjectId, DateTimeOffset? LockedUntil, DateTimeOffset PinSetAt);

public sealed record CreateStaffRequest(Guid? Id, string DisplayName, string Role, string Pin, Guid? EntraObjectId);

public sealed record UpdateStaffRequest(string DisplayName, string Role, bool IsActive, Guid? EntraObjectId);

public sealed record SetPinRequest(string Pin);

public sealed record AuditEntry(
    Guid Id, DateTimeOffset At, string Action, string Entity, string EntityId, string? ActorId, string? ActorRole, string? ApprovedBy,
    string? Before, string? After);

public sealed record AuditPage(IReadOnlyList<AuditEntry> Items, Guid? NextCursor);

/// <summary>Filters of the audit log viewer.</summary>
public sealed record AuditQuery(string? Entity = null, string? EntityId = null, string? Actor = null, DateTimeOffset? From = null, DateTimeOffset? To = null);

/// <summary>The sales tax report of a period from the closed Z reports (Payments, T28).</summary>
public sealed record SalesTaxReport(
    Guid StoreId,
    string? StoreName,
    string? Jurisdiction,
    DateOnly From,
    DateOnly To,
    int DaysInPeriod,
    int DaysClosed,
    IReadOnlyList<DateOnly> DaysNotClosed,
    decimal GrossSales,
    decimal Discounts,
    decimal NetSales,
    decimal TaxableSales,
    decimal ExemptSales,
    IReadOnlyList<SalesTaxCategory> ExemptByCategory,
    decimal TaxCollected,
    decimal TaxRefunded,
    decimal RefundedSales,
    decimal NetTaxDue,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<SalesTaxDay> Days,
    DateTimeOffset GeneratedAt);

public sealed record SalesTaxCategory(string TaxCategory, decimal Amount);

public sealed record SalesTaxDay(
    DateOnly BusinessDate, int Version, decimal GrossSales, decimal Discounts, decimal NetSales, decimal TaxableSales, decimal ExemptSales,
    decimal TaxCollected, decimal TaxRefunded, decimal NetTaxDue);

/// <summary>The accountant's review of a period, recorded by the owner with the figures as they were.</summary>
public sealed record SalesTaxSignoff(Guid Id, DateOnly From, DateOnly To, string Note, decimal TaxableSales, decimal NetTaxDue, Guid? SignedBy, DateTimeOffset SignedAt);

public sealed record SalesTaxSignoffRequest(DateOnly From, DateOnly To, string Note);
