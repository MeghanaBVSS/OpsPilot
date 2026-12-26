import { chromium } from 'playwright-core';
import assert from 'node:assert/strict';

const email = process.env.Security__AdminEmail,
  password = process.env.Security__AdminPassword;
delete process.env.Security__AdminPassword;
if (!email || !password || !process.argv.includes('--isolated-demo'))
  throw Error('Requires isolated localhost demo and development credentials.');
const web = 'https://localhost:4200',
  api = 'https://localhost:7014/api';
const browser = await chromium.launch({ channel: 'chrome', headless: true });
const context = await browser.newContext();
context.setDefaultTimeout(45000);
const page = await context.newPage(),
  chaos = await context.newPage();
const seen = new Set();
let changed = false,
  token,
  step = 'login';
// Keep a reference only in this test tab to exercise a real transport interruption.
await page.addInitScript(() => {
  const NativeSocket = window.WebSocket;
  window.WebSocket = class extends NativeSocket {
    constructor(...args) {
      super(...args);
      if (new URL(this.url).pathname === '/api/hubs/operations') window.operationsSocket = this;
    }
  };
});
page.on('websocket', (socket) =>
  socket.on('framereceived', ({ payload }) => {
    for (const raw of String(payload).split('\x1e').filter(Boolean)) {
      const frame = JSON.parse(raw);
      if (frame.target === 'Operations') for (const e of frame.arguments[0]) seen.add(e.type);
    }
  }),
);
const button = (tab, name) => tab.getByRole('button', { name, exact: true });
async function mode(value) {
  await button(chaos, value).click();
  const response = chaos.waitForResponse((r) => r.url() === api + '/simulation/' + value);
  await button(chaos, 'Confirm').click();
  assert.ok((await response).ok());
}
try {
  await page.goto(web + '/login');
  assert.equal(await page.locator('meta[name=opspilot-api]').getAttribute('content'), api);
  await page.locator('input[type=email]').fill(email);
  await page.locator('input[type=password]').fill(password);
  const login = page.waitForResponse((r) => r.url() === api + '/auth/login');
  await button(page, 'Sign in').click();
  token = (await (await login).json()).accessToken;
  await page.waitForURL(web + '/overview');
  await page.getByText('Monitored services', { exact: true }).waitFor();
  step = 'hub connection';
  await page.locator('.connection[data-state=Connected]').waitFor();
  await chaos.goto(web + '/chaos');
  await chaos.locator('.connection[data-state=Connected]').waitFor();
  step = 'healthy baseline';
  await chaos
    .getByText(/Payment API/)
    .first()
    .waitFor();
  await chaos
    .locator('button:disabled')
    .filter({ hasText: /^\s*healthy\s*$/i })
    .waitFor();
  await page
    .locator('op-kpi')
    .first()
    .filter({ hasText: /\b0 down/ })
    .waitFor();
  await page.evaluate(() => (window.demoLoaded = true));
  console.log('Trusted HTTPS, two connected tabs and healthy baseline');
  step = 'reconnect';
  const snapshot = page.waitForResponse((r) => r.url() === api + '/incidents/statistics' && r.ok());
  await page.evaluate(() => {
    window.previousSocket = window.operationsSocket;
    window.operationsSocket.close();
  });
  await page.waitForFunction(
    () => window.operationsSocket !== window.previousSocket && window.operationsSocket.readyState === 1,
  );
  await snapshot;
  await page.locator('.connection[data-state=Connected]').waitFor();
  console.log('WebSocket reconnected and dashboard snapshot retrieved');
  step = 'failure';
  changed = true;
  await mode('down');
  await page
    .locator('op-kpi')
    .first()
    .filter({ hasText: /\b[1-9]\d* down/ })
    .waitFor({ timeout: 120000 });
  step = 'incident opened';
  const row = page.locator('op-incidents tr').filter({ hasText: /Open/ }).first();
  await row.locator('a.strong').click();
  await page.locator('op-header op-badge').filter({ hasText: 'Open' }).waitFor();
  await page.locator('op-timeline li').first().waitFor();
  const before = await page.locator('op-timeline li').count();
  step = 'repeat alert';
  await page
    .getByText(/\b(?:[2-9]|\d{2,}) occurrences/)
    .first()
    .waitFor({ timeout: 90000 });
  console.log('Live health, open incident, timeline and increasing alert count');
  step = 'recovery';
  await mode('healthy');
  changed = false;
  await page.locator('op-header op-badge').filter({ hasText: 'Resolved' }).waitFor({ timeout: 120000 });
  await page.locator('op-timeline li').nth(before).waitFor();
  step = 'notifications';
  await button(page, 'Notifications').click();
  await page.locator('a.notice.unread').filter({ hasText: 'Incident resolved' }).first().waitFor();
  await button(page, 'Mark all read').click();
  await page.locator('.counter').waitFor({ state: 'detached' });
  assert.equal(await page.evaluate(() => window.demoLoaded), true);
  for (const type of [
    'HealthCheckCompleted',
    'ServiceHealthChanged',
    'IncidentCreated',
    'IncidentResolved',
    'AlertCreated',
    'AlertOccurrenceUpdated',
    'SimulatorModeChanged',
  ])
    assert.ok(seen.has(type), type);
  console.log('Verified automatic resolution, timeline growth, notifications and no page reload.');
} catch (error) {
  console.error(
    'Failed at',
    step,
    error.name,
    'received',
    Array.from(seen).join(','),
    'state',
    await page
      .locator('.connection')
      .first()
      .getAttribute('data-state', { timeout: 1500 })
      .catch(() => '-'),
  );
  process.exitCode = 1;
} finally {
  if (changed) {
    const ok = await context.request
      .post(api + '/simulation/healthy', { headers: { Authorization: 'Bearer ' + token } })
      .then((r) => r.ok())
      .catch(() => false);
    console.log(ok ? 'Restored simulator' : 'Simulator needs restoration');
  }
  await browser.close();
}
