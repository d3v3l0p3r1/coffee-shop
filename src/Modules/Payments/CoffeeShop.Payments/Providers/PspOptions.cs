namespace CoffeeShop.Payments.Providers;

/// <summary>
/// Section <c>Psp</c>. <c>Provider</c> is <c>Fake</c> (default) or <c>Stripe</c>. The Stripe keys come from Key Vault
/// (secrets <c>Psp--Stripe--ApiKey</c> and <c>Psp--Stripe--WebhookSecret</c>), never from config files.
/// </summary>
internal sealed class PspOptions
{
    public const string SectionName = "Psp";

    public string Provider { get; set; } = "Fake";

    public StripeOptions Stripe { get; set; } = new();

    public FakeOptions Fake { get; set; } = new();

    internal sealed class StripeOptions
    {
        public string? ApiKey { get; set; }

        public string? WebhookSecret { get; set; }

        /// <summary>Allowed age of a webhook signature.</summary>
        public TimeSpan WebhookTolerance { get; set; } = TimeSpan.FromMinutes(5);
    }

    internal sealed class FakeOptions
    {
        /// <summary>Time from start to the simulated tap. Default 2 s.</summary>
        public TimeSpan TapDelay { get; set; } = TimeSpan.FromSeconds(2);

        /// <summary>Where the fake PSP posts its webhooks; empty = this host's own address + <c>/webhooks/psp/fake</c>.</summary>
        public Uri? WebhookUrl { get; set; }

        /// <summary>Signing secret of the fake webhooks; empty = a random one per process.</summary>
        public string? WebhookSecret { get; set; }
    }
}
