using Microsoft.JSInterop;

namespace CoffeeShop.Pos.Kds;

/// <summary>Browser services the barista display needs: sounds, keeping the screen on, per-device settings.</summary>
public interface IKdsDevice
{
    /// <summary>Allows sound after a user gesture (browser autoplay rules); true when sound works.</summary>
    Task<bool> UnlockAudioAsync();

    Task<bool> IsAudioReadyAsync();

    Task PlayAsync(KdsSound sound);

    /// <summary>Screen Wake Lock API; false when the browser does not allow it.</summary>
    Task<bool> KeepAwakeAsync();

    Task<string?> GetSettingAsync(string key);

    Task SetSettingAsync(string key, string value);
}

/// <summary><see cref="IKdsDevice"/> on <c>wwwroot/js/kds.js</c> (Web Audio tones, Wake Lock, localStorage).</summary>
public sealed class BrowserKdsDevice(IJSRuntime js) : IKdsDevice, IAsyncDisposable
{
    private readonly Lazy<Task<IJSObjectReference>> _module = new(() => js.InvokeAsync<IJSObjectReference>("import", "./js/kds.js").AsTask());

    public async Task<bool> UnlockAudioAsync() => await (await _module.Value).InvokeAsync<bool>("unlockAudio");

    public async Task<bool> IsAudioReadyAsync() => await (await _module.Value).InvokeAsync<bool>("audioReady");

    public async Task PlayAsync(KdsSound sound) => await (await _module.Value).InvokeAsync<bool>("play", sound.ToString());

    public async Task<bool> KeepAwakeAsync() => await (await _module.Value).InvokeAsync<bool>("keepAwake");

    public async Task<string?> GetSettingAsync(string key) => await (await _module.Value).InvokeAsync<string?>("getSetting", key);

    public async Task SetSettingAsync(string key, string value) => await (await _module.Value).InvokeVoidAsync("setSetting", key, value);

    public async ValueTask DisposeAsync()
    {
        if (_module.IsValueCreated)
        {
            try
            {
                await (await _module.Value).DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
            }
        }
    }
}
