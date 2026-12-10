// T33 load test: the counter at 3x the expected peak (plan A2). Run with k6 from a laptop against an environment,
// outside opening hours, never during service. See README.md in this folder for the setup, tokens and pass criteria.
//
//   k6 run -e BASE_URL=https://api.example.test -e STORE_ID=... -e STAFF_ID=... -e STAFF_PIN=... \
//          -e DEVICE_TOKEN=... -e KDS_TOKEN=... tests/Load/counter-peak.js
//   k6 run -e BASE_URL=http://localhost:5000 -e DEV_TOKENS=1 -e STAFF_ID=... -e STAFF_PIN=... tests/Load/counter-peak.js   (local, Aspire)
//
// Profile: 300 orders/hour for 15 minutes, then a 5-minute burst at 600/hour; 60 % card, 40 % cash; 1.8 items per
// order on average; 30 % of lines with a modifier. Every POS reads the menu every 30 s; KDS displays stay connected to
// the hub. Card payments run on the fake reader (the environment's PSP before go-live), so the reader's magic totals
// (.13 declined, .14 no answer, .18 tip) are paid in cash instead.
import http from 'k6/http';
import ws from 'k6/ws';
import { check, fail, sleep } from 'k6';
import { Counter, Trend } from 'k6/metrics';

const BASE = (__ENV.BASE_URL || 'http://localhost:5000').replace(/\/$/, '');
const SCALE = Number(__ENV.SCALE || 1); // 0.1 for a quick smoke run
const POS_COUNT = Number(__ENV.POS_COUNT || 2);
const KDS_COUNT = Number(__ENV.KDS_COUNT || 2);
const PEAK = 300 * SCALE; // orders per hour
const BURST = 600 * SCALE;
const PEAK_MINUTES = Number(__ENV.PEAK_MINUTES || 15);
const BURST_MINUTES = Number(__ENV.BURST_MINUTES || 5);
const TOTAL = `${PEAK_MINUTES + BURST_MINUTES}m`;

const paymentToKds = new Trend('payment_to_kds', true);
const orderToPaid = new Trend('order_to_paid', true);
const cashFallback = new Counter('card_magic_total_paid_in_cash');
const kdsMessages = new Counter('kds_hub_messages');

export const options = {
  scenarios: {
    counter: {
      executor: 'ramping-arrival-rate',
      exec: 'counter',
      timeUnit: '1h',
      startRate: PEAK,
      preAllocatedVUs: 10,
      maxVUs: 40,
      stages: [
        { target: PEAK, duration: `${PEAK_MINUTES}m` },
        { target: BURST, duration: '10s' },
        { target: BURST, duration: `${BURST_MINUTES}m` },
      ],
    },
    menu: { executor: 'constant-vus', exec: 'menu', vus: POS_COUNT, duration: TOTAL },
    kds: { executor: 'constant-vus', exec: 'kds', vus: KDS_COUNT, duration: TOTAL },
  },
  thresholds: {
    'http_req_duration{name:POST /orders}': ['p(95)<300'],
    payment_to_kds: ['p(95)<2000'],
    http_req_failed: ['rate==0'], // the 409s of a payment started before its order reached Payments are expected
    checks: ['rate==1'],
  },
  summaryTrendStats: ['avg', 'med', 'p(90)', 'p(95)', 'p(99)', 'max'],
};

function json(res) {
  try {
    return res.json();
  } catch (_) {
    return null;
  }
}

function devToken(roles, objectId) {
  const res = http.post(`${BASE}/dev/token`, JSON.stringify({ roles, storeId: __ENV.STORE_ID || '019b0000-0000-7000-8000-000000000001', objectId }), {
    headers: { 'Content-Type': 'application/json' },
  });
  if (res.status !== 200) fail(`dev token: ${res.status} ${res.body}`);
  return res.json('accessToken');
}

// Runs once: the register's tokens, its drawer, its card reader and the menu (what the POS loads at sign-in).
export function setup() {
  const deviceId = __ENV.DEVICE_ID || crypto.randomUUID();
  const deviceToken = __ENV.DEV_TOKENS ? devToken(['PosDevice'], deviceId) : __ENV.DEVICE_TOKEN;
  const kdsToken = __ENV.DEV_TOKENS ? devToken(['KdsDevice'], crypto.randomUUID()) : __ENV.KDS_TOKEN;
  if (!deviceToken || !kdsToken || !__ENV.STAFF_ID || !__ENV.STAFF_PIN) fail('DEVICE_TOKEN, KDS_TOKEN (or DEV_TOKENS=1), STAFF_ID and STAFF_PIN are required.');

  const auth = { Authorization: `Bearer ${deviceToken}`, 'Content-Type': 'application/json' };
  const pin = http.post(`${BASE}/api/catalog/staff/pin-sessions`, JSON.stringify({ staffId: __ENV.STAFF_ID, pin: __ENV.STAFF_PIN }), { headers: auth });
  if (pin.status !== 200) fail(`PIN sign-in: ${pin.status} ${pin.body}`);
  const pos = { ...auth, 'X-Staff-Token': pin.json('staffToken') };

  const drawer = http.get(`${BASE}/api/payments/drawer-sessions/current`, { headers: pos, responseCallback: http.expectedStatuses(200, 404) });
  if (drawer.status === 404) {
    const opened = http.post(`${BASE}/api/payments/drawer-sessions`, JSON.stringify({ id: crypto.randomUUID(), openingFloat: 100 }), { headers: pos });
    if (opened.status !== 201) fail(`open drawer: ${opened.status} ${opened.body}`);
  }

  const readers = json(http.get(`${BASE}/api/payments/terminals`, { headers: pos })) || [];
  const reader = readers.find((r) => r.isActive);
  if (!reader) fail('No active card reader on this store: register one (Settings > Readers, or POST /api/payments/terminals).');

  const menu = json(http.get(`${BASE}/api/catalog/menu`, { headers: pos }));
  const groups = Object.fromEntries((menu.modifierGroups || []).map((g) => [g.id, g]));
  const items = menu.categories
    .flatMap((c) => c.items)
    .filter((i) => i.isAvailable && !i.isCombo && i.sizes.length > 0)
    .map((i) => ({
      id: i.id,
      sizes: i.sizes.map((s) => s.sizeCode),
      groups: i.modifierGroupIds.map((g) => groups[g]).filter((g) => g && g.options.some((o) => o.isAvailable)),
    }));
  if (items.length === 0) fail('The menu has no orderable items.');
  return { pos, kdsToken, terminalId: reader.id, items };
}

function pick(list) {
  return list[Math.floor(Math.random() * list.length)];
}

// 1.8 items per order on average: 1 (40 %), 2 (40 %), 3 (20 %); 30 % of lines with a modifier.
function lines(items) {
  const r = Math.random();
  const count = r < 0.4 ? 1 : r < 0.8 ? 2 : 3;
  return Array.from({ length: count }, () => {
    const item = pick(items);
    const modifiers = item.groups
      .filter((g) => g.minSelect > 0 || Math.random() < 0.3)
      .map((g) => ({ optionId: g.options.find((o) => o.isAvailable).id, quantity: 1 }));
    return { lineId: crypto.randomUUID(), menuItemId: item.id, sizeCode: pick(item.sizes), quantity: 1, modifiers };
  });
}

function until(probe, timeoutSeconds, intervalSeconds) {
  const deadline = Date.now() + timeoutSeconds * 1000;
  while (Date.now() < deadline) {
    const value = probe();
    if (value) return value;
    sleep(intervalSeconds);
  }
  return null;
}

export function counter(data) {
  const headers = data.pos;
  const orderId = crypto.randomUUID();
  const created = http.post(`${BASE}/api/ordering/orders`, JSON.stringify({ orderId, consumptionMode: Math.random() < 0.5 ? 'ToGo' : 'DineIn', lines: lines(data.items) }), {
    headers,
    tags: { name: 'POST /orders' },
  });
  if (!check(created, { 'order created': (r) => r.status === 201 })) return;
  const start = Date.now();
  const total = created.json('total');
  const cents = Math.round(total * 100) % 100;
  const card = Math.random() < 0.6;
  const magic = cents === 13 || cents === 14 || cents === 18;
  if (card && magic) cashFallback.add(1);

  let paidAt;
  if (card && !magic) {
    const paymentId = crypto.randomUUID();
    const started = until(() => {
      const res = http.post(`${BASE}/api/payments/terminal-payments`, JSON.stringify({ paymentId, orderId, terminalId: data.terminalId }), {
        headers,
        tags: { name: 'POST /terminal-payments' },
        responseCallback: http.expectedStatuses(202, 409),
      });
      return res.status === 202 ? res : null; // 409 until OrderCreated reaches Payments over Kafka
    }, 10, 0.2);
    if (!check(started, { 'card payment started': (r) => r !== null })) return;
    const payment = until(() => {
      const p = json(http.get(`${BASE}/api/payments/payments/${paymentId}`, { headers, tags: { name: 'GET /payments/{id}' } }));
      return p && (p.status === 'Succeeded' || p.status === 'Failed') ? p : null;
    }, 20, 0.25);
    if (!check(payment, { 'card paid': (p) => p !== null && p.status === 'Succeeded' })) return;
    paidAt = Date.now();
  } else {
    const due = Math.floor(total * 20) / 20;
    const tendered = Math.ceil(due / 5) * 5 || 5;
    const paid = until(() => {
      const res = http.post(`${BASE}/api/payments/cash-payments`, JSON.stringify({ paymentId: crypto.randomUUID(), orderId, amountTendered: tendered }), {
        headers,
        tags: { name: 'POST /cash-payments' },
        responseCallback: http.expectedStatuses(201, 409),
      });
      return res.status === 201 ? res : null;
    }, 10, 0.2);
    if (!check(paid, { 'cash paid': (r) => r !== null })) return;
    paidAt = Date.now();
  }
  orderToPaid.add(paidAt - start);

  // Payment to KDS: the paid order's ticket on the barista display (polled here; the display itself gets it over the hub).
  const kds = { Authorization: `Bearer ${data.kdsToken}` };
  const ticket = until(() => {
    const tickets = json(http.get(`${BASE}/api/barista/tickets`, { headers: kds, tags: { name: 'GET /tickets' } })) || [];
    return tickets.find((t) => t.orderId === orderId);
  }, 10, 0.1);
  if (check(ticket, { 'ticket on the KDS': (t) => !!t })) paymentToKds.add(Date.now() - paidAt);
}

// A POS reloading the menu every 30 s, as the app does.
export function menu(data) {
  const res = http.get(`${BASE}/api/catalog/menu`, { headers: data.pos, tags: { name: 'GET /menu' } });
  check(res, { 'menu read': (r) => r.status === 200 });
  sleep(30);
}

// A barista display connected to the hub (SignalR JSON protocol over WebSockets), for the whole test.
export function kds(data) {
  const url = `${BASE.replace(/^http/, 'ws')}/hubs/kds?access_token=${encodeURIComponent(data.kdsToken)}`;
  const res = ws.connect(url, null, (socket) => {
    socket.on('open', () => socket.send('{"protocol":"json","version":1}\x1e'));
    socket.on('message', (raw) => {
      for (const frame of raw.split('\x1e').filter((f) => f.length > 0)) {
        if (JSON.parse(frame).type === 1) kdsMessages.add(1);
      }
    });
    socket.setInterval(() => socket.send('{"type":6}\x1e'), 15000);
    socket.setTimeout(() => socket.close(), (PEAK_MINUTES + BURST_MINUTES) * 60 * 1000);
  });
  check(res, { 'KDS hub connected': (r) => r && r.status === 101 });
}
