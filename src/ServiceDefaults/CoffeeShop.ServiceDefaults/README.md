---
tags:
  - type/project
  - layer/hosting
aliases:
  - ServiceDefaults
---

# CoffeeShop.ServiceDefaults

Cross-cutting defaults for the web hosts, adapted from the Aspire ServiceDefaults template (plan §11). Used by [[src/Host/CoffeeShop.Host/README|CoffeeShop.Host]], [[src/Web/CoffeeShop.Pos.Host/README|Pos.Host]] and [[src/Web/CoffeeShop.Admin.Host/README|Admin.Host]]; part of [[src/README|src]].

`Extensions.cs` (`ServiceDefaultsExtensions`) and `SecurityHeaders.cs` (`SecurityHeadersExtensions`, T32):

| Method | Does |
|---|---|
| `AddServiceDefaults()` | telemetry, health checks, service discovery, HttpClient resilience, problem details |
| `ConfigureOpenTelemetry()` | traces and metrics for ASP.NET Core, HttpClient, Npgsql, runtime and every `CoffeeShop.*` ActivitySource/Meter; OTLP export when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, Azure Monitor when `APPLICATIONINSIGHTS_CONNECTION_STRING` is set |
| `AddDefaultHealthChecks()` | liveness check only; readiness checks (Postgres, Kafka) are added by the host and building blocks |
| `AddSecurityHeaders()` | (called by `AddServiceDefaults`) Kestrel sends no `Server` header |
| `UseSecurityHeaders()` | first middleware of every host: `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`, `X-Frame-Options: DENY` and CSP `frame-ancestors 'none'` (unless a response sets its own CSP), a `Permissions-Policy` that turns off camera, microphone, geolocation, payment and USB, and HSTS `max-age=31536000; includeSubDomains`. HSTS is on unless the environment is Development; `SecurityHeaders:Hsts` overrides. It stands in for a WAF (no Front Door at launch, [[docs/go-live/README\|go-live]]) |
| `MapDefaultEndpoints()` | `/alive` (liveness) and `/health` (readiness, 503 when any check fails), both anonymous under the host's default-deny policy |

New ActivitySources and Meters are picked up automatically if their name starts with `CoffeeShop.`.
