using CoffeeShop.Inventory.Contracts.Events;
using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts.Events;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Inventory;

internal sealed class OrderCompletedHandler(InventoryDbContext db, IEventPublisher events) : IEventHandler<OrderCompleted>
{
    public async Task HandleAsync(OrderCompleted @event, MessageContext context, CancellationToken cancellationToken)
    {
        if (await db.ProcessedOrders.AnyAsync(p => p.OrderId == @event.OrderId, cancellationToken))
        {
            return;
        }

        var stock = await db.Stock.Where(s => s.StoreId == @event.StoreId).ToDictionaryAsync(s => s.Ingredient, cancellationToken);
        var runningLow = new List<StockItem>();

        foreach (var line in @event.Lines)
        {
            var components = await db.Recipes
                .Where(r => r.MenuItemId == line.MenuItemId && r.Size == line.SizeCode)
                .ToListAsync(cancellationToken);

            foreach (var component in components)
            {
                if (!stock.TryGetValue(component.Ingredient, out var item))
                {
                    continue;
                }

                var wasAbove = item.Quantity > item.ReorderThreshold;
                item.Quantity -= component.Amount * line.Quantity;
                if (wasAbove && item.Quantity <= item.ReorderThreshold)
                {
                    runningLow.Add(item);
                }
            }
        }

        db.ProcessedOrders.Add(new ProcessedOrder { OrderId = @event.OrderId });
        await db.SaveChangesAsync(cancellationToken);

        foreach (var item in runningLow)
        {
            await events.PublishAsync(item.Id.ToString(),
                new StockLevelLow(item.Id, item.Ingredient, item.Quantity, item.ReorderThreshold, item.Unit) { StoreId = item.StoreId },
                cancellationToken);
        }
    }
}
