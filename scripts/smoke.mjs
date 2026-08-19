const baseUrl = (process.env.SMOKE_BASE_URL ?? "http://localhost:8081").replace(/\/$/, "");
const apiUrl = (process.env.SMOKE_API_URL ?? "http://localhost:8080").replace(/\/$/, "");
const releaseId = process.env.SMOKE_RELEASE_ID ?? "local";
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
  assert(liveBody.status === "live", "backend live returned unexpected payload");

  const ready = await waitForOk(`${apiUrl}/health/ready`, "backend ready");
  const readyBody = await readJson(ready, "backend ready");
  assert(readyBody.status === "ready", "backend ready returned unexpected payload");

  const sessionResponse = await fetchWithTimeout(`${baseUrl}/api/v1/session`);
  assert(sessionResponse.ok, `session request failed with ${sessionResponse.status}`);
  const session = await readJson(sessionResponse, "session");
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
    body: JSON.stringify({ eventType: "smoke.event", aggregateType: "smoke", aggregateId: "smoke-1", payload: { source: "smoke" } })
  });
  assert(writeResponse.status === 202, `outbox write returned ${writeResponse.status}`);

  const backlogResponse = await fetchWithTimeout(`${baseUrl}/api/v1/outbox/backlog`);
  assert(backlogResponse.ok, `outbox backlog returned ${backlogResponse.status}`);
  const backlog = await readJson(backlogResponse, "outbox backlog");
  assert(Number.isInteger(backlog.backlog), "outbox backlog is not an integer");

  const unauthorized = await fetchWithTimeout(`${apiUrl}/api/me`);
  assert(unauthorized.status === 401, `unauthorized /api/me returned ${unauthorized.status}`);
  const unauthorizedProblem = await readJson(unauthorized, "unauthorized problem");
  assert(unauthorizedProblem.code === "unauthorized", "unauthorized problem code mismatch");

  const me = await fetchWithTimeout(`${apiUrl}/api/me`, {
    headers: { Authorization: "Bearer smoke-token" }
  });
  assert(me.ok, `bearer /api/me returned ${me.status}`);
  const meBody = await readJson(me, "bearer me");
  assert(meBody.subject === "scaffold-user", "bearer /api/me subject mismatch");

  const organizer = await fetchWithTimeout(`${apiUrl}/api/organizer/ping`, {
    headers: { Authorization: "Bearer smoke-token" }
  });
  assert(organizer.status === 403, `organizer ping returned ${organizer.status}`);
  const organizerProblem = await readJson(organizer, "organizer problem");
  assert(organizerProblem.code === "forbidden", "organizer forbidden problem code mismatch");

  const logout = await fetchWithTimeout(`${baseUrl}/auth/logout`, { method: "POST" });
  assert(logout.ok, `logout returned ${logout.status}`);

  console.log("[smoke] PASS");
}

main().catch((error) => {
  console.error("[smoke] FAIL", error);
  process.exit(1);
});

