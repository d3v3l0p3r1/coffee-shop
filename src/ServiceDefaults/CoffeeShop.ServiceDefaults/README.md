---
tags:
  - type/project
  - layer/hosting
aliases:
  - ServiceDefaults
---

# CoffeeShop.ServiceDefaults

Cross-cutting defaults for the host, adapted from the Aspire ServiceDefaults template (plan §11). Used by [[src/Host/CoffeeShop.Host/README|CoffeeShop.Host]]; part of [[src/README|src]].

Everything is in `Extensions.cs` (`ServiceDefaultsExtensions`):

| Method | Does |
|---|---|
| `AddServiceDefaults()` | telemetry, health checks, service discovery, HttpClient resilience, problem details |
| `ConfigureOpenTelemetry()` | traces and metrics for ASP.NET Core, HttpClient, Npgsql, runtime and every `CoffeeShop.*` ActivitySource/Meter; OTLP export when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, Azure Monitor when `APPLICATIONINSIGHTS_CONNECTION_STRING` is set |
| `AddDefaultHealthChecks()` | liveness check only; readiness checks (Postgres, Kafka) are added by the host and building blocks |
| `MapDefaultEndpoints()` | `/alive` (liveness) and `/health` (readiness, 503 when any check fails), both anonymous under the host's default-deny policy |

New ActivitySources and Meters are picked up automatically if their name starts with `CoffeeShop.`.
