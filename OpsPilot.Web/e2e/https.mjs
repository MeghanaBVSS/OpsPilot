import { chromium } from 'playwright-core';
import assert from 'node:assert/strict';

const email = process.env.Security__AdminEmail;
const password = process.env.Security__AdminPassword;
delete process.env.Security__AdminPassword;
if (!email || !password) throw Error('Provide local development login credentials through the environment.');

const container = process.argv.includes('--container');
const web = container ? 'https://127.0.0.1:8443' : 'https://localhost:4200';
const api = container ? web + '/api' : 'https://localhost:7014/api';
const interactive = process.argv.includes('--open-dashboard');
const browser = await chromium.launch({ channel: 'chrome', headless: !interactive });
try {
  const context = await browser.newContext({ viewport: interactive ? null : undefined });
  const page = await context.newPage();
  page.setDefaultTimeout(45000);
  let hub = false;
  page.on('websocket', (socket) => {
    const url = new URL(socket.url());
    if (url.protocol === 'wss:' && url.pathname === '/api/hubs/operations') hub = true;
  });
  const pageResponse = await page.goto(web + '/login');
  assert.equal(pageResponse.status(), 200);
  assert.equal(page.url(), web + '/login');
  assert.equal(
    await page.locator('meta[name=opspilot-api]').getAttribute('content'),
    container ? '/api' : api,
  );
  await page.locator('input[type=email]').fill(email);
  await page.locator('input[type=password]').fill(password);
  console.log('Chrome loaded login over trusted HTTPS.');
  const waitForAuth = (path) => page.waitForResponse((r) => r.url() === api + '/auth/' + path);
  const login = waitForAuth('login');
  const profile = waitForAuth('me');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  assert.equal((await login).status(), 200);
  const user = await (await profile).json();
  assert.ok(
    user.roles.includes('Administrator') && user.isActive && user.email.toLowerCase() === email.toLowerCase(),
  );
  await page.waitForURL(web + '/overview');
  await page.getByText('Monitored services', { exact: true }).waitFor();
  console.log('Verified active administrator at ' + page.url());
  if (container) {
    await page.locator('.connection[data-state=Connected]').waitFor();
    assert.ok(hub);
    console.log('SignalR connected over WSS.');
  }
  const cookies = await context.cookies(api);
  for (const name of ['__Host-OpsPilot-Csrf', '__Host-OpsPilot-Refresh']) {
    const cookie = cookies.find((c) => c.name === name);
    assert.ok(
      cookie &&
        cookie.secure &&
        cookie.httpOnly &&
        cookie.sameSite === 'Strict' &&
        cookie.path === '/' &&
        cookie.domain === new URL(api).hostname,
    );
  }
  console.log('Dashboard and both Secure, HttpOnly, Strict host cookies verified.');
  const refresh = waitForAuth('refresh');
  await page.reload();
  assert.equal((await refresh).status(), 200);
  await page.getByText('Monitored services', { exact: true }).waitFor();
  if (interactive) {
    if (process.argv.includes('--password-form')) {
      await page.goto(web + '/settings');
      const current = page.locator('input[name=currentPassword][type=password]');
      await current.waitFor();
      assert.equal(page.url(), web + '/settings');
      await current.fill(password);
      await page.locator('input[name=newPassword]').focus();
      console.log('Enter your new password in Chrome and submit the form yourself.');
    } else {
      console.log('Overview ready. Close this Chrome window when finished.');
    }
    await page.waitForEvent('close', { timeout: 0 });
  } else {
    await page.getByRole('button', { name: 'Profile menu' }).click();
    const logout = waitForAuth('logout');
    await page.getByRole('button', { name: 'Sign out' }).click();
    assert.equal((await logout).status(), 204);
    await page.waitForURL(web + '/login');
    assert.ok(!(await context.cookies(api)).some((c) => c.name === '__Host-OpsPilot-Refresh'));
    console.log('Refresh after reload and logout verified.');
  }
} finally {
  await browser.close();
}
