---
tags:
  - type/project
  - layer/web
  - status/final
  - phase/mvp
aliases:
  - Admin.Host
---

# CoffeeShop.Admin.Host

Static host of the [[src/Web/CoffeeShop.Admin/README|back office]], the same pattern as [[src/Web/CoffeeShop.Pos.Host/README|Pos.Host]]: serves the WebAssembly files (`MapStaticAssets`), falls back to `index.html`, answers `GET /client-config.json` from its configuration (uncached), and sends the shared security headers (`UseSecurityHeaders`: no framing, HSTS). Uses ServiceDefaults. Part of [[src/Web/README|Web]].

| Key | Example | |
|---|---|---|
| `Admin:ApiBaseUrl` | `https://api.example.com/` | the API host; its `Api:AllowedOrigins` must contain this host's origin |
| `Admin:Auth:Mode` | `Entra` / `Development` | `Development` shows role buttons and uses the API's `POST /dev/token` (local only) |
| `Admin:Auth:StoreId` | Manhattan id | Development mode: the user's store |
| `Admin:Auth:Authority`, `ClientId`, `Scope` | | Entra mode: the app registration and the API scope |

Locally the AppHost sets these (resource `admin`, port 5127). In Azure (T32) it is the container app `ca-coffeeshop-admin` (image `coffeeshop/admin`, `admin.<domain>`), configured and deployed like [[src/Web/CoffeeShop.Pos.Host/README|Pos.Host]]. `client-config.json` is sent with `Cache-Control: no-store`.
