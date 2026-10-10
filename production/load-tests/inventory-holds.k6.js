import http from 'k6/http';
import { check } from 'k6';
import { Counter, Rate, Trend } from 'k6/metrics';

const scenario = (__ENV.SCENARIO || 'ga').toLowerCase();
const vus = Number(__ENV.VUS || 1000);
const baseUrl = (__ENV.BASE_URL || '').replace(/\/$/, '');
const showId = __ENV.SHOW_ID || '';
const itemKind = (__ENV.ITEM_KIND || 'ga').toLowerCase();
const tokens = __ENV.TOKEN_FILE
  ? JSON.parse(open(__ENV.TOKEN_FILE))
  : (__ENV.AUTH_TOKEN ? [__ENV.AUTH_TOKEN] : []);
const seatIds = __ENV.SEAT_IDS_JSON ? JSON.parse(__ENV.SEAT_IDS_JSON) : [];
const bucketId = __ENV.GA_BUCKET_ID || '';

if (!['ga', 'seats', 'mixed'].includes(scenario)) {
  throw new Error('SCENARIO must be ga, seats, or mixed');
}
if (!baseUrl || !showId || tokens.length < vus) {
  throw new Error('Set BASE_URL, SHOW_ID, and at least VUS distinct tokens in TOKEN_FILE or AUTH_TOKEN.');
}
if ((scenario === 'ga' || (scenario === 'mixed' && itemKind === 'ga')) && !bucketId) {
  throw new Error('Set GA_BUCKET_ID for GA load.');
}
if ((scenario === 'seats' || (scenario === 'mixed' && itemKind === 'seats')) && seatIds.length === 0) {
  throw new Error('Set SEAT_IDS_JSON for seat load.');
}

const holdSucceeded = new Rate('hold_succeeded');
const holdUnavailable = new Counter('hold_inventory_unavailable');
const unexpectedResponses = new Counter('unexpected_responses');
const holdDuration = new Trend('hold_duration', true);
const checkoutDuration = new Trend('checkout_duration', true);
const paymentAttemptDuration = new Trend('payment_attempt_duration', true);

export const options = {
  scenarios: {
    inventory_competition: {
      executor: 'per-vu-iterations',
      vus,
      iterations: 1,
      maxDuration: __ENV.MAX_DURATION || '10m',
    },
  },
  summaryTrendStats: ['avg', 'med', 'p(90)', 'p(95)', 'p(99)', 'max'],
};

function requestParams(token, idempotencyKey) {
  return {
    headers: {
      Authorization: `Bearer ${token}`,
      'Content-Type': 'application/json',
      'Idempotency-Key': idempotencyKey,
    },
    timeout: __ENV.REQUEST_TIMEOUT || '30s',
  };
}

function createHold(token, iteration) {
  const key = `k6-${scenario}-${__VU}-${iteration}-${Date.now()}`;
  let payload;
  if (scenario === 'ga' || itemKind === 'ga') {
    payload = { showId, seats: [], gaItems: [{ bucketId, quantity: 1 }] };
  } else {
    const seatId = seatIds[(__VU - 1) % seatIds.length];
    payload = { showId, seats: [{ inventoryUnitId: seatId }], gaItems: [] };
  }

  const response = http.post(
    `${baseUrl}/api/booking/holds`,
    JSON.stringify(payload),
    requestParams(token, key),
  );
  holdDuration.add(response.timings.duration);

  const success = response.status === 201 || response.status === 200;
  const unavailable = response.status === 409 && /inventory_unavailable/i.test(response.body || '');
  holdSucceeded.add(success);
  if (unavailable) holdUnavailable.add(1);
  if (!success && !unavailable) unexpectedResponses.add(1);
  check(response, { 'hold created or inventory was unavailable': () => success || unavailable });

  if (!success) return null;
  try {
    return response.json('holdId');
  } catch (_) {
    unexpectedResponses.add(1);
    return null;
  }
}

function cancelHold(token, holdId, iteration) {
  const response = http.del(
    `${baseUrl}/api/booking/holds/${holdId}`,
    null,
    requestParams(token, `k6-cancel-${__VU}-${iteration}-${Date.now()}`),
  );
  check(response, { 'hold cancellation accepted': (r) => r.status === 200 });
  if (response.status !== 200) unexpectedResponses.add(1);
}

function createOrderAndPaymentAttempt(token, holdId, iteration) {
  const orderResponse = http.post(
    `${baseUrl}/api/booking/orders`,
    JSON.stringify({
      holdId,
      buyer: {
        fullName: __ENV.BUYER_NAME || 'Load Test',
        email: __ENV.BUYER_EMAIL || `load-${__VU}@example.test`,
        phone: __ENV.BUYER_PHONE || '0900000000',
      },
      termsAccepted: true,
      termsVersion: __ENV.TERMS_VERSION || 'load-test-v1',
      acceptedTotal: Number(__ENV.ACCEPTED_TOTAL_MINOR || 0),
      acceptedCurrency: __ENV.CURRENCY || 'VND',
    }),
    requestParams(token, `k6-order-${__VU}-${iteration}-${Date.now()}`),
  );
  checkoutDuration.add(orderResponse.timings.duration);
  const orderCreated = orderResponse.status === 201 || orderResponse.status === 200;
  check(orderResponse, { 'order created': () => orderCreated });
  if (!orderCreated) {
    unexpectedResponses.add(1);
    return;
  }

  const orderId = orderResponse.json('orderId');
  const paymentResponse = http.post(
    `${baseUrl}/api/payments/attempts`,
    JSON.stringify({ orderId }),
    requestParams(token, `k6-payment-${__VU}-${iteration}-${Date.now()}`),
  );
  paymentAttemptDuration.add(paymentResponse.timings.duration);
  check(paymentResponse, { 'payment attempt created': (r) => r.status === 201 || r.status === 200 });
  if (paymentResponse.status !== 201 && paymentResponse.status !== 200) unexpectedResponses.add(1);
}

export default function () {
  const token = tokens[__VU - 1];
  const holdId = createHold(token, __ITER);
  if (!holdId || scenario !== 'mixed') return;

  const cancelPercent = Number(__ENV.CANCEL_PERCENT || 50);
  if ((__VU % 100) < cancelPercent) {
    cancelHold(token, holdId, __ITER);
  } else {
    createOrderAndPaymentAttempt(token, holdId, __ITER);
  }
}
