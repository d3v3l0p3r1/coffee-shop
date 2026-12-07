using CoffeeShop.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Messaging.Outbox;

/// <summary>
/// Runs one handler call in its own DI scope, inside the idempotent inbox (plan §7.4) when the consumer group is a
/// module with a DbContext:
/// <code>
/// begin; insert into processed_messages ... on conflict do nothing  -- 0 rows: duplicate, roll back, skip
/// handler (same DbContext, may Publish); SaveChanges; commit
/// </code>
/// The inbox row, the handler's changes and the events it publishes commit together, so a redelivered message has
/// no second effect. Without a module DbContext (or without a <c>ce_id</c>) the handler runs as is.
/// </summary>
internal static class Inbox
{
    /// <summary>Returns false when the message had already been processed by this consumer.</summary>
    public static async Task<bool> RunAsync(
        IServiceScopeFactory scopes, HandlerRegistration handler, object @event, MessageContext context, TimeProvider clock, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<MessageContextAccessor>().Current = context;
        if (services.GetService<ScopeContext>() is { } current && context.StoreId != Guid.Empty)
        {
            current.StoreId = context.StoreId;
        }

        var module = services.GetServices<ModuleDbContext>().FirstOrDefault(m => m.Schema == handler.ConsumerGroup);
        if (module is null || context.MessageId == Guid.Empty)
        {
            await handler.InvokeAsync(services, @event, context, ct);
            return true;
        }

        var db = (DbContext)services.GetRequiredService(module.ContextType);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var inserted = await db.Database.ExecuteSqlAsync(
            $"INSERT INTO processed_messages (message_id, consumer, processed_at) VALUES ({context.MessageId}, {handler.ConsumerName}, {clock.GetUtcNow()}) ON CONFLICT DO NOTHING",
            ct);
        if (inserted == 0)
        {
            await transaction.RollbackAsync(ct);
            return false;
        }

        await handler.InvokeAsync(services, @event, context, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }
}
