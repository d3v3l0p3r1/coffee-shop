---
tags:
  - type/project
  - layer/web
  - status/final
  - phase/mvp
aliases:
  - Web.Shared
---

# CoffeeShop.Web.Shared

Client pieces every shop PWA needs (T20, reused by the KDS in T21). Razor class library for the browser. References `Catalog.Contracts` and `Ordering.Contracts` for DTOs and enums. Part of [[src/Web/README|Web]].

| Type | Role |
|---|---|
| `ClientOptions`, `DeviceAuthOptions` | runtime settings from the app's static host (`/client-config.json`): API base URL, device sign-in (`Entra` or `Development`), idle lock (default 120 s) |
| `IDeviceTokenProvider` | the device's access token. `DevelopmentDeviceTokenProvider` asks the host's `POST /dev/token` (Development only, [[src/BuildingBlocks/CoffeeShop.Security/README|Security]]); the POS adds an MSAL one for Entra |
| `StaffSession` | the staff member signed in with their PIN: staff token **in memory only**, locked by the Lock button, after `IdleLockSeconds` without a touch, at token expiry, or on a 401 |
| `ApiAuthHandler` | adds `Authorization: Bearer <device token>` and `X-Staff-Token` |
| `CoffeeShopApi` | typed client: bootstrap (with ETag/304), PIN sessions, quote, create, get, list and cancel orders, 86 an item, card payments (readers, start, cancel, get payment; `OrderNotReady` problem type), cash payments and the drawer (current, open, paid in/out, close; `DrawerClosed` problem type), an order's payments, refunds (issue, an order's refunds, pending ones, pay out a pending cash refund), receipts (an order's receipts with the document, print or email one, T26), day close (X report and blockers, close the day, T27), barista tickets (active and recent lists with the server time, start, ready, undo, recall). Errors are `ApiException` with the problem's message, field errors and `UnavailableItems` |
| `ApiModels.cs` | client copies of request and response bodies (the server types are internal to their modules), including the Z report (T27) |
| `ZReportView.razor` | the X or Z report of a day as tables (sales, payments, tips per staff, refunds, drawers, PSP check, net tax due), used by the POS and the back office; `Money` |
| `OrdersHubClient` | `/hubs/orders` with automatic reconnect: `StatusChanged`, `MenuChanged` (the back office changed the menu or store), `Reconnected` |
| `KdsModels.cs` | `KdsTicket`, `KdsTicketLine`, `TicketStatus`, `KdsTicketList` |
| `IKdsFeed`, `KdsHubClient` | `/hubs/kds` for the barista display: `Received(method, ticket)`, `StateChanged` (`Connecting`, `Connected`, `Reconnecting`); retries forever, also after a failed first connect or a close; server timeout 15 s |

The typed client is written by hand for now; generating it from the host's OpenAPI documents (Kiota) is a follow-up once the API settles.
