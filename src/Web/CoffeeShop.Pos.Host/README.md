---
tags:
  - type/project
  - layer/web
  - status/final
  - phase/mvp
aliases:
  - Pos.Host
---

# CoffeeShop.Pos.Host

Static host of the [[src/Web/CoffeeShop.Pos/README|POS PWA]] (T20 design choice: an ASP.NET Core minimal host, so every app ships as a container like the API). Serves the WebAssembly files (`MapStaticAssets`, fingerprinted), falls back to `index.html`, and answers `GET /client-config.json` from its configuration, uncached, so one image runs in every environment. Uses ServiceDefaults (`/health`, `/alive`, telemetry). Part of [[src/Web/README|Web]].

| Key | Example | |
|---|---|---|
| `Pos:ApiBaseUrl` | `https://api.example.com/` | the API host; its `Api:AllowedOrigins` must contain this host's origin |
| `Pos:IdleLockSeconds` | `120` | staff sign-out after no touch |
| `Pos:Auth:Mode` | `Entra` / `Development` | `Development` uses the API's `POST /dev/token` (local only) |
| `Pos:Auth:StoreId` | Manhattan id | Development mode: the device's store |
| `Pos:Auth:Authority`, `ClientId`, `Scope` | | Entra mode: the PWA's app registration and the API scope |

Locally the AppHost sets these (resource `pos`). In Azure (T32) it is the container app `ca-coffeeshop-pos` (image `coffeeshop/pos`, `pos.<domain>`), whose settings the Bicep sets from the API's host name and the Entra registration; the Deploy workflow updates its image after the API's traffic switch. Every response carries the shared security headers and HSTS (`UseSecurityHeaders`); `client-config.json` is sent with `Cache-Control: no-store`.
