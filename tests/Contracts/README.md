---
tags:
  - type/tests
  - layer/contracts
aliases:
  - Contract tests
---

# Contract tests

Guard the integration event contracts (plan §7.3, T07). Part of [[tests/README|tests]]. Runs without Docker.

| Item | Role |
|---|---|
| `schemas/<ce_type>.json` | Committed JSON schema per event (21 today). The contract other modules rely on. |
| `CoffeeShop.ContractTests/SchemaTests.cs` | Current schema vs committed one: removing, renaming or retyping a field, a new required field or a removed enum value fails. A compatible change refreshes the file (commit it); a new event writes its file and fails once. Also JSON round-trip and unknown-field tolerance. |
| `CoffeeShop.ContractTests/SchemaCompatibility.cs` | The compatibility rules |
| `CoffeeShop.ContractTests/ContractCatalogTests.cs` | Every catalogue event exists, has XML docs, its topic is in `TopicCatalog`, `ce_type`s are unique |
| `CoffeeShop.ContractTests/PersonalDataTests.cs` | No field of any event, nested types included, is named like personal data (email, phone, names, address, birth date; T36). Allowed on purpose: the store's own address and phone, `OrderPlaced.TicketLabel` |
| `CoffeeShop.ContractTests/Contracts.cs`, `SampleValues.cs` | Finds all events in the `.Contracts` assemblies; builds sample instances |

A breaking change needs a new event type or a `.v2` topic instead. Envelope and base types: [[src/BuildingBlocks/CoffeeShop.Messaging.Abstractions/README|Messaging.Abstractions]].

Test: `dotnet test --project tests/Contracts/CoffeeShop.ContractTests`
