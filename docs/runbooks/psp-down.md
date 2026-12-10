# Runbook: PSP (Stripe) down or card payments failing

**When:** the alert *Card payment failures above 5% in 10 minutes* (severity 1), cashiers report that the reader declines everything or never answers, or [Stripe status](https://status.stripe.com) shows an incident. Also the alert *A card refund failed or a day closed with PSP differences* (severity 3, last section).

## Symptoms

- Card payments end as `Failed` with reason `Error` or `Timeout`; the POS offers "try again or cash".
- The workbook tile *Payment success rate* drops; `payments.failed` rises with tag `reason`.
- Logs: `Payment … failed: Error`, `The PSP could not be read`, HTTP 502 from `/api/payments/terminal-payments`.

## Checks (5 minutes)

1. Workbook *Coffee shop operations* → *Payment success rate*. Is it every reader or one? One reader: its Wi-Fi, power or pairing (restart it; pair again from the POS settings).
2. [status.stripe.com](https://status.stripe.com) (Terminal and API).
3. Application Insights → Failures → dependency calls to `api.stripe.com`: status codes. 401 means the key: [[docs/runbooks/rotate-psp-key|rotate PSP key]]. 429 means rate limits (should never happen at our volume).
4. Reason `Declined` only: real declines from the bank, not an outage. Nothing to do.
5. The host itself is healthy? `/health` and the availability alert. If not, see [[docs/runbooks/rollback|rollback]] or [[docs/runbooks/internet-down-at-shop|internet down at the shop]].

## Steps

1. **Tell the counter: cash only for now** (NYC requires cash acceptance anyway). Card customers can pay cash or wait.
2. Do not take card numbers on paper and do not key cards in anywhere: no PAN may touch our systems (PCI).
3. If Stripe is down: wait for Stripe. Card payments that the reader approved while our side timed out are settled later from Stripe's webhook or the reconciliation job (`CardPaymentMonitor`); the order then shows as paid. Do not take a second payment for those orders: check the order on the POS first.
4. If our key or webhook secret is wrong (401, signature errors in logs): [[docs/runbooks/rotate-psp-key|rotate PSP key]].
5. If the failures started after a deploy: [[docs/runbooks/rollback|rollback]].

## Afterwards

- The day-close Z report compares our card total with Stripe's charges. Differences show in the PSP section; resolve them before closing the day.
- Note the incident (time, cause, orders affected) in the incident log.

## Refund failed or totals differ (severity 3 alert)

- **A card refund failed** (`payments.refunds_failed`): the refund shows `Failed` with Stripe's reason in the Admin app. Usually the card is closed or the charge was disputed. Give the customer the refund in cash from the drawer (a cash refund on the order) or ask them to contact us, and note it. Never retry the same refund id with another amount.
- **A day closed with PSP differences** (`payments.reconciliation_mismatches`): open the Z report → *Cards against the PSP*. "Not found at the PSP" = a payment we recorded that Stripe did not charge (check the Stripe dashboard by reference). "Charged at the PSP, not in our records" = money taken without an order: find the order (time, amount) or refund it in the Stripe dashboard. "Different amount" = check the tip. If the closed report is wrong, an owner reopens the day, fixes it and closes it again (T27).

## Rollback

Nothing here changes data. If a deploy caused it, roll back the revision.

## Who to call

Owner first, then the on-call developer. Stripe support (Dashboard → Help). See [[docs/runbooks/README#Who to call|contacts]].
