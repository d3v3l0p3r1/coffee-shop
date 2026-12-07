# T07 · Event contracts, envelope and topic catalogue

**Phase:** 1 · **Estimate:** M

## Goal
Every module publishes its integration events from its own `CoffeeShop.<Module>.Contracts` project; together they define every topic, key and event payload in the system, with a CloudEvents envelope in Kafka headers and CI contract tests that block breaking changes. All module tasks implement against this catalogue. Because modules talk through Kafka from day one (D16), these contracts stay the same when a module becomes a microservice.

## Plan refs
§7.2 (topic design), §7.3 (event contracts), §6 (who publishes / consumes), R11.

## Depends on
T04, T01 (D4, D5).

## Scope
**In:** C# records for all events below, each in its producing module's `.Contracts` project; shared envelope types, header names and serializer options in `CoffeeShop.Messaging.Abstractions`; topic constants; JSON Schema export; compatibility test. Project references inside the monorepo; NuGet packaging of a `.Contracts` project only when its module is extracted (T44).
**Out:** producer/consumer code (T08), outbox (T09).

## Design

### Topics (§7.2)
| Topic | Producer | Kafka key | Partitions | Retention | Consumer groups |
|---|---|---|---|---|---|
| `catalog.menu-events.v1` | Catalog | `menuItemId` (store events: `storeId`) | 2 | 7 d | ordering, inventory, barista, payments |
| `catalog.menu-snapshot.v1` (compacted) | Catalog | `menu:{menuItemId}`, `recipe:{menuItemId}`, `store:{storeId}` | 2 | compacted | bootstrap for any new consumer |
| `ordering.order-events.v1` | Ordering | `orderId` | 4 | 7 d | payments, barista, inventory, loyalty, notifications |
| `payments.payment-events.v1` | Payments | `orderId` | 4 | 7 d | ordering, loyalty, notifications |
| `barista.ticket-events.v1` | Barista | `orderId` | 2 | 7 d | ordering, notifications |
| `inventory.stock-events.v1` | Inventory | `ingredientId` | 2 | 7 d | catalog, notifications |
| `loyalty.points-events.v1` | Loyalty | `customerId` | 2 | 7 d | notifications |
| `platform.retry.v1` | any consumer | original key | 2 | 7 d | every consumer group (filters by header) |
| `platform.dlq.v1` | any consumer | original key | 2 | 7 d | ops tooling |

9 of the 10 event hubs allowed per Event Hubs Standard namespace. **Adding a topic needs a decision** (second namespace, Premium or Confluent). Payments also consumes `catalog.menu-events.v1` **(design choice)** for `StoreSettingsChanged` (cash rules, certificate number).

### Envelope (Kafka headers)
| Header | Value |
|---|---|
| `ce_specversion` | `1.0` |
| `ce_id` | message id, UUIDv7 (= outbox row id; used by the inbox) |
| `ce_type` | `coffeeshop.<module>.<EventName>.v1`, e.g. `coffeeshop.ordering.OrderPlaced.v1` |
| `ce_source` | `/coffeeshop/<service>` |
| `ce_time` | RFC 3339 UTC |
| `ce_subject` | aggregate id (same as key) |
| `content-type` | `application/json` |
| `traceparent` / `tracestate` | W3C trace context |
| `store-id` | store UUID |
| `correlation-id` | id of the business flow (= `orderId` for order flows) |
| `causation-id` | `ce_id` of the message that caused this one, if any |

Payload: UTF-8 JSON, `System.Text.Json`, camelCase, enums as strings, `decimal` as JSON number, dates as ISO 8601 UTC. Unknown fields must be ignored by consumers.

### Shared types
```csharp
public enum ConsumptionMode { DineIn, ToGo }
public enum OrderChannel { Counter, Online }
public enum TaxCategory { PreparedFoodAndDrink, PackagedGroceryFood, NonFood, NotTaxable }
public enum Station { Bar, Food }
public enum PaymentMethod { Card, Cash }

public sealed record OrderLineModifier(Guid OptionId, string Name, decimal PriceDelta, int Quantity);
public sealed record OrderLine(
    Guid LineId, Guid MenuItemId, string Name, string SizeCode, int Quantity,
    decimal UnitPrice,                          // base size price, before modifiers
    IReadOnlyList<OrderLineModifier> Modifiers,
    decimal LineTotal,                          // (UnitPrice + Σ modifier deltas) × Quantity − line discount
    TaxCategory TaxCategory, bool Taxable,      // Taxable = result of tax rules for this order's ConsumptionMode
    Guid? ComboId, Station Station, string? Notes);
```

### Event catalogue
<a id="event-catalogue"></a>
All events also carry `StoreId` and `OccurredAt` (from base record `IntegrationEvent`).

**Catalog → `catalog.menu-events.v1`**
| Event | Fields | Notes |
|---|---|---|
| `MenuItemChanged` | `MenuItemId, CategoryId, CategoryName, Name, Description?, TaxCategory, IsCombo, ComboComponents[]?, Sizes[{SizeCode, Name, Price}], ModifierGroups[{GroupId, Name, MinSelect, MaxSelect, Options[{OptionId, Name, PriceDelta, Allergens[]}]}], Allergens[], Calories?, Station, IsAvailable, IsDeleted, Version` | Full state (event-carried state transfer). `Version` increases by 1 per change; consumers ignore older versions. |
| `MenuItemAvailabilityChanged` | `MenuItemId, IsAvailable, Reason (Manual, StockDepleted, StockRestored), IngredientId?, Version` | |
| `PriceChanged` | `MenuItemId, SizeCode, OldPrice, NewPrice, Version` | Informational; `MenuItemChanged` is also emitted with the new full state. |
| `RecipeChanged` | `MenuItemId, Recipes[{SizeCode, Ingredients[{IngredientId, Quantity, Unit}]}], ModifierEffects[{OptionId, IngredientId, QuantityDelta, ReplacesIngredientId?}], Version` | Units: `g`, `ml`, `pcs`. |
| `StoreSettingsChanged` | `Name, TimeZone, Currency, TaxRates[{Rate, EffectiveFrom}], TaxRules[{TaxCategory, ConsumptionMode, Taxable}], CashMaxBill, CashRoundingIncrement, CertificateOfAuthority?, ReceiptFooter?, BusinessDayStartsAt, Version` | Key = `storeId`. |

**Ordering → `ordering.order-events.v1`**
| Event | Fields | Notes |
|---|---|---|
| `OrderCreated` | `OrderId, OrderNumber, Channel, ConsumptionMode, CustomerId?, Lines[], Subtotal, DiscountTotal, TaxableSubtotal, ExemptSubtotal, TaxRate, TaxTotal, Total, Currency, CreatedByStaffId?, LoyaltyRedemptionId?` | Status `Pending`. Payments uses it to know the amount due and tax breakdown. |
| `OrderPlaced` | `OrderId, OrderNumber, Channel, ConsumptionMode, TicketLabel?, Lines[], PaidAt, LoyaltyRedemptionId?, PickupAt?` | Order is paid; Barista creates a ticket. `TicketLabel` = optional cup name, max 20 chars. |
| `OrderCancelled` | `OrderId, Reason (PaymentFailed, PaymentTimeout, CancelledByStaff, CancelledByCustomer, PaymentAfterCancel), WasPaid` | If `WasPaid`, a refund is handled by Payments (T25). |
| `OrderCompleted` | `OrderId, Channel, CustomerId?, Lines[], Total, Currency, CompletedAt` | Inventory deducts, Loyalty earns. |

**Payments → `payments.payment-events.v1`**
| Event | Fields | Notes |
|---|---|---|
| `PaymentSucceeded` | `PaymentId, OrderId, Method, AmountDue, AmountCollected, RoundingAdjustment, TipAmount, Currency, PspReference?, CardBrand?, CardLast4?, StaffId?` | `AmountCollected = AmountDue − RoundingAdjustment` (cash rounding, ≥ 0 adjustment only). Tips are separate and never taxed. |
| `PaymentFailed` | `PaymentId, OrderId, Method, Reason (Declined, Timeout, CancelledAtTerminal, Error), Retryable` | |
| `RefundIssued` | `RefundId, PaymentId, OrderId, CustomerId?, Amount, TaxRefunded, Lines[{LineId, Quantity}]?, Reason, Method, IssuedByStaffId` | |
| `ReceiptIssued` | `ReceiptId, OrderId, ReceiptNumber, DeliveredVia (Print, Email, None), CustomerId?` | Never contains an email address. |

**Barista → `barista.ticket-events.v1`**
| Event | Fields |
|---|---|
| `OrderInProgress` | `TicketId, OrderId, StartedByStaffId?, StartedAt` |
| `OrderReady` | `TicketId, OrderId, OrderNumber, Channel, CustomerId?, ReadyAt` |

**Inventory → `inventory.stock-events.v1`**
| Event | Fields |
|---|---|
| `StockLevelLow` | `IngredientId, Name, QuantityOnHand, ReorderThreshold, Unit` |
| `StockDepleted` | `IngredientId, Name, Unit` |
| `StockAdjusted` | `IngredientId, Delta, QuantityOnHand, Unit, Reason (Delivery, Count, Waste, Correction), AdjustedByStaffId?` |

**Loyalty → `loyalty.points-events.v1`** (phase 2)
| Event | Fields |
|---|---|
| `PointsEarned` | `CustomerId, OrderId, Points, Balance` |
| `PointsReversed` | `CustomerId, OrderId, Points, Balance` |
| `RewardRedeemed` | `CustomerId, RedemptionId, RewardId, OrderId, Points, Balance` |

### Code shape
Shared base types live in `CoffeeShop.Messaging.Abstractions` (no dependencies). Each event lives in its producer's `.Contracts` project, e.g. `CoffeeShop.Ordering.Contracts/Events/OrderPlaced.cs`. Shared enums and `OrderLine` live in `CoffeeShop.Ordering.Contracts` (the module that owns orders); other modules reference that project.
```csharp
public abstract record IntegrationEvent { public required Guid StoreId { get; init; } public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow; }

[EventType("coffeeshop.ordering.OrderPlaced.v1", Topic = Topics.OrderEvents)]
public sealed record OrderPlaced(...) : IntegrationEvent;

public static class OrderingTopics { public const string OrderEvents = "ordering.order-events.v1"; } // one class per module's .Contracts
public static class EventTypeRegistry { /* ce_type ↔ CLR type map built by reflection at startup */ }
```

### Contract tests (`tests/Contracts`)
- Export JSON Schema for each event with `JsonSchemaExporter` into `tests/Contracts/schemas/<ce_type>.json` (committed).
- CI test regenerates and compares with the committed schema of `main`: **fail** if a property is removed, renamed, changes type, or a new property is required. Adding optional properties passes and updates the snapshot.
- Round-trip test per event: serialize → deserialize → equal.

## Acceptance criteria
1. Every event in the catalogue exists as a record with XML docs; every topic constant exists.
2. `EventTypeRegistry` resolves every `ce_type` to its CLR type and back; duplicates fail at startup.
3. Committed JSON schemas for every event; the compatibility test fails on a deliberate breaking change (demonstrated in PR).
4. Scaffold events (`PaymentCompleted`, `StockLow`, per-event topics) are removed.
5. Each event lives in its producer's `.Contracts` project; consumers reference only `.Contracts` projects (architecture test, T05). A breaking change requires a new event type or `.v2` topic, never an edit in place.

## Tests
Round-trip and schema compatibility tests in CI.

## Open points
- If D4 = Confluent Cloud and D5 = Protobuf/Avro, replace JSON Schema export with `.proto`/`.avsc` files and Schema Registry `BACKWARD` compatibility; the catalogue stays the same.
