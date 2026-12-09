using CoffeeShop.Persistence;

namespace CoffeeShop.Payments.Features.Terminals;

/// <summary>A card reader of a store (Stripe: <c>tmr_…</c>), optionally paired with one POS device.</summary>
[Audited]
internal sealed class Terminal : IStoreScoped
{
    public Guid Id { get; set; }
    public Guid StoreId { get; set; }

    /// <summary>The PSP's reader id.</summary>
    public string PspReaderId { get; set; } = "";

    public string Label { get; set; } = "";

    /// <summary>The POS device (its Entra object id) that uses this reader.</summary>
    public Guid? PairedDeviceId { get; set; }

    public bool IsActive { get; set; } = true;
}
