using System.Security.Cryptography;
using System.Text.Json;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Ordering.Features.Replicas;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CoffeeShop.Ordering.Features.Orders;

/// <summary>Order API under <c>/api/ordering/orders</c> (T18).</summary>
internal static class OrderEndpoints
{
    public const string Path = $"/api/{OrderingModule.Name}/orders";
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;

    public static void MapOrders(this IEndpointRouteBuilder app)
    {
        var orders = app.MapGroup(Path).WithTags(OrderingModule.Name);
        orders.MapPost("/quote", Quote).RequireAuthorization(CoffeeShopPolicies.Cashier);
        orders.MapPost("/", Create).RequireAuthorization(CoffeeShopPolicies.Cashier);
        orders.MapGet("/", List).RequireAuthorization(CoffeeShopPolicies.Cashier);
        orders.MapGet("/{id:guid}", Get).RequireAuthorization(CoffeeShopPolicies.Staff);
        orders.MapPost("/{id:guid}/cancel", Cancel).RequireAuthorization(CoffeeShopPolicies.Cashier);
    }

    private static async Task<IResult> Quote(CreateOrderRequest body, OrderDesk desk, CancellationToken ct)
    {
        var prepared = await desk.PrepareAsync(body, ct);
        return prepared.Error ?? TypedResults.Ok(QuoteResponse.From(prepared.Priced!));
    }

    private static async Task<IResult> Create(CreateOrderRequest body, OrderDesk desk, CancellationToken ct)
    {
        if (body.OrderId == Guid.Empty)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["orderId"] = ["The POS generates the order id (UUIDv7)."] });
        }

        if (await desk.ExistingAsync(body, ct) is { } replay)
        {
            return replay;
        }

        var prepared = await desk.PrepareAsync(body, ct);
        if (prepared.Error is not null)
        {
            return prepared.Error;
        }

        return await desk.CreateAsync(body, prepared, ct);
    }

    private static async Task<IResult> Get(Guid id, OrderingDbContext db, CancellationToken ct) =>
        await db.Orders.AsNoTracking().AsSplitQuery().SingleOrDefaultAsync(o => o.Id == id, ct) is { } order
            ? TypedResults.Ok(OrderResponse.From(order))
            : TypedResults.NotFound();

    private static async Task<IResult> List(
        DateOnly? businessDate, OrderStatus? status, int? number, Guid? cursor, int? limit,
        OrderingDbContext db, ICurrentStore store, TimeProvider clock, CancellationToken ct)
    {
        if (store.StoreId is not { } storeId)
        {
            return OrderDesk.NoStore();
        }

        var date = businessDate ?? (await ReplicaStore.StoreAsync(db, storeId, ct) is { } settings
            ? OrderCalculator.BusinessDate(settings, clock.GetUtcNow())
            : DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));
        var take = Math.Clamp(limit ?? DefaultPageSize, 1, MaxPageSize);
        var query = db.Orders.AsNoTracking().IgnoreAutoIncludes().Where(o => o.BusinessDate == date);
        if (status is { } s)
        {
            query = query.Where(o => o.Status == s);
        }

        if (number is { } n)
        {
            query = query.Where(o => o.OrderNumber == n);
        }

        if (cursor is { } after)
        {
            query = query.Where(o => o.Id.CompareTo(after) < 0);
        }

        var page = await query.OrderByDescending(o => o.Id).Take(take + 1)
            .Select(o => new OrderSummary(o.Id, o.OrderNumber, o.BusinessDate, o.Status, o.ConsumptionMode, o.TicketLabel, o.Total, o.Currency, o.CreatedAt))
            .ToListAsync(ct);
        return TypedResults.Ok(new OrderPage([.. page.Take(take)], page.Count > take ? page[take - 1].Id : null));
    }

    private static async Task<IResult> Cancel(
        Guid id, CancelOrderRequest? body, OrderingDbContext db, ICurrentUser user, IEventPublisher events, OrderNotifications notifications,
        TimeProvider clock, CancellationToken ct)
    {
        var reason = body?.Reason ?? OrderCancelReason.CancelledByStaff;
        if (reason is not (OrderCancelReason.CancelledByStaff or OrderCancelReason.CancelledByCustomer))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["reason"] = ["Staff cancel with CancelledByStaff or CancelledByCustomer."] });
        }

        if (await db.Orders.AsSplitQuery().SingleOrDefaultAsync(o => o.Id == id, ct) is not { } order)
        {
            return TypedResults.NotFound();
        }

        if (order.Status == OrderStatus.Cancelled)
        {
            return TypedResults.Ok(OrderResponse.From(order)); // already cancelled: same answer again
        }

        if (!order.CanCancel)
        {
            return TypedResults.Problem("A completed order is refunded, not cancelled.", statusCode: StatusCodes.Status409Conflict);
        }

        if (order.CancelNeedsManager && !OrderDesk.IsManager(user))
        {
            return TypedResults.Problem("Cancelling a paid order refunds it: a manager must approve (override token).", statusCode: StatusCodes.Status403Forbidden);
        }

        var now = clock.GetUtcNow();
        OrderEvents.For(events, order, order.Cancel(reason, now), now);
        notifications.Add(order);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return TypedResults.Problem("The order changed meanwhile; reload it and try again.", statusCode: StatusCodes.Status409Conflict);
        }

        return TypedResults.Ok(OrderResponse.From(order));
    }
}

/// <summary>Result of <see cref="OrderDesk.PrepareAsync"/>: an error response, or the priced order and what it needs.</summary>
internal sealed record PreparedOrder(IResult? Error, PricedOrder? Priced, StoreSettingsChanged? Store, Guid StoreId, Guid? ApprovedBy);

/// <summary>Shared steps of quote and create: who may do what, the replicas, pricing, the order number, idempotency.</summary>
internal sealed class OrderDesk(
    OrderingDbContext db,
    ICurrentStore currentStore,
    ICurrentUser user,
    ReplicaReadiness readiness,
    IEventPublisher events,
    OrderNotifications notifications,
    TimeProvider clock,
    IOptions<OrderingOptions> options,
    OrderingMetrics metrics,
    IServiceProvider services)
{
    public static IResult NoStore() => TypedResults.Problem(
        "The account has no store: device and staff accounts need the store attribute; owners send X-Store-Id.",
        statusCode: StatusCodes.Status400BadRequest);

    /// <summary>A Manager (or higher) is signed in, or a manager approved with an override token.</summary>
    public static bool IsManager(ICurrentUser user) =>
        CoffeeShopPolicies.Roles[CoffeeShopPolicies.Manager].Any(user.IsInRole) || user.OverrideStaffId is not null;

    public static string Hash(CreateOrderRequest body) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(body, EventSerialization.Options)));

    public async Task<PreparedOrder> PrepareAsync(CreateOrderRequest body, CancellationToken ct)
    {
        if (!readiness.IsReady)
        {
            return Fail(TypedResults.Problem("The menu copy is still loading; try again in a few seconds.", statusCode: StatusCodes.Status503ServiceUnavailable));
        }

        if (currentStore.StoreId is not { } storeId)
        {
            return Fail(NoStore());
        }

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (body.TicketLabel is { Length: > CreateOrderRequest.MaxTicketLabel })
        {
            errors["ticketLabel"] = [$"At most {CreateOrderRequest.MaxTicketLabel} characters."];
        }

        var now = clock.GetUtcNow();
        if (body.RecordedAt is { } recorded && (recorded > now || recorded < now - options.Value.PaperSlipWindow))
        {
            errors["recordedAt"] = [$"A paper slip is entered within {options.Value.PaperSlipWindow.TotalHours:0} hours, not in the future."];
        }

        if (errors.Count > 0)
        {
            return Fail(TypedResults.ValidationProblem(errors));
        }

        var needsManager = body.HasDiscount || body.RecordedAt is not null;
        if (needsManager && !IsManager(user))
        {
            return Fail(TypedResults.Problem("Discounts and paper-slip orders need a manager (role or override token).", statusCode: StatusCodes.Status403Forbidden));
        }

        var (redemption, rewardError) = await LoyaltyRewards.CheckAsync(services, body, storeId, now, ct);
        if (rewardError is not null)
        {
            return Fail(rewardError);
        }

        if (await ReplicaStore.StoreAsync(db, storeId, ct) is not { } store)
        {
            return Fail(TypedResults.Problem("The store's settings have not reached Ordering yet.", statusCode: StatusCodes.Status409Conflict));
        }

        var input = body.ToPricing();
        var businessDate = OrderCalculator.BusinessDate(store, body.RecordedAt ?? now);
        var menu = await ReplicaStore.MenuItemsAsync(db, storeId, [.. input.Lines.Select(l => l.MenuItemId).Distinct()], ct);
        var components = menu.Values.Where(i => i.IsCombo).SelectMany(i => i.ComboComponents ?? []).Select(c => c.MenuItemId).Where(id => !menu.ContainsKey(id)).Distinct().ToList();
        if (components.Count > 0)
        {
            foreach (var (id, item) in await ReplicaStore.MenuItemsAsync(db, storeId, components, ct))
            {
                menu[id] = item;
            }
        }

        var result = OrderCalculator.Price(input, menu, store, businessDate);
        if (redemption is not null && result.Order is { } plain)
        {
            // The reward is a discount like any other; pricing again keeps tax and rounding in one place.
            var (rewarded, misfit) = LoyaltyRewards.Apply(input, plain, redemption);
            if (misfit is not null)
            {
                return Fail(misfit);
            }

            result = OrderCalculator.Price(rewarded!, menu, store, businessDate);
        }

        if (result.StoreProblem is { } problem)
        {
            return Fail(TypedResults.Problem(problem, statusCode: StatusCodes.Status409Conflict));
        }

        if (result.Errors.Count > 0)
        {
            return Fail(TypedResults.ValidationProblem(result.Errors));
        }

        if (result.Unavailable.Count > 0)
        {
            return Fail(TypedResults.Problem(
                "Some items or options are not available.",
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?> { ["unavailableItems"] = result.Unavailable }));
        }

        Guid? approvedBy = needsManager ? (user.OverrideStaffId ?? user.StaffId ?? user.UserObjectId) : null;
        return new PreparedOrder(null, result.Order, store, storeId, approvedBy);
    }

    /// <summary>The answer for an order id that exists: the order if the body is the same, else 409.</summary>
    public async Task<IResult?> ExistingAsync(CreateOrderRequest body, CancellationToken ct)
    {
        var existing = await db.Orders.AsNoTracking().AsSplitQuery().IgnoreQueryFilters().SingleOrDefaultAsync(o => o.Id == body.OrderId, ct);
        if (existing is null)
        {
            return null;
        }

        return existing.StoreId == currentStore.StoreId && existing.RequestHash == Hash(body)
            ? TypedResults.Ok(OrderResponse.From(existing))
            : TypedResults.Problem("This orderId was already used for a different order.", statusCode: StatusCodes.Status409Conflict);
    }

    public async Task<IResult> CreateAsync(CreateOrderRequest body, PreparedOrder prepared, CancellationToken ct)
    {
        var priced = prepared.Priced!;
        var store = prepared.Store!;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var number = (await db.Database.SqlQuery<int>($"""
                INSERT INTO order_number_counters (store_id, business_date, last_number) VALUES ({prepared.StoreId}, {priced.BusinessDate}, 1)
                ON CONFLICT (store_id, business_date) DO UPDATE SET last_number = order_number_counters.last_number % 999 + 1
                RETURNING last_number AS "Value"
                """).ToListAsync(ct)).Single();
            var order = new Order
            {
                Id = body.OrderId,
                StoreId = prepared.StoreId,
                OrderNumber = number,
                BusinessDate = priced.BusinessDate,
                ConsumptionMode = body.ConsumptionMode,
                CustomerId = body.CustomerId,
                LoyaltyRedemptionId = body.LoyaltyRedemptionId,
                TicketLabel = string.IsNullOrWhiteSpace(body.TicketLabel) ? null : body.TicketLabel.Trim(),
                Subtotal = priced.Subtotal,
                DiscountTotal = priced.DiscountTotal,
                TaxableSubtotal = priced.TaxableSubtotal,
                ExemptSubtotal = priced.ExemptSubtotal,
                TaxRate = priced.TaxRate,
                TaxTotal = priced.TaxTotal,
                Total = priced.Total,
                Currency = priced.Currency,
                CashRoundingIncrement = store.CashRoundingIncrement,
                CreatedByStaffId = user.StaffId,
                ApprovedByStaffId = prepared.ApprovedBy,
                CreatedAt = clock.GetUtcNow(),
                PriceSource = body.RecordedAt is null ? PriceSource.Server : PriceSource.PaperSlip,
                RecordedAt = body.RecordedAt?.ToUniversalTime(),
                RequestHash = Hash(body),
                Lines =
                [
                    .. priced.Lines.Select((l, i) => new OrderLineRow
                    {
                        OrderId = body.OrderId,
                        Id = l.LineId,
                        Position = i,
                        MenuItemId = l.MenuItemId,
                        Name = l.Name,
                        SizeCode = l.SizeCode,
                        Quantity = l.Quantity,
                        UnitPrice = l.UnitPrice,
                        Modifiers = OrderLineRow.ToJson(l.Modifiers),
                        LineDiscount = l.LineDiscount,
                        LineTotal = l.LineTotal,
                        TaxCategory = l.TaxCategory,
                        Taxable = l.Taxable,
                        ComboId = l.ComboId,
                        Station = l.Station,
                        Notes = l.Notes,
                    }),
                ],
            };
            db.Orders.Add(order);
            OrderEvents.Created(events, order);
            notifications.Add(order);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            metrics.Created(order);
            return TypedResults.Created($"{OrderEndpoints.Path}/{order.Id}", OrderResponse.From(order));
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // The same order id was created concurrently (a POS retry): answer like a replay.
            await transaction.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            return await ExistingAsync(body, ct) ?? TypedResults.Problem("The order could not be stored; try again.", statusCode: StatusCodes.Status409Conflict);
        }
    }

    private static PreparedOrder Fail(IResult error) => new(error, null, null, Guid.Empty, null);
}
