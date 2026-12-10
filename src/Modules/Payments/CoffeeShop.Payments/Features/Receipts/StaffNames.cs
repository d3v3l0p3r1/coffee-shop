using CoffeeShop.Catalog.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Payments.Features.Receipts;

/// <summary>
/// A staff member's first name for receipts, read from Catalog's roster through <see cref="ICatalogQueries"/> (read-only,
/// for the current store). Called in the request that starts a payment or a refund; null when Catalog is not in this
/// host or the staff member is unknown.
/// </summary>
internal sealed class StaffNames(IServiceProvider services)
{
    public async Task<string?> FirstNameAsync(Guid? staffId, CancellationToken ct)
    {
        if (staffId is not { } id || services.GetService<ICatalogQueries>() is not { } catalog)
        {
            return null;
        }

        var roster = await catalog.GetStaffRosterAsync(ct);
        return roster.FirstOrDefault(s => s.Id == id)?.DisplayName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
    }
}
