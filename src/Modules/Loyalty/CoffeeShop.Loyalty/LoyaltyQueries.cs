using CoffeeShop.Loyalty.Contracts;
using CoffeeShop.Loyalty.Features.Customers;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Loyalty;

internal sealed class LoyaltyQueries(LoyaltyDbContext db) : ILoyaltyQueries
{
    public async Task<RedemptionDto?> GetRedemptionAsync(Guid redemptionId, CancellationToken cancellationToken) =>
        (await db.Redemptions.AsNoTracking().SingleOrDefaultAsync(r => r.Id == redemptionId, cancellationToken))?.ToDto();

    public Task<ContactDto?> GetCustomerContactAsync(Guid customerId, CancellationToken cancellationToken) =>
        db.Customers.AsNoTracking()
            .Where(c => c.Id == customerId && c.Status == CustomerStatus.Active)
            .Select(c => new ContactDto(c.FirstName, c.Email, c.Phone, c.MarketingConsent))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<ContactDto?> GetGuestContactAsync(Guid orderId, CancellationToken cancellationToken) =>
        db.GuestContacts.AsNoTracking()
            .Where(g => g.OrderId == orderId)
            .Select(g => new ContactDto(null, g.Email, g.Phone, false))
            .SingleOrDefaultAsync(cancellationToken);
}
