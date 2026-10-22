import http from 'k6/http';
import { check } from 'k6';
import { Counter, Rate, Trend } from 'k6/metrics';

const scenario = (__ENV.SCENARIO || 'ga').toLowerCase();
const vus = Number(__ENV.VUS || 1000);
const baseUrl = (__ENV.BASE_URL || '').replace(/\/$/, '');
const showId = __ENV.SHOW_ID || '';
const itemKind = (__ENV.ITEM_KIND || 'ga').toLowerCase();
const paymentMode = (__ENV.PAYMENT_MODE || 'none').toLowerCase();
const cancelPercent = Number(__ENV.CANCEL_PERCENT || 50);
const origin = __ENV.ORIGIN || '';
const maxPaypalSandboxVus = 5;
const sessionCookies = __ENV.SESSION_FILE
  ? JSON.parse(open(__ENV.SESSION_FILE))
  : (__ENV.SESSION_COOKIE ? [__ENV.SESSION_COOKIE] : []);
const seatIds = __ENV.SEAT_IDS_JSON ? JSON.parse(__ENV.SEAT_IDS_JSON) : [];
const bucketId = __ENV.GA_BUCKET_ID || '';

if (!['ga', 'seats', 'mixed'].includes(scenario)) {
  throw new Error('SCENARIO must be ga, seats, or mixed');
}
if (!Number.isInteger(vus) || vus < 1 || !baseUrl || !showId) {
  throw new Error('Set a positive integer VUS, BASE_URL, and SHOW_ID.');
}
if (!Array.isArray(sessionCookies)
  || sessionCookies.length < vus
  || sessionCookies.slice(0, vus).some(value => typeof value !== 'string' || !value.trim())
  || new Set(sessionCookies.slice(0, vus)).size < vus) {
  throw new Error('Set at least VUS distinct ticketing_session cookie values in SESSION_FILE or SESSION_COOKIE.');
}
if (!['ga', 'seats'].includes(itemKind)) {
  throw new Error('ITEM_KIND must be ga or seats');
}
if (!['none', 'stub', 'paypal-sandbox'].includes(paymentMode)) {
  throw new Error('PAYMENT_MODE must be none, stub, or paypal-sandbox');
}
if (!Number.isFinite(cancelPercent) || cancelPercent < 0 || cancelPercent > 100) {
  throw new Error('CANCEL_PERCENT must be between 0 and 100');
}
if ((scenario === 'ga' || (scenario === 'mixed' && itemKind === 'ga')) && !bucketId) {
  throw new Error('Set GA_BUCKET_ID for GA load.');
}
if ((scenario === 'seats' || (scenario === 'mixed' && itemKind === 'seats')) && seatIds.length === 0) {
  throw new Error('Set SEAT_IDS_JSON for seat load.');
}
if (paymentMode !== 'none' && scenario !== 'mixed') {
  throw new Error('Payment attempts are only available in SCENARIO=mixed');
}
if (paymentMode === 'stub' && __ENV.PAYMENT_STUB_ACK !== 'YES') {
  throw new Error('Stub payment mode requires PAYMENT_STUB_ACK=YES.');
}
if (paymentMode === 'paypal-sandbox'
  && (vus > maxPaypalSandboxVus || __ENV.PAYPAL_SANDBOX_ACK !== 'YES')) {
  throw new Error(`PayPal sandbox mode requires SCENARIO=mixed, VUS<=${maxPaypalSandboxVus}, and PAYPAL_SANDBOX_ACK=YES.`);
}
const maxPaymentAttempts = paymentMode === 'paypal-sandbox' ? maxPaypalSandboxVus : paymentMode === 'stub' ? vus : 0;

const holdSucceeded = new Rate('hold_succeeded');
const quoteSucceeded = new Rate('quote_succeeded');
const orderCreated = new Rate('order_created');
const paymentAttemptSucceeded = new Rate('payment_attempt_succeeded');
const soldOutResponses = new Counter('sold_out_responses');
const rateLimitedResponses = new Counter('rate_limited_responses');
const validationErrors = new Counter('validation_errors');
const upstreamErrors = new Counter('upstream_errors');
const priceChangedResponses = new Counter('price_changed_responses');
const paymentAttemptRequests = new Counter('payment_attempt_requests');
const paymentApprovalOrders = new Counter('payment_approval_orders');
const paypalSandboxApprovalOrders = new Counter('paypal_sandbox_approval_orders');
const stubApprovalOrders = new Counter('stub_approval_orders');
const unexpectedResponses = new Counter('unexpected_responses');
const holdDuration = new Trend('hold_duration', true);
const quoteDuration = new Trend('quote_duration', true);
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
  thresholds: {
    checks: ['rate==1'],
    unexpected_responses: ['count==0'],
    payment_attempt_requests: [`count<=${maxPaymentAttempts}`],
  },
  summaryTrendStats: ['avg', 'med', 'p(90)', 'p(95)', 'p(99)', 'max'],
};

function requestParams(sessionCookie, idempotencyKey, csrfToken) {
  const headers = {
    'Content-Type': 'application/json',
    Cookie: `ticketing_session=${sessionCookie}; XSRF-TOKEN=${csrfToken}`,
  };
  if (origin) headers.Origin = origin;
  if (idempotencyKey) headers['Idempotency-Key'] = idempotencyKey;
  if (csrfToken) headers['X-XSRF-TOKEN'] = decodeURIComponent(csrfToken);
  return { headers, timeout: __ENV.REQUEST_TIMEOUT || '30s' };
}

function getCsrfToken(sessionCookie) {
  const response = http.get(`${baseUrl}/health/live`, {
    headers: { Cookie: `ticketing_session=${sessionCookie}` },
    timeout: __ENV.REQUEST_TIMEOUT || '30s',
  });
  const success = response.status === 200;
  const cookies = response.cookies && response.cookies['XSRF-TOKEN'];
  const csrfToken = cookies && cookies.length ? cookies[0].value : '';
  const accepted = success && Boolean(csrfToken);
  if (!success) recordFailure(response, 'csrf');
  if (!accepted) unexpectedResponses.add(1, { stage: 'csrf' });
  check(response, { 'CSRF bootstrap returns a token cookie': () => accepted });
  return accepted ? csrfToken : null;
}

function responseError(response) {
  try {
    const body = responseJson(response);
    return String(body.errorCode || body.error || body.code || '').toLowerCase();
  } catch (_) {
    return '';
  }
}

function responseJson(response) {
  try {
    return response.json();
  } catch (_) {
    return null;
  }
}

function recordFailure(response, stage) {
  const code = responseError(response);
  if (response.status === 429) {
    rateLimitedResponses.add(1, { stage });
    return 'rate_limited';
  }
  if (response.status === 400 || response.status === 422) {
    validationErrors.add(1, { stage });
    return 'validation';
  }
  if (response.status >= 500) {
    upstreamErrors.add(1, { stage });
    return 'upstream';
  }
  if (response.status === 409 && /(inventory_unavailable|ticket_sold_out|sold_out)/.test(code)) {
    soldOutResponses.add(1, { stage });
    return 'sold_out';
  }
  if (response.status === 409 && /price[_\s-]?changed/.test(code)) {
    priceChangedResponses.add(1, { stage });
    return 'price_changed';
  }
  return null;
}

function followsContract(response, stage, success, allowedErrors = []) {
  const error = success ? null : recordFailure(response, stage);
  const accepted = success || allowedErrors.includes(error);
  if (!accepted) {
    const code = responseError(response);
    const safeCode = /^[a-z0-9_]+$/.test(code) ? ` code=${code}` : '';
    console.error(`Unexpected ${stage} response: HTTP ${response.status}${safeCode}`);
    unexpectedResponses.add(1, { stage });
  }
  check(response, { [`${stage} response follows API contract`]: () => accepted });
  return accepted;
}

function failAssertion(response, stage, name) {
  unexpectedResponses.add(1, { stage });
  check(response, { [name]: () => false });
}

function createHold(sessionCookie, csrfToken, iteration) {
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
    requestParams(sessionCookie, key, csrfToken),
  );
  holdDuration.add(response.timings.duration);

  const success = response.status === 201 || response.status === 200;
  if (!followsContract(response, 'hold', success, ['sold_out', 'rate_limited'])) {
    holdSucceeded.add(false);
    return null;
  }
  if (!success) {
    holdSucceeded.add(false);
    return null;
  }

  const body = responseJson(response);
  const holdId = body && body.holdId;
  if (!holdId) {
    holdSucceeded.add(false);
    failAssertion(response, 'hold', 'successful hold includes holdId');
    return null;
  }
  holdSucceeded.add(true);
  return holdId;
}

function cancelHold(sessionCookie, csrfToken, holdId, iteration) {
  const response = http.del(
    `${baseUrl}/api/booking/holds/${holdId}`,
    null,
    requestParams(sessionCookie, `k6-cancel-${__VU}-${iteration}-${Date.now()}`, csrfToken),
  );
  followsContract(response, 'cancel', response.status === 200, ['rate_limited']);
}

function createOrderAndPaymentAttempt(sessionCookie, csrfToken, holdId, iteration) {
  const quoteResponse = http.get(
    `${baseUrl}/api/booking/holds/${holdId}/quote`,
    { headers: { Cookie: `ticketing_session=${sessionCookie}; XSRF-TOKEN=${csrfToken}` }, timeout: __ENV.REQUEST_TIMEOUT || '30s' },
  );
  quoteDuration.add(quoteResponse.timings.duration);
  const quoteWasReturned = quoteResponse.status === 200;
  if (!followsContract(quoteResponse, 'quote', quoteWasReturned, ['rate_limited'])) {
    quoteSucceeded.add(false);
    return;
  }
  if (!quoteWasReturned) {
    quoteSucceeded.add(false);
    return;
  }

  const quote = responseJson(quoteResponse);
  const quoteValid = quote
    && Number.isFinite(quote.buyerTotalMinor)
    && quote.buyerTotalMinor > 0
    && Number.isInteger(quote.feePolicyVersion)
    && typeof quote.currency === 'string'
    && quote.currency.length > 0
    && (paymentMode === 'none' || quote.currency.toUpperCase() !== 'VND');
  if (!quoteValid) {
    quoteSucceeded.add(false);
    failAssertion(quoteResponse, 'quote', 'quote supplies checkout total, currency, and fee-policy version');
    return;
  }
  quoteSucceeded.add(true);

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
      acceptedTotal: quote.buyerTotalMinor,
      acceptedCurrency: quote.currency,
      acceptedFeePolicyVersion: quote.feePolicyVersion,
    }),
    requestParams(sessionCookie, `k6-order-${__VU}-${iteration}-${Date.now()}`, csrfToken),
  );
  checkoutDuration.add(orderResponse.timings.duration);
  const orderWasCreated = orderResponse.status === 201 || orderResponse.status === 200;
  if (!followsContract(orderResponse, 'order', orderWasCreated, ['price_changed', 'rate_limited'])) {
    orderCreated.add(false);
    return;
  }
  if (!orderWasCreated) {
    orderCreated.add(false);
    return;
  }

  const body = responseJson(orderResponse);
  const orderId = body && body.orderId;
  if (!orderId) {
    orderCreated.add(false);
    failAssertion(orderResponse, 'order', 'successful order includes orderId');
    return;
  }
  orderCreated.add(true);
  if (paymentMode === 'none') return;

  paymentAttemptRequests.add(1, { mode: paymentMode });
  const paymentResponse = http.post(
    `${baseUrl}/api/payments/paypal/attempts`,
    JSON.stringify({ orderId }),
    requestParams(sessionCookie, `k6-paypal-${__VU}-${iteration}-${Date.now()}`, csrfToken),
  );
  paymentAttemptDuration.add(paymentResponse.timings.duration);
  const paymentWasCreated = paymentResponse.status === 201 || paymentResponse.status === 200;
  if (!followsContract(paymentResponse, 'payment_attempt', paymentWasCreated, ['rate_limited'])) {
    paymentAttemptSucceeded.add(false);
    return;
  }
  if (!paymentWasCreated) {
    paymentAttemptSucceeded.add(false);
    return;
  }

  const attempt = responseJson(paymentResponse);
  const approvalCreated = attempt && attempt.provider === 'PayPal' && Boolean(attempt.redirectUrl);
  paymentAttemptSucceeded.add(Boolean(approvalCreated));
  if (!approvalCreated) {
    failAssertion(paymentResponse, 'payment_attempt', 'PayPal attempt returns its approval URL');
    return;
  }
  paymentApprovalOrders.add(1, { mode: paymentMode });
  if (paymentMode === 'paypal-sandbox') paypalSandboxApprovalOrders.add(1);
  if (paymentMode === 'stub') stubApprovalOrders.add(1);
}

export default function () {
  const sessionCookie = sessionCookies[__VU - 1];
  const csrfToken = getCsrfToken(sessionCookie);
  if (!csrfToken) return;

  const holdId = createHold(sessionCookie, csrfToken, __ITER);
  if (!holdId || scenario !== 'mixed') return;

  if (((__VU - 1) % 100) < cancelPercent) {
    cancelHold(sessionCookie, csrfToken, holdId, __ITER);
  } else {
    createOrderAndPaymentAttempt(sessionCookie, csrfToken, holdId, __ITER);
  }
}
