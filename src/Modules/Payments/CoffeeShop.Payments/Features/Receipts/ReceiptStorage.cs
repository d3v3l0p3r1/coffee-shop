using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Azure.Storage.Sas;

namespace CoffeeShop.Payments.Features.Receipts;

/// <summary>Where receipt PDFs live: <c>{storeId}/{yyyy}/{receiptNumber}.pdf</c> in the container <c>receipts</c> (7 years, Bicep lifecycle).</summary>
internal interface IReceiptStore
{
    Task SaveAsync(string path, byte[] pdf, CancellationToken ct);

    Task<Stream?> OpenAsync(string path, CancellationToken ct);

    /// <summary>A read link valid for <paramref name="lifetime"/>, or null when this store has none (the API streams the file).</summary>
    Task<Uri?> ReadUrlAsync(string path, TimeSpan lifetime, CancellationToken ct);
}

/// <summary>Options of section <c>Storage</c> (shared with Catalog's images).</summary>
internal sealed class ReceiptStorageOptions
{
    public const string SectionName = "Storage";

    /// <summary>Blob endpoint of the storage account, set by Bicep; the host's managed identity writes.</summary>
    public Uri? BlobEndpoint { get; set; }

    /// <summary>Folder for receipts when no blob endpoint is set (development and tests). Default: a temp folder.</summary>
    public string? ReceiptsPath { get; set; }
}

/// <summary>
/// Azure Blob Storage. Read links: a user delegation SAS (Entra, no account keys) or, with a shared key client (Azurite
/// in tests), a service SAS; read only, for one blob.
/// </summary>
internal sealed class BlobReceiptStore(BlobContainerClient container, TimeProvider clock) : IReceiptStore
{
    public const string ContainerName = "receipts";

    public async Task SaveAsync(string path, byte[] pdf, CancellationToken ct) =>
        await container.GetBlobClient(path).UploadAsync(
            new BinaryData(pdf),
            new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = "application/pdf" } },
            ct);

    public async Task<Stream?> OpenAsync(string path, CancellationToken ct)
    {
        try
        {
            return await container.GetBlobClient(path).OpenReadAsync(cancellationToken: ct);
        }
        catch (Azure.RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task<Uri?> ReadUrlAsync(string path, TimeSpan lifetime, CancellationToken ct)
    {
        var blob = container.GetBlobClient(path);
        var now = clock.GetUtcNow();
        var sas = new BlobSasBuilder(BlobSasPermissions.Read, now + lifetime)
        {
            BlobContainerName = container.Name,
            BlobName = path,
            Resource = "b",
            StartsOn = now.AddMinutes(-1),
            ContentType = "application/pdf",
        };
        if (blob.CanGenerateSasUri)
        {
            return blob.GenerateSasUri(sas);
        }

        var service = container.GetParentBlobServiceClient();
        var key = await service.GetUserDelegationKeyAsync(now.AddMinutes(-1), now + lifetime, ct);
        return new BlobUriBuilder(blob.Uri) { Sas = sas.ToSasQueryParameters(key.Value, service.AccountName) }.ToUri();
    }
}

/// <summary>A local folder: development without Azure, and tests.</summary>
internal sealed class FileReceiptStore(string root) : IReceiptStore
{
    public string Root { get; } = Path.GetFullPath(root);

    public async Task SaveAsync(string path, byte[] pdf, CancellationToken ct)
    {
        var file = Resolve(path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllBytesAsync(file, pdf, ct);
    }

    public Task<Stream?> OpenAsync(string path, CancellationToken ct)
    {
        var file = Resolve(path);
        return Task.FromResult<Stream?>(File.Exists(file) ? File.OpenRead(file) : null);
    }

    public Task<Uri?> ReadUrlAsync(string path, TimeSpan lifetime, CancellationToken ct) => Task.FromResult<Uri?>(null);

    private string Resolve(string path)
    {
        var file = Path.GetFullPath(Path.Combine(Root, path));
        return file.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? file
            : throw new ArgumentException("Path outside the receipts folder.", nameof(path));
    }
}
