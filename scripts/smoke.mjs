const baseUrl = (process.env.SMOKE_BASE_URL ?? "http://localhost:8081").replace(/\/$/, "");
const apiUrl = (process.env.SMOKE_API_URL ?? "http://localhost:8080").replace(/\/$/, "");
const releaseId = process.env.SMOKE_RELEASE_ID ?? "local";
const expectedGitSha = process.env.SMOKE_EXPECTED_GIT_SHA;
const timeoutMs = Number(process.env.SMOKE_TIMEOUT_MS ?? 120000);

function assert(condition, message) {
  if (!condition) throw new Error(message);
}

async function fetchWithTimeout(url, options = {}) {
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), 10000);
  try {
    return await fetch(url, { ...options, signal: controller.signal });
  } finally {
    clearTimeout(timer);
  }
}

async function waitForOk(url, label) {
  const deadline = Date.now() + timeoutMs;
  let lastError;
  while (Date.now() < deadline) {
    try {
      const response = await fetchWithTimeout(url);
      if (response.ok) return response;
      lastError = new Error(`${label} returned ${response.status}`);
    } catch (error) {
      lastError = error;
    }
    await new Promise((resolve) => setTimeout(resolve, 1000));
  }
  throw new Error(`${label} was not ready: ${lastError?.message ?? lastError}`);
}

function parseCookieMap(response) {
  const cookies = response.headers.getSetCookie?.() ?? [];
  const map = new Map();
  for (const cookie of cookies) {
    const pair = cookie.split(";", 1)[0];
    const index = pair.indexOf("=");
    if (index >= 0) map.set(pair.slice(0, index).trim(), pair.slice(index + 1).trim());
  }
  return map;
}

async function readJson(response, label) {
  const text = await response.text();
  try {
    return JSON.parse(text);
  } catch {
    throw new Error(`${label} did not return JSON: ${text.slice(0, 200)}`);
  }
}

async function main() {
  console.log(`[smoke] releaseId=${releaseId} base=${baseUrl} api=${apiUrl}`);

  const spa = await waitForOk(`${baseUrl}/`, "SPA");
  const html = await spa.text();
  assert(html.includes("<div id=\"root\"></div>"), "SPA root element is missing");

  const live = await waitForOk(`${apiUrl}/health/live`, "backend live");
  const liveBody = await readJson(live, "backend live");
  assert((liveBody.data?.status ?? liveBody.status) === "live", "backend live returned unexpected payload");

  const versionResponse = await waitForOk(`${apiUrl}/health/version`, "backend version");
  const versionBody = await readJson(versionResponse, "backend version");
  const actualGitSha = (versionBody.data ?? versionBody).gitSha;
  assert(actualGitSha, "backend version is missing gitSha");
  if (expectedGitSha) assert(actualGitSha === expectedGitSha, `backend SHA ${actualGitSha} does not match expected ${expectedGitSha}`);

  const ready = await waitForOk(`${apiUrl}/health/ready`, "backend ready");
  const readyBody = await readJson(ready, "backend ready");
  assert((readyBody.data?.status ?? readyBody.status) === "ready", "backend ready returned unexpected payload");

  const sessionResponse = await fetchWithTimeout(`${baseUrl}/api/v1/session`);
  assert(sessionResponse.ok, `session request failed with ${sessionResponse.status}`);
  const sessionEnvelope = await readJson(sessionResponse, "session");
  const session = sessionEnvelope.data ?? sessionEnvelope;
  assert(session.authenticated === false, "guest session should be unauthenticated");
  assert(session.authStrength === "guest", "guest session authStrength mismatch");
  assert(session.guest?.id, "guest session did not include guest id");
  assert(sessionResponse.headers.get("X-Correlation-ID"), "session response is missing correlation id");

  const cookies = parseCookieMap(sessionResponse);
  const csrf = cookies.get("XSRF-TOKEN");
  assert(csrf, "guest session did not set XSRF-TOKEN cookie");
  const csrfHeader = decodeURIComponent(csrf);

  const writeResponse = await fetchWithTimeout(`${baseUrl}/api/v1/outbox/events`, {
    method: "POST",
    headers: {
      "Content-Type": "application/json",
      "X-XSRF-TOKEN": csrfHeader,
      Cookie: `XSRF-TOKEN=${csrf}`
    },
    body: JSON.stringify({ eventType: "demo.smoke.event", aggregateType: "smoke", aggregateId: "smoke-1", payload: { source: "smoke" } })
  });
  assert(writeResponse.status === 202, `outbox write returned ${writeResponse.status}`);

  const backlogResponse = await fetchWithTimeout(`${baseUrl}/api/v1/outbox/backlog`);
  assert(backlogResponse.ok, `outbox backlog returned ${backlogResponse.status}`);
  const backlogEnvelope = await readJson(backlogResponse, "outbox backlog");
  const backlog = backlogEnvelope.data ?? backlogEnvelope;
  assert(Number.isInteger(backlog.backlog), "outbox backlog is not an integer");

  const unauthorized = await fetchWithTimeout(`${apiUrl}/api/admin/media`);
  assert(unauthorized.status === 401, `unauthorized /api/admin/media returned ${unauthorized.status}`);
  const unauthorizedProblem = await readJson(unauthorized, "unauthorized problem");
  assert(unauthorizedProblem.code === "unauthorized" || unauthorizedProblem.code === 1002, "unauthorized problem code mismatch");

  const logout = await fetchWithTimeout(`${baseUrl}/auth/logout`, {
    method: "POST",
    headers: { "X-XSRF-TOKEN": csrfHeader, Cookie: `XSRF-TOKEN=${csrf}` }
  });
  assert(logout.ok, `logout returned ${logout.status}`);

  console.log("[smoke] PASS");
}

main().catch((error) => {
  console.error("[smoke] FAIL", error);
  process.exit(1);
});

