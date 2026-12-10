using System.Text.Json;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.DayClose;
using CoffeeShop.Payments.Features.Drawers;
using CoffeeShop.Payments.Features.Orders;
using CoffeeShop.Payments.Features.Refunds;
using CoffeeShop.Payments.Features.Stores;
using CoffeeShop.Payments.Providers;

namespace CoffeeShop.Payments.Tests;

/// <summary>
/// The Z report arithmetic (T27 acceptance 1) on a hand-calculated day, compared as a golden JSON; the PSP matching,
/// the business day window across a daylight saving change, and the CSV quoting.
/// </summary>
public sealed class ZReportBuilderTests
{
    private static readonly Guid Store = Id(1);
    private static readonly Guid Ana = Id(2);
    private static readonly Guid Ben = Id(3);
    private static readonly DateOnly Day = new(2026, 12, 9);
    private static readonly (DateTimeOffset From, DateTimeOffset To) Window = StoreReplica.WindowOf(Day, "America/New_York", new TimeOnly(4, 0));

    /// <summary>
    /// Ana: card 10.18 (tax 0.83, tip 1.83) and cash 20.53 (latte 6.00 taxable, bagels 14.00 exempt, tax 0.53; 20.50
    /// collected, rounding 0.03, tip 0.20; the latte refunded in cash: 6.53 with tax 0.53). Ben: card 16.33 after a 2.00
    /// discount (gross 17.00, taxable 15.00, tax 1.33, tip 3.00), cancelled and refunded in full with the tip (19.33).
    /// An unpaid order cancelled. Drawer: float 100, sale 20.70, refund −6.53, paid out −5.00 → 109.17, counted 109.00.
    /// Sales: gross 9.35 + 20.00 + 17.00 = 46.35, discounts 2.00, net 44.35, taxable 9.35 + 6.00 + 15.00 = 30.35, exempt
    /// 14.00, tax 0.83 + 0.53 + 1.33 = 2.69, total 47.04. Refunds 6.53 + 16.33 = 22.86, tax 0.53 + 1.33 = 1.86, tips 3.00.
    /// Ben's card tips 3.00 − 3.00 = 0. Net tax due 2.69 − 1.86 = 0.83.
    /// </summary>
    [Fact]
    public void A_hand_calculated_day_gives_the_golden_report()
    {
        var card = Order(10, 10.18m, gross: 9.35m, discount: 0, taxable: 9.35m, exempt: 0, tax: 0.83m);
        var cash = Order(11, 20.53m, gross: 20.00m, discount: 0, taxable: 6.00m, exempt: 14.00m, tax: 0.53m);
        var cancelled = Order(12, 16.33m, gross: 17.00m, discount: 2.00m, taxable: 15.00m, exempt: 0, tax: 1.33m, SnapshotStatus.Cancelled);
        var unpaid = Order(13, 3.00m, gross: 2.76m, discount: 0, taxable: 2.76m, exempt: 0, tax: 0.24m, SnapshotStatus.Cancelled);
        Payment[] payments =
        [
            Pay(20, card, PaymentMethod.Card, 10.18m, 1.83m, Ana, "pi_1"),
            Pay(21, cash, PaymentMethod.Cash, 20.50m, 0.20m, Ana, rounding: 0.03m),
            Pay(22, cancelled, PaymentMethod.Card, 16.33m, 3.00m, Ben, "pi_2"),
            Pay(23, unpaid, PaymentMethod.Card, 3.00m, 0, Ana, "pi_3", status: PaymentStatus.Failed),
        ];
        Refund[] refunds =
        [
            new() { Id = Id(30), PaymentId = Id(21), Method = PaymentMethod.Cash, Status = RefundStatus.Succeeded, Amount = 6.53m, TaxRefunded = 0.53m },
            new() { Id = Id(31), PaymentId = Id(22), Method = PaymentMethod.Card, Status = RefundStatus.Succeeded, Amount = 16.33m, TaxRefunded = 1.33m, TipRefunded = 3.00m },
            new() { Id = Id(32), PaymentId = Id(20), Method = PaymentMethod.Card, Status = RefundStatus.Failed, Amount = 10.18m },
        ];
        var drawer = new DrawerSession { Id = Id(40), DeviceId = Id(41), OpenedAt = Window.From.AddHours(3), ClosedAt = Window.From.AddHours(15), OpeningFloat = 100m, CountedAmount = 109.00m };
        CashMovement[] movements =
        [
            new() { Type = CashMovementType.Sale, Amount = 20.70m },
            new() { Type = CashMovementType.Refund, Amount = -6.53m },
            new() { Type = CashMovementType.PaidOut, Amount = -5.00m },
        ];
        var input = new ZReportInput(
            Store, "Manhattan", Day, Window.From, Window.To, "America/New_York", "USD", [card, cash, cancelled, unpaid], payments, refunds,
            payments.ToDictionary(p => p.Id), PendingRefunds: 0, [(drawer, movements)], new Dictionary<Guid, string> { [Ana] = "Ana Diaz", [Ben] = "Ben Ito" });
        var psp = ZReportBuilder.Reconcile(payments, [new PspCharge("pi_1", 1201, Store, Window.From.AddHours(5)), new PspCharge("pi_2", 1933, Store, Window.From.AddHours(6))], Store, Window.From, Window.To);

        var report = ZReportBuilder.Build(input, 1, new DateTimeOffset(2026, 12, 10, 4, 30, 0, TimeSpan.Zero), psp);

        Assert.Equal("""
            {"storeId":"0193a000-0000-7000-8000-000000000001","storeName":"Manhattan","businessDate":"2026-12-09","version":1,"from":"2026-12-09T09:00:00+00:00","to":"2026-12-10T09:00:00+00:00","timeZone":"America/New_York","currency":"USD","generatedAt":"2026-12-10T04:30:00+00:00",
            "sales":{"ordersCount":3,"grossSales":46.35,"discounts":2.00,"netSales":44.35,"taxableSales":30.35,"exemptSales":14.00,"taxCollected":2.69,"totalWithTax":47.04,"byCategory":[{"taxCategory":"PreparedFoodAndDrink","taxable":30.35,"exempt":0},{"taxCategory":"PackagedGroceryFood","taxable":0,"exempt":14.00}]},
            "payments":{"byMethod":[{"method":"Card","count":2,"amount":26.51,"tips":4.83,"total":31.34},{"method":"Cash","count":1,"amount":20.50,"tips":0.20,"total":20.70}],"cardTotal":31.34,"cashCollected":20.50,"cashRounding":0.03},
            "tips":{"cardTips":1.83,"cashTips":0.20,"total":2.03,"byStaff":[{"staffId":"0193a000-0000-7000-8000-000000000002","staffName":"Ana Diaz","cardTips":1.83,"cashTips":0.20,"ordersCount":2,"total":2.03},{"staffId":"0193a000-0000-7000-8000-000000000003","staffName":"Ben Ito","cardTips":0.00,"cashTips":0,"ordersCount":1,"total":0.00}]},
            "refunds":{"count":2,"amount":22.86,"taxRefunded":1.86,"tipsRefunded":3.00,"total":25.86,"byMethod":[{"method":"Card","count":1,"amount":16.33,"tips":3.00,"total":19.33},{"method":"Cash","count":1,"amount":6.53,"tips":0,"total":6.53}],"pendingCount":0},
            "cancellations":{"unpaid":1,"paid":1},
            "drawers":{"sessions":[{"id":"0193a000-0000-7000-8000-000000000028","deviceId":"0193a000-0000-7000-8000-000000000029","openedAt":"2026-12-09T12:00:00+00:00","closedAt":"2026-12-10T00:00:00+00:00","openingFloat":100,"cashSales":20.70,"cashRefunds":6.53,"paidIn":0,"paidOut":5.00,"tipOut":0,"expected":109.17,"counted":109.00,"variance":-0.17}],"expected":109.17,"counted":109.00,"variance":-0.17},
            "psp":{"checked":true,"error":null,"ourCardTotal":31.34,"pspCardTotal":31.34,"difference":0.00,"unmatched":[]},
            "netTaxDue":0.83}
            """.Replace("\n", "", StringComparison.Ordinal).Replace("\r", "", StringComparison.Ordinal), JsonSerializer.Serialize(report, DayCloseService.Json));
    }

    [Fact]
    public void PSP_charges_are_matched_by_reference_and_every_difference_is_listed()
    {
        Payment[] ours =
        [
            Pay(1, Order(1, 5m, 5m, 0, 5m, 0, 0), PaymentMethod.Card, 5.00m, 1.00m, Ana, "pi_a"),
            Pay(2, Order(2, 7m, 7m, 0, 7m, 0, 0), PaymentMethod.Card, 7.00m, 0, Ana, "pi_b"),
            Pay(3, Order(3, 9m, 9m, 0, 9m, 0, 0), PaymentMethod.Card, 9.00m, 0, Ana, "pi_c"),
        ];
        PspCharge[] charges =
        [
            new("pi_a", 600, Store, Window.From.AddMinutes(-20)), // tapped just before the day started: still matched
            new("pi_b", 650, Store, Window.From.AddHours(1)),
            new("pi_x", 300, null, Window.From.AddHours(2)),
            new("pi_y", 400, Id(99), Window.From.AddHours(2)), // another store
            new("pi_z", 500, Store, Window.To.AddMinutes(10)), // the next day
        ];

        var psp = ZReportBuilder.Reconcile(ours, charges, Store, Window.From, Window.To);

        Assert.Equal((22.00m, 15.50m, -6.50m), (psp.OurCardTotal, psp.PspCardTotal, psp.Difference));
        Assert.Equal(
            ["pi_b Different amount 7.00 6.50", "pi_c Not found at the PSP 9.00 ", "pi_x Charged at the PSP, not in our records  3.00"],
            psp.Unmatched.Select(u => $"{u.PspReference} {u.Problem} {u.Ours:0.00} {u.Psp:0.00}"));
    }

    [Fact]
    public void The_business_day_runs_from_4_am_to_4_am_local_also_across_a_clock_change()
    {
        var normal = StoreReplica.WindowOf(new DateOnly(2026, 12, 9), "America/New_York", new TimeOnly(4, 0));
        var springForward = StoreReplica.WindowOf(new DateOnly(2026, 3, 7), "America/New_York", new TimeOnly(4, 0));

        Assert.Equal((new DateTimeOffset(2026, 12, 9, 9, 0, 0, TimeSpan.Zero), TimeSpan.FromHours(24)), (normal.From, normal.To - normal.From));
        Assert.Equal(TimeSpan.FromHours(23), springForward.To - springForward.From);
        Assert.Equal(new DateOnly(2026, 12, 9), StoreReplica.BusinessDateOf(normal.To.AddTicks(-1), "America/New_York", new TimeOnly(4, 0)));
    }

    [Theory]
    [InlineData("Ana Diaz", "Ana Diaz")]
    [InlineData("Diaz, Ana", "\"Diaz, Ana\"")]
    [InlineData("Ana \"Bee\"", "\"Ana \"\"Bee\"\"\"")]
    [InlineData("=1+2", "\"'=1+2\"")]
    public void Staff_names_are_quoted_for_Excel(string name, string expected) => Assert.Equal(expected, DayCloseEndpoints.Quote(name));

    [Fact]
    public void The_Z_report_renders_as_a_PDF()
    {
        var empty = ZReportBuilder.Build(
            new ZReportInput(Store, "Manhattan", Day, Window.From, Window.To, "America/New_York", "USD", [], [], [], new Dictionary<Guid, Payment>(), 0, [], new Dictionary<Guid, string>()),
            1, Window.To, ZPsp.NotChecked("The PSP could not be read."));

        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(ZReportPdf.Render(empty, superseded: true), 0, 4));
    }

    private static Guid Id(int n) => Guid.Parse($"0193a000-0000-7000-8000-{n:x12}");

    private static OrderSnapshot Order(int n, decimal total, decimal gross, decimal discount, decimal taxable, decimal exempt, decimal tax, SnapshotStatus status = SnapshotStatus.Paid) => new()
    {
        OrderId = Id(n),
        StoreId = Store,
        BusinessDate = Day,
        Subtotal = gross,
        DiscountTotal = discount,
        TaxableSubtotal = taxable,
        ExemptSubtotal = exempt,
        TaxTotal = tax,
        Total = total,
        Status = status,
        Lines = JsonSerializer.Serialize(
            new[] { (TaxCategory.PreparedFoodAndDrink, taxable, true), (TaxCategory.PackagedGroceryFood, exempt, false) }
                .Where(l => l.Item2 != 0)
                .Select(l => new OrderLine(Guid.Empty, Guid.Empty, l.Item1.ToString(), "M", 1, l.Item2, [], l.Item2, l.Item1, l.Item3, null, Station.Bar, null)),
            CoffeeShop.Messaging.EventSerialization.Options),
    };

    private static Payment Pay(int n, OrderSnapshot order, PaymentMethod method, decimal collected, decimal tip, Guid staff, string? reference = null, decimal rounding = 0, PaymentStatus status = PaymentStatus.Succeeded) => new()
    {
        Id = Id(n),
        OrderId = order.OrderId,
        Method = method,
        Status = status,
        AmountCollected = collected,
        TipAmount = tip,
        RoundingAdjustment = rounding,
        StaffId = staff,
        PspReference = reference,
        CompletedAt = Window.From.AddHours(n),
    };
}
