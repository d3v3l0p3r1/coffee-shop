# T39 · Sales analytics (Event Hubs Capture → Data Lake → Power BI / Fabric)

**Phase:** 6 · **Estimate:** M

## Goal
The owner sees sales, margins and top products in Power BI without any query touching operational databases.

## Plan refs
§1 (analytics), §4.1 owner needs, §4.2 analytics dashboard, §8.3 (Capture to ADLS Gen2, no reporting on operational DBs), §7.2 (long-term history via Capture), §16 (Capture cost).

## Depends on
T11 (storage with HNS), T07 events, MVP data flowing.

## Scope
**In:** enable Capture (Avro) on event hubs; folder layout; transformation to tables; Power BI model and report; access control.
**Out:** ML/forecasting.

## Design
- Capture on `ordering.order-events.v1`, `payments.payment-events.v1`, `barista.ticket-events.v1`, `inventory.stock-events.v1`, `catalog.menu-events.v1` → `capture/{Namespace}/{EventHub}/{PartitionId}/{Year}/{Month}/{Day}/{Hour}/{Minute}/{Second}` Avro, every 5 min or 10 MB. Note: Capture on Standard is billed per TU — check price; alternative is a small consumer that writes Parquet.
- Transform (**design choice: Microsoft Fabric** lakehouse with a notebook/dataflow, or Azure Synapse serverless / a scheduled ACA job writing Parquet if Fabric is too costly): decode Avro body (JSON payload) into tables `fact_order_line`, `fact_payment`, `fact_refund`, `fact_ticket_timing`, `dim_menu_item` (from menu events, SCD2 by version), `dim_date`, `dim_store`.
- Margin: cost per menu item = Σ recipe ingredient quantity × ingredient unit cost (unit cost added to Inventory ingredients in T41; until then margin uses a manual cost table).
- Power BI report: sales by hour/day/week, average ticket, top items, modifiers attach rate, dine-in vs to-go, tax collected, order-to-ready time, payment mix, tips.
- Access: Owner only; row-level security by store for future managers.

## Acceptance criteria
1. Yesterday's sales in Power BI equal the Z report totals.
2. No analytics query hits Postgres.
3. Pipeline runs daily automatically; failures alert.
4. Monthly cost of Capture + transform recorded and accepted by owner.
