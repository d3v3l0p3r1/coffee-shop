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

Locally the AppHost sets these (resource `pos`). Azure hosting (container app, custom domain) is not set up yet: no infra change in T20.
