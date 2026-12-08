using System.Text.RegularExpressions;
using CoffeeShop.Catalog.Features.Menu;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Catalog.Features.Images;

/// <summary>Menu image upload (Manager) and download (anonymous, cached for a year: the file name is the content hash).</summary>
internal static partial class MenuImageEndpoints
{
    public static void MapMenuImages(this IEndpointRouteBuilder app)
    {
        app.MapPost($"{MenuEndpoints.Admin}/items/{{id:guid}}/image", Upload)
            .RequireAuthorization(CoffeeShopPolicies.Manager)
            .DisableAntiforgery() // bearer tokens, no cookies: nothing to forge
            .WithMetadata(new RequestSizeLimitAttribute(MenuImageProcessor.MaxUploadBytes + (64 * 1024)))
            .WithTags(CatalogModule.Name);

        // <img> tags send no bearer token, and a menu photo is no secret.
        app.MapGet($"{MenuReader.ImagesPath}/{{storeId:guid}}/{{itemId:guid}}/{{file}}", Download)
            .AllowAnonymous()
            .WithTags(CatalogModule.Name);
    }

    private static async Task<IResult> Upload(
        Guid id, IFormFile? file, CatalogDbContext db, IMenuImageStore images, MenuPublisher publisher, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["file"] = ["Required: a JPEG, PNG or WebP image."] });
        }

        if (file.Length > MenuImageProcessor.MaxUploadBytes || !MenuImageProcessor.ContentTypes.Contains(file.ContentType))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["file"] = ["A JPEG, PNG or WebP image of at most 5 MB."] });
        }

        var item = await db.MenuItems.SingleOrDefaultAsync(i => i.Id == id && !i.IsDeleted, ct);
        if (item is null)
        {
            return TypedResults.NotFound();
        }

        using var buffer = new MemoryStream((int)file.Length);
        await file.CopyToAsync(buffer, ct);
        if (MenuImageProcessor.Process(buffer.ToArray()) is not { } resized)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["file"] = ["Not a readable JPEG, PNG or WebP image."] });
        }

        // Files first: a failed save leaves unused files, never an item pointing at missing ones.
        var path = $"{item.StoreId}/{item.Id}/{resized.Hash}";
        await images.SaveAsync($"{path}.webp", resized.Large, ct);
        await images.SaveAsync($"{path}-200.webp", resized.Thumbnail, ct);

        await using var transaction = await publisher.BeginAsync(ct);
        item.ImagePath = path;
        await publisher.CommitAsync(transaction, ct);
        return TypedResults.Ok(MenuReader.Image(path));
    }

    private static async Task<IResult> Download(HttpContext http, Guid storeId, Guid itemId, string file, IMenuImageStore images, CancellationToken ct)
    {
        if (!FileName().IsMatch(file) || await images.OpenAsync($"{storeId}/{itemId}/{file}", ct) is not { } stream)
        {
            return TypedResults.NotFound();
        }

        http.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return TypedResults.Stream(stream, "image/webp");
    }

    [GeneratedRegex("^[0-9a-f]{16}(-200)?\\.webp$")]
    private static partial Regex FileName();
}
