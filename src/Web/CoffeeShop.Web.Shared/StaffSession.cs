using CoffeeShop.Catalog.Contracts;

namespace CoffeeShop.Web.Shared;

/// <summary>
/// The staff member signed in on this device with their PIN (T14 staff token). Kept in memory only: a reload, a lock
/// or <see cref="ClientOptions.IdleLockSeconds"/> without a touch signs them out. Never written to storage.
/// </summary>
public sealed class StaffSession : IDisposable
{
    private readonly TimeProvider _clock;
    private readonly TimeSpan _idleLock;
    private ITimer? _timer;
    private DateTimeOffset _lastTouch;

    public StaffSession(ClientOptions options, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(options);
        _clock = clock;
        _idleLock = TimeSpan.FromSeconds(Math.Max(10, options.IdleLockSeconds));
    }

    /// <summary>Raised after a sign-in, a lock or an expiry.</summary>
    public event Action? Changed;

    public StaffRosterEntryDto? Staff { get; private set; }

    public string? Token { get; private set; }

    public DateTimeOffset? ExpiresAt { get; private set; }

    public bool IsSignedIn => Token is not null && ExpiresAt > _clock.GetUtcNow();

    public void SignIn(PinSessionResponse session)
    {
        ArgumentNullException.ThrowIfNull(session);
        Staff = session.Staff;
        Token = session.StaffToken;
        ExpiresAt = session.ExpiresAt;
        _lastTouch = _clock.GetUtcNow();
        _timer?.Dispose();
        _timer = _clock.CreateTimer(_ => CheckIdle(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        Changed?.Invoke();
    }

    /// <summary>A touch or key press: restarts the idle timer.</summary>
    public void Touch() => _lastTouch = _clock.GetUtcNow();

    /// <summary>Signs the staff member out (Lock button, idle timeout, token expiry, a 401 with the staff token).</summary>
    public void Lock()
    {
        _timer?.Dispose();
        _timer = null;
        var wasSignedIn = Token is not null;
        Staff = null;
        Token = null;
        ExpiresAt = null;
        if (wasSignedIn)
        {
            Changed?.Invoke();
        }
    }

    public void Dispose() => _timer?.Dispose();

    private void CheckIdle()
    {
        var now = _clock.GetUtcNow();
        if (Token is not null && (now - _lastTouch >= _idleLock || ExpiresAt <= now))
        {
            Lock();
        }
    }
}
