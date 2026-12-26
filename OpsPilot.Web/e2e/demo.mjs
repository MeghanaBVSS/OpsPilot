import { request } from 'playwright-core';
import { execFileSync } from 'node:child_process';
import { setTimeout as delay } from 'node:timers/promises';

const simulator = process.env.OPS_SMOKE_SIMULATOR;
const email = process.env.Security__AdminEmail;
const password = process.env.Security__AdminPassword;
delete process.env.Security__AdminPassword;
if (
  process.env.OPSPILOT_SYNTHETIC !== 'yes' ||
  !/^[a-f0-9]{12,64}$/.test(simulator ?? '') ||
  !email ||
  !password
)
  throw Error('Run deploy/smoke.ps1 -Demo against the isolated smoke project.');

const client = await request.newContext({ baseURL: 'https://127.0.0.1:8443/api/' });
let token;
async function call(path, data, headers = {}) {
  const response = await client.fetch(path, {
    method: data === undefined ? 'GET' : 'POST',
    headers: token ? { Authorization: 'Bearer ' + token } : headers,
    maxRedirects: 0,
    data,
  });
  if (!response.ok()) throw Error(path + ' returned HTTP ' + response.status());
  return response.status() === 204 ? null : response.json();
}
function mode(value) {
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
async function waitFor(read) {
  for (let n = 0; n < 40; n++) {
    const result = await read();
    if (result) return result;
    await delay(1500);
  }
  throw Error('Timed out waiting for monitoring.');
}
async function populate() {
  const ws = await call('workspace');
  if (ws.synthetic !== true || ws.simulatorProbe !== 'http://simulator:17001/health')
    throw Error('Refusing to seed a non-smoke deployment.');
  const services = await call('services');
  const ownerTeam = 'Portfolio demo';
  async function ensureService(name, healthCheckUrl = null) {
    const existing = services.find((s) => s.name === name);
    if (existing) {
      if (
        existing.ownerTeam !== ownerTeam ||
        existing.healthCheckUrl !== healthCheckUrl ||
        !existing.isActive
      )
        throw Error('A demo name is already in use or inactive.');
      return existing;
    }
    return call('services', {
      name,
      ownerTeam,
      healthCheckUrl,
      environment: 'Development',
      serviceType: 'RestApi',
      checkIntervalSeconds: 5,
      timeoutSeconds: 5,
      failureThreshold: 2,
    });
  }
  const payments = await ensureService('Demo Payments', ws.simulatorProbe);
  const checkout = await ensureService('Demo Checkout');
  const store = await ensureService('Demo Store');
  const edges = await call('dependencies');
  for (const [from, to] of [
    [store, checkout],
    [checkout, payments],
  ]) {
    if (!edges.some((e) => e.serviceId === from.id && e.dependsOnServiceId === to.id))
      await call('dependencies', { serviceId: from.id, dependsOnServiceId: to.id, isCritical: true });
  }

  // Reuse the snapshot on subsequent runs, including after the rolling window expires.
  const incidents = async () => (await call('incidents?serviceId=' + payments.id)).items;
  let incident = (await incidents())[0];
  if (!incident) {
    await waitFor(async () => (await call('services/' + payments.id)).status === 'Operational');
    try {
      mode('down');
      incident = await waitFor(async () => (await incidents())[0]);
    } finally {
      mode('healthy');
    }
  }
  const correlationId = 'portfolio-' + incident.id;
  const addLogs = !(await call('logs?correlationId=' + correlationId)).totalCount;
  if (addLogs) {
    const at = Date.parse(
      /Z$|[+-]\d\d:\d\d$/.test(incident.detectedAt) ? incident.detectedAt : incident.detectedAt + 'Z',
    );
    const logs = Array.from({ length: 33 }, (_, i) => ({
      serviceId: payments.id,
      source: 'Demo Checkout',
      correlationId,
      traceId: correlationId,
      level: i < 8 ? 'Information' : i === 32 ? 'Critical' : 'Error',
      message: i < 8 ? 'Synthetic baseline' : 'Synthetic checkout timeout for order ' + (41000 + i),
      loggedAt: new Date(at - (i < 8 ? (i + 1.4) * 900000 : 0)).toISOString(),
    }));
    await call('logs/batch', { logs });
  }
  await waitFor(async () => ['Resolved', 'Closed'].includes((await call('incidents/' + incident.id)).status));
  const path = 'incidents/' + incident.id + '/root-cause/';
  if (addLogs || !(await call(path + 'history')).totalCount) await call(path + 'analyze', {});
  const radius = await call('dependencies/services/' + payments.id + '/blast-radius');
  const rows = (await call('logs?correlationId=' + correlationId)).totalCount;
  const snapshots = (await call(path + 'history')).totalCount;
  const impacts = radius.potentiallyImpactedServices;
  if (
    rows !== 33 ||
    !snapshots ||
    !impacts.some((i) => i.service.id === checkout.id && i.depth === 1) ||
    !impacts.some((i) => i.service.id === store.id && i.depth === 2)
  )
    throw Error('Demo verification failed. Check the smoke project data.');
  console.log('Demo verified. Open Demo Payments to explore the resolved incident.');
  console.log('Checkout depth 1, Store depth 2. Correlated rows:', rows, 'RCA snapshots:', snapshots);
}
try {
  const csrf = await call('auth/csrf');
  token = (await call('auth/login', { email, password }, { 'X-CSRF-Token': csrf.token })).accessToken;
  await populate();
} catch (error) {
  console.error('Demo failed:', error.message.split('\n')[0]);
  process.exitCode = 1;
} finally {
  try {
    if (token) await call('auth/logout', {});
  } finally {
    await client.dispose();
  }
}
