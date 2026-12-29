/* Verify the Plex Users page: list, approve, roles, block, remove with confirmation, and failure messages. */
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const webpack = require('webpack');
const { chromium } = require('playwright');

const output = fs.mkdtempSync(path.join(os.tmpdir(), 'chaptarr-plex-users-ui-'));
const artifacts = process.env.CHAPTARR_LAYOUT_ARTIFACTS || output;
fs.mkdirSync(artifacts, { recursive: true });
const config = require('./webpack.config')({ production: true });

config.entry = { fixture: path.join(__dirname, 'plex-users-fixture.js') };
config.output = { ...config.output, path: output, filename: 'fixture.js', publicPath: '/' };
config.optimization = { ...config.optimization, minimize: false, splitChunks: false, runtimeChunk: false };
config.plugins = config.plugins.filter((plugin) => ['DefinePlugin', 'MiniCssExtractPlugin'].includes(plugin.constructor.name));
for (const rule of config.module.rules) {
  if (Array.isArray(rule.use)) {
    rule.use = rule.use.filter((loader) => !String(typeof loader === 'string' ? loader : loader.loader).includes('css-modules-typescript-loader'));
  }
}

function compileFixture() {
  const compiler = webpack(config);
  return new Promise((resolve, reject) => compiler.run((error, stats) => {
    compiler.close(() => {});
    if (error || stats.hasErrors()) {
      reject(error || new Error(stats.toString({ all: false, errors: true })));
    } else {
      resolve();
    }
  }));
}

const strings = JSON.parse(fs.readFileSync(path.resolve(__dirname, '../../src/NzbDrone.Core/Localization/Core/en.json'), 'utf8'));

async function check(browser, width) {
  const page = await browser.newPage({ viewport: { width, height: 800 } });
  const errors = [];
  page.on('pageerror', (error) => errors.push(error.message));
  page.on('console', (message) => {
    if (message.type() === 'error' && !message.text().startsWith('Failed to load resource:')) {
      errors.push(message.text());
    }
  });

  let users = [
    { id: 11, name: 'New Reader', email: 'new@example.org', status: 'pending', role: 'limited', requestedAt: '2026-10-04T00:00:00Z', lastSignIn: null },
    { id: 12, name: 'Known Reader', email: 'known@example.org', status: 'approved', role: 'limited', requestedAt: '2026-10-01T00:00:00Z', lastSignIn: '2026-10-04T00:00:00Z' }
  ];
  let failUpdate = false;
  const updates = [];
  const css = path.join(output, 'Content', fs.readdirSync(path.join(output, 'Content')).find((name) => name.endsWith('.css')));

  await page.route('**/*', async(route) => {
    const request = route.request();
    const pathname = new URL(request.url()).pathname;
    if (pathname.includes('/localization')) {
      return route.fulfill({ json: { Strings: strings } });
    }
    if (pathname === '/api/v1/plexuser') {
      return route.fulfill({ json: { plexLoginEnabled: true, ownerName: 'Owner', serversKnown: true, localAccessUnrestricted: true, users } });
    }
    const match = pathname.match(/^\/api\/v1\/plexuser\/(\d+)(?:\/(approve|block|makeadmin|makelimited))?$/);
    if (match) {
      updates.push(`${request.method()} ${pathname}`);
      if (failUpdate) {
        return route.fulfill({ status: 500, json: { message: 'Synthetic failure' } });
      }
      const id = Number(match[1]);
      if (request.method() === 'DELETE') {
        users = users.filter((user) => user.id !== id);
      } else {
        const change = {
          approve: { status: 'approved' },
          block: { status: 'blocked' },
          makeadmin: { role: 'admin' },
          makelimited: { role: 'limited' }
        }[match[2]];
        users = users.map((user) => (user.id === id ? { ...user, ...change } : user));
      }
      return route.fulfill({ json: {} });
    }
    if (pathname === '/fixture.js') {
      return route.fulfill({ path: path.join(output, 'fixture.js') });
    }
    if (pathname === '/style.css') {
      return route.fulfill({ path: css });
    }
    if (pathname === '/') {
      return route.fulfill({ contentType: 'text/html', body: '<!doctype html><html><head><link rel="stylesheet" href="/style.css"><style>#root{display:flex;height:100vh}</style></head><body><div id="root"></div><div id="portal-root"></div><script>window.Chaptarr={urlBase:"",apiRoot:"/api/v1",apiKey:"key",isProduction:true,instanceName:"Chaptarr"};</script><script src="/fixture.js"></script></body></html>' });
    }
    const asset = path.resolve(output, `.${decodeURIComponent(pathname)}`);
    if (asset.startsWith(`${output}${path.sep}`) && fs.existsSync(asset) && fs.statSync(asset).isFile()) {
      return route.fulfill({ path: asset });
    }
    return route.fulfill({ status: 204, body: '' });
  });

  try {
    await page.goto('http://plex-users.test/');
    const row = (name) => page.locator('tr', { hasText: name });
    const button = (scope, name) => scope.getByRole('button', { name, exact: true });
    await row('New Reader').getByText(strings.PlexUsersPending, { exact: true }).waitFor();
    await page.getByText(strings.PlexUsersFullAccessWarning, { exact: true }).waitFor();
    await page.getByText(strings.PlexUsersLocalAccessWarning, { exact: true }).waitFor();
    assert.equal(await button(row('Known Reader'), strings.PlexUsersApprove).count(), 0, 'An approved user needs no Approve button');
    assert.equal(await button(row('New Reader'), strings.PlexUsersMakeAdmin).count(), 0, 'Only an approved user can become an administrator');
    await page.screenshot({ path: path.join(artifacts, `plex-users-${width}.png`), fullPage: true });

    await button(row('New Reader'), strings.PlexUsersApprove).click();
    await row('New Reader').getByText(strings.PlexUsersApproved, { exact: true }).waitFor();
    await row('New Reader').getByText(strings.PlexUsersLimited, { exact: true }).waitFor();

    await button(row('New Reader'), strings.PlexUsersMakeAdmin).click();
    await row('New Reader').getByText(strings.PlexUsersAdmin, { exact: true }).waitFor();
    await button(row('New Reader'), strings.PlexUsersMakeLimited).click();
    await row('New Reader').getByText(strings.PlexUsersLimited, { exact: true }).waitFor();

    await button(row('New Reader'), strings.PlexUsersBlock).click();
    await row('New Reader').getByText(strings.PlexUsersBlocked, { exact: true }).waitFor();

    failUpdate = true;
    await button(row('New Reader'), strings.PlexUsersApprove).click();
    await page.getByText(strings.PlexUsersUpdateError, { exact: true }).waitFor();
    await row('New Reader').getByText(strings.PlexUsersBlocked, { exact: true }).waitFor();
    failUpdate = false;

    const before = updates.length;
    await button(row('Known Reader'), strings.Remove).click();
    await button(page.locator('#portal-root'), strings.Cancel).click();
    assert.equal(updates.length, before, 'Cancelling must not remove the user');
    await button(row('Known Reader'), strings.Remove).click();
    await button(page.locator('#portal-root'), strings.Remove).click();
    await row('Known Reader').waitFor({ state: 'detached' });

    assert.deepEqual(updates, [
      'POST /api/v1/plexuser/11/approve',
      'POST /api/v1/plexuser/11/makeadmin',
      'POST /api/v1/plexuser/11/makelimited',
      'POST /api/v1/plexuser/11/block',
      'POST /api/v1/plexuser/11/approve',
      'DELETE /api/v1/plexuser/12'
    ]);
    assert.deepEqual(errors, []);
  } catch (error) {
    console.error(await page.locator('body').innerText(), errors);
    throw error;
  } finally {
    await page.close();
  }
}

(async() => {
  let browser = null;
  try {
    await compileFixture();
    browser = await chromium.launch();
    for (const width of [1440, 375]) {
      await check(browser, width);
    }
    console.log('PASS: Plex Users list, approve, roles, block, failed update, cancelled and confirmed removal on desktop and mobile.');
  } finally {
    try {
      if (browser) {
        await browser.close();
      }
    } finally {
      fs.rmSync(output, { recursive: true, force: true });
    }
  }
})().catch((error) => {
  console.error(error);
  process.exitCode = 1;
});
