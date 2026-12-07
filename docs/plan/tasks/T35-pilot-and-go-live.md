# T35 · Pilot, staff training and go-live

**Phase:** 5 (weeks 15–16) · **Estimate:** 2 weeks calendar, whole team

## Goal
The shop sells through the system for one full week of soft opening without data loss, staff are trained, and every go-live blocker is closed.

## Plan refs
§15 phase 5 (exit: one full week of real sales without data loss), §13 pilot, §10.1 (Certificate of Authority before first sale), R2b, R3.

## Depends on
All MVP tasks T01–T34; T02 B1 (certificate) is **blocking**.

## Scope
**In:** go-live checklist, hardware setup, staff training, soft opening, daily reconciliation, fix list, go/no-go.
**Out:** phase 2 features.

## Design

### Go-live checklist
- [ ] NY Certificate of Authority received and number in store settings (T17).
- [ ] Accountant sign-off on tax rules (T17) and on a sample tax report (T28).
- [ ] PSP live keys in Prod Key Vault; live terminals registered (T23); a $1 live card sale and refund done.
- [ ] Printers, cash drawer, tablets, KDS screens installed on staff VLAN; 4G failover tested.
- [ ] Final menu and prices entered (T22); recipes optional until inventory (T29, phase 2).
- [ ] Paper cash fallback kit at the counter: numbered slip pad, printed price list with tax table, pen; staff drilled once.
- [ ] Staff accounts and PINs created; device accounts signed in.
- [ ] Security checklist (T32), load test (T33), restore test (T34) done.
- [ ] Alerts route to the on-call phone; on-call rota for opening hours of the first 2 weeks.
- [ ] Runbooks printed at the counter: internet down (paper cash fallback), PSP down, cash only.

### Training (2 sessions of 1 hour + practice in a "training store")
Before the data reset (T11), use the Azure environment with the Fake PSP for training; after go-live use a `TRAINING` store with the Fake PSP enabled only for that store. Topics: PIN switch, for-here/to-go and why (tax), modifiers, card and cash, rounding, tips, refunds (manager), 86 an item, paper cash fallback drill and later entry, day close.

### Soft opening week
- Daily: Z report vs PSP vs counted cash; any variance investigated the same day.
- Daily: DLQ empty, no "needs attention" offline commands, consumer lag normal.
- Fix list triaged daily (P1 fix within 24 h).
- End of week: go/no-go with the owner.

## Acceptance criteria
1. Seven consecutive trading days with: every order paid → completed or cancelled/refunded correctly, Z reports reconciled with PSP and cash, zero lost or duplicated orders/payments.
2. All checklist items ticked with evidence.
3. Staff can perform the core flows without help (observed).
4. Owner signs the go-live decision.
