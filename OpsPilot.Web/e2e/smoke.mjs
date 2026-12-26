import { chromium } from 'playwright-core';
import { randomBytes } from 'node:crypto';
import { mkdirSync } from 'node:fs';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';

const container = process.argv.includes('--container');
const web = container ? 'https://127.0.0.1:8443/' : 'https://localhost:4200/';
const base = container ? web + 'api/' : 'https://localhost:17164/api/';
const simulator = process.env.OPS_SMOKE_SIMULATOR;
if (container && !/^[a-f0-9]{12,64}$/.test(simulator || '')) throw Error('Use deploy/smoke.ps1');
function setSyntheticMode(value) {
  if (!container || !['healthy', 'down'].includes(value)) throw Error('Invalid simulator request');
  execFileSync(
    'docker',
    [
      'exec',
      simulator,
      'curl',
      '-fsS',
      '--max-time',
      '5',
      '-X',
      'POST',
      'http://127.0.0.1:17001/simulation/' + value,
    ],
    { stdio: 'ignore' },
  );
}
const email = process.env.Security__AdminEmail,
  password = process.env.Security__AdminPassword;
if (!email || !password || process.env.OPSPILOT_SYNTHETIC !== 'yes')
  throw Error('Set dedicated demo credentials and OPSPILOT_SYNTHETIC=yes');
delete process.env.Security__AdminPassword;
mkdirSync('artifacts', { recursive: true });
const browser = await chromium.launch({ channel: 'chrome', headless: true });
const ctx = await browser.newContext({ viewport: { width: 1360, height: 880 } });
if (!container) await ctx.grantPermissions(['local-network-access'], { origin: web });
const page = await ctx.newPage();
page.setDefaultTimeout(45000);
page.on('requestfailed', (r) => console.log('failed', new URL(r.url()).pathname, r.failure()?.errorText));
page.on('console', (m) => {
  if (m.type() === 'error' && m.text().includes('CORS')) console.log('CORS error');
});
const tag = randomBytes(4).toString('hex');
let token,
  step,
  failed = false,
  changed = false;
const report = (s) => {
  step = s;
  console.log(s);
};
page.on('pageerror', (e) => console.log('Page error', e.name));
page.on('response', (r) => {
  if (r.status() >= 400) console.log('HTTP', r.status(), new URL(r.url()).pathname);
});
if (!container)
  await page.route(web + '**', async (route) => {
    if (route.request().resourceType() !== 'document') return route.continue();
    const response = await route.fetch();
    await route.fulfill({
      response,
      body: (await response.text()).replace('https://localhost:7014/api', base.slice(0, -1)),
    });
  });
const button = (name) => page.getByRole('button', { name, exact: true }).first().click();
const visible = (text) => page.getByText(text, { exact: false }).first().waitFor();
const shot = async (name) => {
  await page.waitForTimeout(700);
  await page.screenshot({ path: 'artifacts/' + name + '.png' });
};
async function login(user, pw) {
  await page.goto(web + 'login', { timeout: 90000 });
  await page.locator('input[type=email]').fill(user);
  await page.locator('input[type=password]').fill(pw);
  if (container) assert.equal(await page.locator('meta[name=opspilot-api]').getAttribute('content'), '/api');
  const response = page.waitForResponse((r) => r.url() === base + 'auth/login');
  await button('Sign in');
  token = (await (await response).json()).accessToken;
  await visible('Monitored services');
  if (container) {
    await page.locator('.connection[data-state=Connected]').waitFor();
    for (const name of ['__Host-OpsPilot-Refresh', '__Host-OpsPilot-Csrf']) {
      const cookie = (await ctx.cookies(web)).find((c) => c.name === name);
      assert.ok(cookie?.secure && cookie.httpOnly && cookie.sameSite === 'Strict' && cookie.path === '/');
    }
  }
}
async function api(path, data) {
  const r = await ctx.request.fetch(base + path, {
    method: data === undefined ? 'GET' : 'POST',
    headers: { Authorization: 'Bearer ' + token },
    data,
  });
  if (!r.ok()) throw Error('API ' + path + ' ' + r.status());
  return r.status() === 204 ? null : r.json();
}
async function go(path) {
  await page.goto(web + path);
  await page.locator('h1').first().waitFor();
  await page.waitForTimeout(600);
}
async function poll(find) {
  for (let i = 0; i < 25; i++) {
    let row = await find();
    if (row) return row;
    await page.waitForTimeout(1600);
  }
  throw Error('Timed out waiting for monitoring');
}
async function mode(value) {
  if (container) return setSyntheticMode(value);
  await go('chaos');
  await button(value);
  await button('Confirm');
  await poll(async () => (await api('simulation')).mode === value);
}
try {
  report('Administrator login');
  await login(email, password);
  const workspace = await api('workspace');
  if (container) {
    assert.equal(workspace.synthetic, true);
    const negotiate = base + 'hubs/operations/negotiate?negotiateVersion=1';
    assert.equal((await ctx.request.post(negotiate)).status(), 401);
    const rejected = await ctx.request.post(negotiate, {
      headers: { Authorization: 'Bearer ' + token, Origin: 'https://untrusted.invalid' },
    });
    assert.equal(rejected.status(), 403);
    assert.equal(workspace.chaos, false);
    assert.equal(workspace.provider, null);
    assert.equal(workspace.simulatorProbe, 'http://simulator:17001/health');
    const restricted = async (path) => {
      const response = await ctx.request.get(base + path, {
        headers: { Authorization: 'Bearer ' + token },
        maxRedirects: 0,
      });
      assert.equal(response.status(), 404);
    };
    await restricted('simulation');
    await restricted('copilot/conversations?incidentId=00000000-0000-0000-0000-000000000001');
    await mode('healthy');
  } else assert.equal(workspace.chaos, true);
  if (container) {
    report('Restricted AI navigation and deep links');
    assert.equal(
      await page
        .locator('aside a[href="/copilot"], aside a[href="/postmortems"], aside a[href="/handover"]')
        .count(),
      0,
    );
    for (const path of ['copilot', 'postmortems', 'handover']) {
      await go(path + '?incidentId=00000000-0000-0000-0000-000000000001');
      await visible('direct local Development connection');
      assert.equal(await page.getByRole('button', { name: /Send|Generate|New conversation/ }).count(), 0);
    }
  }
  report('Register synthetic services');
  const create = (name, healthCheckUrl) =>
    api('services', {
      name: name + ' ' + tag,
      environment: 'Development',
      ownerTeam: 'Demo',
      serviceType: 'RestApi',
      healthCheckUrl,
      checkIntervalSeconds: 5,
      timeoutSeconds: 5,
      failureThreshold: 1,
    });
  const s = await create(
      'Payment API',
      container ? workspace.simulatorProbe : 'http://localhost:17001/health',
    ),
    child = await create('Checkout', null);
  await api('dependencies', { serviceId: child.id, dependsOnServiceId: s.id, isCritical: true });
  await go('services/' + s.id);
  await visible(s.name);
  await poll(async () => (await api('services/' + s.id)).status === 'Operational');
  report('Simulate failure');
  changed = true;
  if (container) {
    await go('overview');
    await page.locator('.connection[data-state=Connected]').waitFor();
  }
  await mode('down');
  const incident = await poll(async () => (await api('incidents?serviceId=' + s.id)).items[0]);
  assert.equal((await api('services/' + s.id)).status, 'Down');
  if (container)
    await page
      .locator('op-incidents a[href="/incidents/' + incident.id + '"]')
      .first()
      .waitFor();
  await api('logs', {
    serviceId: s.id,
    level: 'Error',
    message: 'Synthetic payment failure ' + tag,
    source: 'Smoke',
    correlationId: tag,
  });
  report('Incident & evidence');
  await go('incidents/' + incident.id);
  await visible('Correlated evidence');
  assert.ok((await api('incidents/' + incident.id + '/correlation')).logs.items.length);
  if (container) {
    report('Displayed ID search and recovery guard');
    const short = 'INC-' + incident.incidentNumber.slice(13, 21).toUpperCase();
    await go('incidents');
    const result = page.waitForResponse((r) => new URL(r.url()).searchParams.get('search') === short);
    await page.getByPlaceholder('Search incidents').fill(short);
    assert.ok((await (await result).json()).items.some((i) => i.id === incident.id));
    await page
      .locator('op-incidents a[href="/incidents/' + incident.id + '"]')
      .first()
      .click();
    await visible('Correlated evidence');
    await page.getByRole('button', { name: 'Assign', exact: true }).waitFor();
    for (const action of ['Acknowledge', 'Investigate']) {
      await button(action);
      await page.locator('textarea[name=answer]').fill('Synthetic investigation');
      await button('Confirm');
    }
    await visible('Resolve requires an Operational health check');
    assert.equal(await page.getByRole('button', { name: 'Resolve', exact: true }).count(), 0);
  }
  await go('logs');
  await visible('Synthetic payment failure ' + tag);
  report('Graph');
  await go('dependencies?serviceId=' + s.id);
  await visible('1 direct');
  await shot('graph');
  report('Root cause analysis');
  await go('rca?incidentId=' + incident.id);
  await button('Run analysis');
  await visible('Suspected causes');
  if (!container) {
    report('Copilot');
    await go('copilot?incidentId=' + incident.id);
    await page.getByLabel('Question', { exact: true }).fill('What happened?');
    await button('Send');
    await visible('Supporting evidence');
  }
  report('Overview');
  await go('overview');
  await visible('Recent incidents');
  await shot('overview');
  await button('Change theme');
  await shot('light');
  await button('Change theme');
  await page.setViewportSize({ width: 390, height: 844 });
  await shot('mobile');
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
  await page.setViewportSize({ width: 1360, height: 880 });
  report('Recovery');
  await mode('healthy');
  changed = false;
  await poll(async () => (await api('incidents/' + incident.id)).status === 'Resolved');
  if (!container) {
    report('Postmortem');
    await go('postmortems?incidentId=' + incident.id);
    await button('Generate postmortem');
    await visible('Requires human review');
    report('Handover');
    await go('handover');
    await button('Generate handover');
    await visible('Supporting evidence');
  }
  if (container) {
    report('Resolved and closed assignment rules');
    await go('incidents/' + incident.id);
    await visible('Correlated evidence');
    const assign = page.getByRole('button', { name: 'Assign', exact: true });
    assert.equal(await assign.count(), 0);
    await button('Close');
    await page.locator('textarea[name=answer]').fill('Synthetic recovery verified');
    await button('Confirm');
    await page.locator('op-header op-badge').filter({ hasText: 'Closed' }).waitFor();
    assert.equal(await assign.count(), 0);
    report('Form validation and missing telemetry');
    const errors = [];
    page.on('response', (r) => {
      if (r.status() === 400) errors.push(new URL(r.url()).pathname);
    });
    await go('users');
    await button('Create user');
    assert.ok(await page.getByRole('button', { name: 'Save user' }).isDisabled());
    await page.locator('input[name=name]').fill('  ');
    await page.locator('input[name=email]').fill('invalid');
    await page.locator('input[name=password]').focus();
    await visible('Enter a valid email address');
    await visible('Enter a display name');
    await button('Cancel');
    await go('anomalies');
    await page.getByLabel('Service', { exact: true }).selectOption(child.id);
    await page.locator('op-badge').filter({ hasText: 'No telemetry' }).first().waitFor();
    await page.locator('input[type=number]').fill('0');
    await visible('whole number');
    await go('logs');
    const dates = page.locator('input[type=datetime-local]');
    await dates.first().fill('2026-12-02T12:00');
    await dates.last().fill('2026-12-01T12:00');
    await visible('Until must be later');
    await go('services/new');
    await page.locator('input[name=name]').fill('Synthetic invalid');
    await page.locator('input[name=url]').fill('invalid address');
    await visible('absolute HTTP');
    assert.ok(await page.getByRole('button', { name: 'Save service' }).isDisabled());
    assert.deepEqual(errors, []);
  }
  report('Additional views');
  await page.setViewportSize({ width: 820, height: 920 });
  await go('patterns');
  await button('View normalized pattern');
  await page.locator('pre').first().waitFor();
  await shot('tablet');
  for (const path of ['anomalies', 'users', 'settings', 'audit', 'services/new']) {
    await go(path);
    assert.equal(await page.locator('[role=alert]').count(), 0);
  }
  await page.setViewportSize({ width: 1360, height: 880 });
  report('Viewer restrictions');
  const viewer = 'viewer-' + tag + '@example.org',
    pw = randomBytes(24).toString('hex') + 'Aa!1';
  await api('users', { email: viewer, password: pw, displayName: 'Synthetic viewer', roles: ['Viewer'] });
  await button('Profile menu');
  await button('Sign out');
  await page.waitForURL('**/login');
  await login(viewer, pw);
  await go('incidents/' + incident.id);
  await visible('Ownership restricted');
  assert.equal(await page.getByText('Unassigned', { exact: false }).count(), 0);
  await go('logs');
  await visible('Access restricted');
  assert.equal(await page.getByText('Chaos Lab').count(), 0);
  report('PASS');
} catch (e) {
  console.error('Failed during', step, e.name);
  failed = true;
  await shot('failed').catch(() => {});
} finally {
  if (changed) {
    try {
      if (container) setSyntheticMode('healthy');
      else await api('simulation/healthy', {});
    } catch {
      console.error('Restore required');
    }
  }
  await browser.close();
  if (failed) process.exitCode = 1;
}
