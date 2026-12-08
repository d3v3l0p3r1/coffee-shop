using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace CoffeeShop.Catalog.Features.Images;

/// <summary>Where menu images live. Paths are <c>{storeId}/{itemId}/{hash}.webp</c> inside the container <c>menu-images</c>.</summary>
internal interface IMenuImageStore
{
    Task SaveAsync(string path, byte[] content, CancellationToken ct);

    /// <summary>The image, or <see langword="null"/> when there is none at <paramref name="path"/>.</summary>
    Task<Stream?> OpenAsync(string path, CancellationToken ct);
}

/// <summary>Options of section <c>Storage</c>.</summary>
internal sealed class StorageOptions
{
    public const string SectionName = "Storage";

    /// <summary>Blob endpoint of the storage account (<c>https://&lt;account&gt;.blob.core.windows.net/</c>), set by Bicep.</summary>
    public Uri? BlobEndpoint { get; set; }

    /// <summary>Folder for images when no blob endpoint is set (development and tests). Default: a temp folder.</summary>
    public string? LocalPath { get; set; }
}

/// <summary>Azure Blob Storage with the host's managed identity (no keys: the account disables shared key access).</summary>
internal sealed class BlobMenuImageStore(Uri endpoint) : IMenuImageStore
{
    public const string ContainerName = "menu-images";

    private readonly BlobContainerClient _container = new(new Uri(endpoint, ContainerName), new DefaultAzureCredential());

    public async Task SaveAsync(string path, byte[] content, CancellationToken ct) =>
        await _container.GetBlobClient(path).UploadAsync(
            new BinaryData(content),
            new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = "image/webp" } },
            ct);

    public async Task<Stream?> OpenAsync(string path, CancellationToken ct)
    {
        try
        {
            return await _container.GetBlobClient(path).OpenReadAsync(cancellationToken: ct);
        }
        catch (Azure.RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }
}

/// <summary>A local folder: development without Azure, and tests.</summary>
internal sealed class FileMenuImageStore(string root) : IMenuImageStore
{
    public string Root { get; } = Path.GetFullPath(root);

    public async Task SaveAsync(string path, byte[] content, CancellationToken ct)
    {
        var file = Resolve(path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllBytesAsync(file, content, ct);
    }

    public Task<Stream?> OpenAsync(string path, CancellationToken ct)
    {
        var file = Resolve(path);
        return Task.FromResult<Stream?>(File.Exists(file) ? File.OpenRead(file) : null);
    }

    // Paths come from validated route values (guids and a hex hash), but never leave the root anyway.
    private string Resolve(string path)
    {
        var file = Path.GetFullPath(Path.Combine(Root, path));
        return file.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? file
            : throw new ArgumentException("Path outside the image folder.", nameof(path));
    }
}
