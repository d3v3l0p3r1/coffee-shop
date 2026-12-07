using CoffeeShop.Messaging;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Bad.Contracts;

/// <summary>Violates rule 2: a contract that depends on EF Core.</summary>
[EventType("coffeeshop.bad.BadEvent.v1", Topic = "bad.events")]
public sealed record BadEvent(Guid Id) : IntegrationEvent
{
    public static Type Leak => typeof(DbContext);
}
