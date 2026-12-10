# Runbook: internet down at the shop

**When:** the POS shows "offline" or cannot reach the server, the barista display stops updating, card readers show "no connection". The cloud may be fine (no alert fires); usually it is the shop's line or router. The POS has no offline mode (decision: no offline POS), so the shop falls back to paper.

## Symptoms

- POS: requests fail or spin; new orders cannot be sent; the barista display is frozen.
- Card reader: "no internet" or similar on its screen.
- Other sites also fail on the shop's Wi-Fi.

## Checks (2 minutes)

1. Phone on mobile data: does `https://<app domain>/health` answer 200? If not, the cloud is down too: see the availability alert and [[docs/runbooks/rollback|rollback]]. The steps below still apply at the counter.
2. Router: is the **4G failover** active (router lights / admin page)? If the router switched to 4G, the POS should come back within a minute or two; reload the POS page.
3. Restart the router and the switch once (30 seconds off). Wait 3 minutes.
4. ISP status page or support line.

## Steps: paper mode

If the POS still cannot connect after the checks:

1. **Cash only on paper.** Card readers off (the readers have no offline mode configured with us; do not use any "offline mode" unless Stripe offline payments has been set up and tested).
2. Take the **numbered paper slip pad** and the **printed price list with the tax table** from the drawer under the counter. Each slip: slip number, time (shop clock), items, sizes, for here or to go, total with tax, cash given, change.
3. Call orders out to the barista (or hand over the slip copy).
4. Keep the cash in the drawer as usual. Cash rounding: round the total **down** to the nickel, never up.
5. Customers who cannot pay cash: they may wait, or come back later. Never write down card numbers.

## Afterwards: enter the slips

When the POS works again:

1. A manager signs in on the POS and uses **"Enter a paper slip"** (T24) for each slip, in slip order: the slip's time and number, the items, cash. The order and the cash land on that day and never go to the barista display. Slips can be entered for up to 72 hours.
2. Count the drawer as usual at the end of the day; the expected cash includes the slips.
3. **Keep the paper slips for 3 years** (NY record keeping) in the slips folder, labelled with the date.
4. Note the outage (start, end, number of slips) in the incident log.

## Rollback

Nothing to undo. A slip entered twice: refund the duplicate order in cash (manager) before the day is closed, and note why.

## Who to call

ISP support line, then the owner. See [[docs/runbooks/README#Who to call|contacts]].
