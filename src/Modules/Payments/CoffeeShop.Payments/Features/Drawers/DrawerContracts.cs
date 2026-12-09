namespace CoffeeShop.Payments.Features.Drawers;

internal sealed record OpenDrawerRequest(Guid Id, decimal? OpeningFloat);

internal sealed record DrawerMovementRequest(Guid? Id, CashMovementType? Type, decimal? Amount, string? Reason);

internal sealed record CloseDrawerRequest(decimal? CountedAmount, string? Notes);

/// <summary>A drawer session with its running expected cash.</summary>
internal sealed record DrawerSessionResponse(
    Guid Id,
    Guid DeviceId,
    DateTimeOffset OpenedAt,
    Guid? OpenedByStaffId,
    decimal OpeningFloat,
    decimal CashSales,
    decimal PaidIn,
    decimal PaidOut,
    decimal Refunds,
    decimal Expected,
    DateTimeOffset? ClosedAt,
    Guid? ClosedByStaffId,
    decimal? CountedAmount,
    decimal? Variance,
    string? Notes);

internal sealed record CashMovementResponse(Guid Id, CashMovementType Type, decimal Amount, Guid? OrderId, Guid? StaffId, string? Reason, DateTimeOffset At);
