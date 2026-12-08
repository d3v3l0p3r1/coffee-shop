using System.Security.Cryptography;
using Azure.Core;
using Azure.Security.KeyVault.Keys;
using Azure.Security.KeyVault.Keys.Cryptography;

namespace CoffeeShop.Security.StaffTokens;

/// <summary>An RSA public key that verifies staff tokens, published in the staff JWKS.</summary>
public sealed record StaffTokenPublicKey(string KeyId, RSAParameters Parameters);

/// <summary>Signs staff tokens with RS256 and lists the public keys that verify them.</summary>
public interface IStaffTokenSigner
{
    /// <summary>Id (<c>kid</c>) of the key that <see cref="SignAsync"/> uses now.</summary>
    Task<string> GetCurrentKeyIdAsync(CancellationToken cancellationToken);

    /// <summary>Signs <paramref name="data"/> (the JWT's <c>header.payload</c>) with the current key.</summary>
    Task<(string KeyId, byte[] Signature)> SignAsync(byte[] data, CancellationToken cancellationToken);

    /// <summary>Every key a valid token may be signed with: the current one and, after a rotation, older enabled versions.</summary>
    Task<IReadOnlyList<StaffTokenPublicKey>> GetPublicKeysAsync(CancellationToken cancellationToken);
}

/// <summary>
/// In-memory RSA key, new on every start: Development and tests. Tokens do not survive a restart, and a second host
/// instance would not accept them, so Production uses <see cref="KeyVaultStaffTokenSigner"/>.
/// </summary>
internal sealed class LocalStaffTokenSigner : IStaffTokenSigner, IDisposable
{
    private readonly RSA _rsa = RSA.Create(2048);
    private readonly string _keyId = $"local-{Guid.NewGuid():N}";

    public Task<string> GetCurrentKeyIdAsync(CancellationToken cancellationToken) => Task.FromResult(_keyId);

    public Task<(string KeyId, byte[] Signature)> SignAsync(byte[] data, CancellationToken cancellationToken) =>
        Task.FromResult((_keyId, _rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)));

    public Task<IReadOnlyList<StaffTokenPublicKey>> GetPublicKeysAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<StaffTokenPublicKey>>([new StaffTokenPublicKey(_keyId, _rsa.ExportParameters(includePrivateParameters: false))]);

    public void Dispose() => _rsa.Dispose();
}

/// <summary>
/// Signs with the Key Vault key <c>staff-token-signing</c> through <see cref="CryptographyClient.SignDataAsync(SignatureAlgorithm, byte[], CancellationToken)"/>:
/// the private key never leaves the vault. The key id (<c>kid</c>) is the key version, so tokens signed before a
/// rotation stay valid until they expire. The host's managed identity needs <c>Key Vault Crypto User</c>.
/// </summary>
internal sealed class KeyVaultStaffTokenSigner(KeyClient keys, TokenCredential credential, string keyName, TimeProvider clock) : IStaffTokenSigner, IDisposable
{
    private static readonly TimeSpan Refresh = TimeSpan.FromMinutes(10);
    private readonly SemaphoreSlim _lock = new(1, 1);
    private (DateTimeOffset LoadedAt, KeyVaultKey Key, CryptographyClient Crypto)? _current;
    private (DateTimeOffset LoadedAt, IReadOnlyList<StaffTokenPublicKey> Keys)? _public;

    public async Task<string> GetCurrentKeyIdAsync(CancellationToken cancellationToken) =>
        (await CurrentAsync(cancellationToken)).Item2.Properties.Version;

    public async Task<(string KeyId, byte[] Signature)> SignAsync(byte[] data, CancellationToken cancellationToken)
    {
        var (_, key, crypto) = await CurrentAsync(cancellationToken);
        var result = await crypto.SignDataAsync(SignatureAlgorithm.RS256, data, cancellationToken);
        return (key.Properties.Version, result.Signature);
    }

    public async Task<IReadOnlyList<StaffTokenPublicKey>> GetPublicKeysAsync(CancellationToken cancellationToken)
    {
        // Reload when stale, or when this instance already signs with a version the cached list does not have yet.
        if (_public is { } cached && clock.GetUtcNow() - cached.LoadedAt < Refresh
            && (_current is not { } current || cached.Keys.Any(k => k.KeyId == current.Key.Properties.Version)))
        {
            return cached.Keys;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            var now = clock.GetUtcNow();
            var list = new List<StaffTokenPublicKey>();
            await foreach (var version in keys.GetPropertiesOfKeyVersionsAsync(keyName, cancellationToken))
            {
                if (version.Enabled == true && (version.ExpiresOn is null || version.ExpiresOn > now))
                {
                    KeyVaultKey key = await keys.GetKeyAsync(keyName, version.Version, cancellationToken);
                    using var rsa = key.Key.ToRSA();
                    list.Add(new StaffTokenPublicKey(version.Version, rsa.ExportParameters(includePrivateParameters: false)));
                }
            }

            _public = (now, list);
            return list;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<(DateTimeOffset, KeyVaultKey, CryptographyClient)> CurrentAsync(CancellationToken cancellationToken)
    {
        if (_current is { } cached && clock.GetUtcNow() - cached.LoadedAt < Refresh)
        {
            return cached;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            KeyVaultKey key = await keys.GetKeyAsync(keyName, cancellationToken: cancellationToken);
            var crypto = _current is { } previous && previous.Key.Id == key.Id ? previous.Crypto : new CryptographyClient(key.Id, credential);
            _current = (clock.GetUtcNow(), key, crypto);
            return _current.Value;
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Dispose() => _lock.Dispose();
}
