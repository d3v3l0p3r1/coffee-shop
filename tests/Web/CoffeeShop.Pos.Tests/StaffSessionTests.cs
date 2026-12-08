using CoffeeShop.Catalog.Contracts;
using CoffeeShop.Web.Shared;
using Microsoft.Extensions.Time.Testing;

namespace CoffeeShop.Pos.Tests;

public sealed class StaffSessionTests
{
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);

    [Fact]
    public void Two_minutes_without_a_touch_lock_the_session()
    {
        using var session = Session(idleSeconds: 120);
        var locked = 0;
        session.Changed += () => locked += session.IsSignedIn ? 0 : 1;
        session.SignIn(new PinSessionResponse("staff-token", _clock.GetUtcNow().AddHours(12), new StaffRosterEntryDto(Guid.CreateVersion7(), "Alex", "Cashier")));

        _clock.Advance(TimeSpan.FromSeconds(100));
        session.Touch();
        _clock.Advance(TimeSpan.FromSeconds(100));
        Assert.True(session.IsSignedIn); // the touch restarted the timer

        _clock.Advance(TimeSpan.FromSeconds(21));
        Assert.False(session.IsSignedIn);
        Assert.Null(session.Token);
        Assert.Equal(1, locked);
    }

    [Fact]
    public void An_expired_staff_token_signs_out()
    {
        using var session = Session(idleSeconds: 3600);
        session.SignIn(new PinSessionResponse("staff-token", _clock.GetUtcNow().AddSeconds(30), new StaffRosterEntryDto(Guid.CreateVersion7(), "Alex", "Cashier")));

        _clock.Advance(TimeSpan.FromSeconds(31));

        Assert.False(session.IsSignedIn);
    }

    [Fact]
    public async Task The_staff_token_goes_in_a_header_and_a_401_locks_the_session()
    {
        using var session = Session(idleSeconds: 120);
        session.SignIn(new PinSessionResponse("staff-token", _clock.GetUtcNow().AddHours(1), new StaffRosterEntryDto(Guid.CreateVersion7(), "Alex", "Cashier")));
        string? header = null;
        var handler = new StubHandler
        {
            Respond = request =>
            {
                header = request.Headers.TryGetValues(ApiAuthHandler.StaffTokenHeader, out var values) ? values.Single() : null;
                return new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized);
            },
        };
        var api = new CoffeeShopApi(new HttpClient(new ApiAuthHandler(new FixedDevice(), session) { InnerHandler = handler }) { BaseAddress = new Uri("http://api.test/") }, session);

        await Assert.ThrowsAsync<ApiException>(() => api.GetOrderAsync(Guid.CreateVersion7(), TestContext.Current.CancellationToken));

        Assert.Equal("staff-token", header);
        Assert.False(session.IsSignedIn);
    }

    private StaffSession Session(int idleSeconds) =>
        new(new ClientOptions { ApiBaseUrl = new Uri("http://api.test/"), IdleLockSeconds = idleSeconds }, _clock);

    private sealed class FixedDevice : IDeviceTokenProvider
    {
        public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("device-token");
    }
}
