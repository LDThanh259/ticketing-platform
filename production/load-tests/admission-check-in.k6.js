import http from 'k6/http';
import { check, group } from 'k6';
import { Counter, Rate } from 'k6/metrics';

const baseUrl = (__ENV.BASE_URL || '').replace(/\/$/, '');
const showId = __ENV.SHOW_ID || '';
const gateId = __ENV.GATE_ID || '';
const qrToken = __ENV.QR_TOKEN || '';
const tokens = __ENV.TOKEN_FILE ? JSON.parse(open(__ENV.TOKEN_FILE)) : [];
const rateLimited = new Rate('admission_rate_limited');
const unexpected = new Counter('admission_unexpected_responses');

if (!baseUrl || !showId || !gateId || !qrToken || tokens.length < 25) {
  throw new Error('Set BASE_URL, SHOW_ID, GATE_ID, QR_TOKEN, and 25 staff bearer tokens in TOKEN_FILE.');
}

http.setResponseCallback(http.expectedStatuses(200, 409));

export const options = {
  scenarios: {
    admission: {
      executor: 'constant-arrival-rate',
      rate: Number(__ENV.RATE || 50),
      timeUnit: '1s',
      duration: __ENV.DURATION || '30s',
      preAllocatedVUs: 25,
      maxVUs: 25,
    },
  },
  thresholds: {
    http_req_duration: ['p(95)<200'],
    admission_rate_limited: ['rate==0'],
    admission_unexpected_responses: ['count==0'],
    dropped_iterations: ['count==0'],
  },
  summaryTrendStats: ['avg', 'med', 'p(90)', 'p(95)', 'p(99)', 'max'],
};

export default function () {
  const token = tokens[(__VU - 1) % tokens.length];
  const response = http.post(
    `${baseUrl}/api/admission/check-ins`,
    JSON.stringify({ showId, gateId, qrToken }),
    {
      headers: {
        Authorization: `Bearer ${token}`,
        'Content-Type': 'application/json',
        'Idempotency-Key': `k6-admission-${__VU}-${__ITER}-${Date.now()}`,
      },
      timeout: __ENV.REQUEST_TIMEOUT || '5s',
    },
  );

  rateLimited.add(response.status === 429);
  let expected = response.status === 200;
  if (response.status === 409) {
    try {
      expected = response.json('errorCode') === 'TICKET_ALREADY_USED';
    } catch (_) {
      expected = false;
    }
  }
  if (!expected) unexpected.add(1);
  group('admission check-in', () => {
    check(response, {
      'not rate limited': (r) => r.status !== 429,
      'accepted or already used': () => expected,
    });
  });
}
