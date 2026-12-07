# T42 · Multi-shop management

**Phase:** 7 Phase 3 (later) · **Estimate:** L (re-estimate when scheduled)

## Goal
Open shop #2 (and up to 5, A1) without a rewrite: per-store menus and prices, cross-store reporting for the owner, and infrastructure sized for more load.

## Plan refs
§4.2 multi-shop (phase 3), A1, §8.4 (`store_id` everywhere from day one), §8.3 (move a busy module's schema to its own database), D7 (revisit HA with shop #2), §14 (add staging before shop #2), §10.1 (tax config per store, other jurisdictions), D14 (revisit tax engine outside NYC).

## Depends on
All MVP and phase 2 tasks; T44 if a module must be extracted.

## Scope
**In:** store creation flow; menu templates (chain menu + store overrides for price/availability); staff assigned to multiple stores; owner cross-store views; Entra `storeId` claim handling for multi-store managers (`X-Store-Id` selection); staging environment; HA decision; capacity review (partitions are fixed on Event Hubs Standard — plan migration to new `.v2` topics or Premium/Confluent if more partitions are needed); tax jurisdiction for a non-NYC store (rates/rules per store already supported; revisit buy vs build).

## Acceptance criteria
1. A second store is created by configuration only; its POS, KDS, reports and tax are isolated (tests with two stores across all modules).
2. Owner sees combined and per-store sales.
3. Staging environment exists and is used for release validation.
4. ADR on HA and on Event Hubs capacity written.
5. Load per module reviewed against the extraction triggers in T44; any module that needs to scale separately is extracted with the T44 playbook.
