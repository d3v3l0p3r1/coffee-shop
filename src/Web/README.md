---
tags:
  - type/folder
  - layer/web
  - phase/mvp
aliases:
  - Web
  - PWAs
---

# Web

The shop's progressive web apps: Blazor WebAssembly, MudBlazor (decided in T20; keep it for KDS and back office). Each app is a static WebAssembly bundle served by a small ASP.NET Core host, and calls the API host ([[src/Host/CoffeeShop.Host/README|CoffeeShop.Host]]) directly over HTTP and SignalR (CORS origins in `Api:AllowedOrigins`). Back to [[src/README|src]].

| Project | Note | Role |
|---|---|---|
| `CoffeeShop.Web.Shared` | [[src/Web/CoffeeShop.Web.Shared/README\|Web.Shared]] | API client, device sign-in, staff session (PIN), orders and KDS hub clients; shared by the POS and the KDS |
| `CoffeeShop.Pos` | [[src/Web/CoffeeShop.Pos/README\|Pos]] | counter POS PWA (T20) |
| `CoffeeShop.Pos.Host` | [[src/Web/CoffeeShop.Pos.Host/README\|Pos.Host]] | static host of the POS: files and `/client-config.json` |
| `CoffeeShop.Admin` | [[src/Web/CoffeeShop.Admin/README\|Admin]] | back office for managers and owners: menu, store and tax, staff, audit log (T22) |
| `CoffeeShop.Admin.Host` | [[src/Web/CoffeeShop.Admin.Host/README\|Admin.Host]] | static host of the back office |

Rules: the apps reference only `.Contracts` projects (for DTOs and enums) and `Web.Shared`, never a module implementation. They never compute prices or tax: the server's quote is what the screen shows. Staff tokens live in memory only.

Run locally: `aspire run` starts the POS and the back office next to the API (resources `pos` and `admin`); `dotnet run --project tools/DevSeed` adds a demo menu and staff ([[tools/DevSeed/README|DevSeed]]).

Tests: [[tests/Web/README|tests/Web]] (bUnit), [[tests/E2E/README|tests/E2E]] (Playwright).
