using CoffeeShop.Contracts;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Bad.Contracts;

/// <summary>Violates rule 2: a contract that depends on EF Core.</summary>
[Topic("bad.events")]
public sealed record BadEvent(Guid Id) : IntegrationEvent
{
    public static Type Leak => typeof(DbContext);
}
