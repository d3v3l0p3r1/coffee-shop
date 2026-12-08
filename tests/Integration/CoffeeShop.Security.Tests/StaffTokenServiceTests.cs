using System.Text.Json;
using CoffeeShop.Security.StaffTokens;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace CoffeeShop.Security.Tests;

public sealed class StaffTokenServiceTests : IDisposable
{
    private static readonly Guid Staff = Guid.CreateVersion7();
    private static readonly Guid Store = Guid.CreateVersion7();
    private static readonly Guid Device = Guid.CreateVersion7();

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero));
    private readonly LocalStaffTokenSigner _signer = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Issued_token_validates_with_its_claims_and_expires_after_twelve_hours()
    {
        var service = Service();

        var issued = await service.IssueAsync(Staff, CoffeeShopRoles.Cashier, Store, Device, Ct);
        var claims = await service.ValidateAsync(issued.Token, Ct);

        Assert.Equal(new StaffTokenClaims(Staff, CoffeeShopRoles.Cashier, Store, Device, _clock.GetUtcNow().AddHours(12)), claims);
        Assert.Equal(_clock.GetUtcNow().AddHours(12), issued.ExpiresAt);
    }

    [Fact]
    public async Task Lifetime_is_capped_at_twelve_hours()
    {
        var service = Service(new StaffTokenOptions { Lifetime = TimeSpan.FromDays(3) });

        var issued = await service.IssueAsync(Staff, CoffeeShopRoles.Barista, Store, Device, Ct);

        Assert.Equal(_clock.GetUtcNow().AddHours(12), issued.ExpiresAt);
    }

    [Fact]
    public async Task Expired_token_is_rejected()
    {
        var service = Service();
        var issued = await service.IssueAsync(Staff, CoffeeShopRoles.Cashier, Store, Device, Ct);

        _clock.Advance(TimeSpan.FromHours(12) + TimeSpan.FromMinutes(1));

        Assert.Null(await service.ValidateAsync(issued.Token, Ct));
    }

    [Fact]
    public async Task Tampered_token_and_token_of_another_key_are_rejected()
    {
        var service = Service();
        var issued = await service.IssueAsync(Staff, CoffeeShopRoles.Cashier, Store, Device, Ct);
        var parts = issued.Token.Split('.');
        var payload = JsonSerializer.Deserialize<Dictionary<string, object>>(System.Buffers.Text.Base64Url.DecodeFromChars(parts[1]))!;
        payload["role"] = CoffeeShopRoles.Owner;
        var forged = $"{parts[0]}.{System.Buffers.Text.Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(payload))}.{parts[2]}";

        using var otherSigner = new LocalStaffTokenSigner();
        var other = new StaffTokenService(otherSigner, Options(new StaffTokenOptions()), _clock);

        Assert.Null(await service.ValidateAsync(forged, Ct));
        Assert.Null(await other.ValidateAsync(issued.Token, Ct));
        Assert.Null(await service.ValidateAsync("not-a-token", Ct));
    }

    [Fact]
    public async Task Token_with_another_issuer_is_rejected()
    {
        var foreign = Service(new StaffTokenOptions { Issuer = "someone-else" });
        var issued = await foreign.IssueAsync(Staff, CoffeeShopRoles.Cashier, Store, Device, Ct);

        Assert.Null(await Service().ValidateAsync(issued.Token, Ct));
    }

    [Fact]
    public async Task Only_staff_roles_can_be_issued()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Service().IssueAsync(Staff, CoffeeShopRoles.Admin, Store, Device, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => Service().IssueAsync(Staff, CoffeeShopRoles.PosDevice, Store, Device, Ct));
    }

    [Fact]
    public async Task Jwks_publishes_the_signing_key()
    {
        var service = Service();
        var issued = await service.IssueAsync(Staff, CoffeeShopRoles.Cashier, Store, Device, Ct);
        var kid = JsonDocument.Parse(System.Buffers.Text.Base64Url.DecodeFromChars(issued.Token.Split('.')[0])).RootElement.GetProperty("kid").GetString();

        using var jwks = JsonDocument.Parse(JsonSerializer.Serialize(await service.GetJwksAsync(Ct)));

        var key = Assert.Single(jwks.RootElement.GetProperty("keys").EnumerateArray());
        Assert.Equal(kid, key.GetProperty("kid").GetString());
        Assert.Equal("RSA", key.GetProperty("kty").GetString());
        Assert.False(key.TryGetProperty("d", out _));
    }

    public void Dispose() => _signer.Dispose();

    private StaffTokenService Service(StaffTokenOptions? options = null) => new(_signer, Options(options ?? new StaffTokenOptions()), _clock);

    private static IOptions<SecurityOptions> Options(StaffTokenOptions staff) =>
        Microsoft.Extensions.Options.Options.Create(new SecurityOptions { StaffToken = staff });
}
