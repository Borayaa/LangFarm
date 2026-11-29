import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {
  resolvePort,
  collectWorkspaceSummary,
  escapeHtml,
  renderHtml,
  renderBadgeContent,
  STUDIO_LOGOS,
  handleRequest,
  createAppServer,
  startServer,
} from '../../server.mjs';

function makeMockRes() {
  const res = {
    statusCode: 0,
    headers: {},
    body: undefined,
    writeHead(code, headers) {
      this.statusCode = code;
      this.headers = headers;
    },
    end(payload) {
      this.body = payload;
    },
  };
  return res;
}

test('resolvePort handles explicit and default port values', () => {
  assert.equal(resolvePort('4321'), 4321);
  assert.equal(resolvePort(null), 3000);
  assert.equal(resolvePort(''), 3000);
  assert.equal(resolvePort(), Number(process.env.PORT || 3000));
});

test('escapeHtml escapes all five HTML-sensitive characters', () => {
  assert.equal(
    escapeHtml(`<script>alert("x" & 'y')</script>`),
    '&lt;script&gt;alert(&quot;x&quot; &amp; &#39;y&#39;)&lt;/script&gt;'
  );
  assert.equal(escapeHtml(12345), '12345');
  assert.equal(escapeHtml(''), '');
});

test('collectWorkspaceSummary inspects real repo and synthetic empty/nested dirs', () => {
  const real = collectWorkspaceSummary();
  assert.ok(real.pluginCsFiles > 10);
  assert.ok(real.compilerCsFiles > 10);
  assert.ok(real.languages.includes('java'));
  assert.ok(real.languages.includes('r'));
  assert.ok(real.languages.includes('sql'));
  assert.ok(!real.languages.includes('extensions'));
  assert.equal(real.modVersion, '0.2.1');
  assert.equal(real.vscodeExtensions.length, 14);
  assert.ok(real.vscodeExtensions.includes('REditorSupport.r-syntax'));
  assert.ok(real.tidyversePackages.includes('languageserver'));
  assert.equal(real.sqliteTables.length, 19);
  assert.equal(real.nativeButtons.length, 5);
  assert.equal(real.nativeButtons[0].logo, 'vscode');
  assert.equal(real.nativeButtons[1].logo, 'rstudio');
  assert.equal(real.nativeButtons[2].logo, 'beekeeper');
  assert.equal(real.hasSetupPs1, true);
  assert.equal(real.hasOfflineExePs1, true);
  assert.equal(real.hasBuildExeSh, true);
  assert.equal(real.hasPackageSh, true);

  // Synthetic empty dir exercises missing-directory branches
  const emptyDir = fs.mkdtempSync(path.join(os.tmpdir(), 'jf-empty-'));
  try {
    const empty = collectWorkspaceSummary(emptyDir);
    assert.equal(empty.pluginCsFiles, 0);
    assert.equal(empty.compilerCsFiles, 0);
    assert.deepEqual(empty.languages, []);
    assert.equal(empty.hasSetupPs1, false);
    assert.equal(empty.hasOfflineExePs1, false);
    assert.equal(empty.hasBuildExeSh, false);
    assert.equal(empty.hasPackageSh, false);
  } finally {
    fs.rmSync(emptyDir, { recursive: true, force: true });
  }

  // Synthetic nested dir exercises recursive .cs counting, non-.cs ignore, and extensions exclusion
  const synDir = fs.mkdtempSync(path.join(os.tmpdir(), 'jf-syn-'));
  try {
    fs.mkdirSync(path.join(synDir, 'src', 'JavaFarmer.Plugin', 'Sub'), { recursive: true });
    fs.writeFileSync(path.join(synDir, 'src', 'JavaFarmer.Plugin', 'A.cs'), '');
    fs.writeFileSync(path.join(synDir, 'src', 'JavaFarmer.Plugin', 'Sub', 'B.cs'), '');
    fs.writeFileSync(path.join(synDir, 'src', 'JavaFarmer.Plugin', 'README.md'), '');
    fs.mkdirSync(path.join(synDir, 'content', 'java'), { recursive: true });
    fs.mkdirSync(path.join(synDir, 'content', 'extensions'), { recursive: true });
    fs.writeFileSync(path.join(synDir, 'content', 'notes.txt'), '');

    const syn = collectWorkspaceSummary(synDir);
    assert.equal(syn.pluginCsFiles, 2);
    assert.equal(syn.compilerCsFiles, 0);
    assert.deepEqual(syn.languages, ['java']);
  } finally {
    fs.rmSync(synDir, { recursive: true, force: true });
  }
});

test('renderHtml produces escaped, valid HTML with studio SVG logos and all sections', () => {
  assert.equal(renderBadgeContent({ logo: 'vscode', label: 'VS Code' }), STUDIO_LOGOS.vscode);
  assert.equal(renderBadgeContent({ logo: 'unknown', label: '<tag>' }), '&lt;tag&gt;');
  assert.equal(renderBadgeContent({ label: 'Pipeline' }), 'Pipeline');

  const summary = {
    pluginCsFiles: 3,
    compilerCsFiles: 4,
    languages: ['java', '<xss>'],
    vscodeExtensions: ['pub.ext"quote\''],
    tidyversePackages: ['tidyverse&co'],
    sqliteTables: [{ name: 't1', cols: 'a TEXT', desc: '<b>bold</b>' }],
    nativeButtons: [
      { logo: 'vscode', label: 'VS Code', title: 'Visual Studio Code', desc: "Open's studio" },
      { label: 'Lang', title: 'Language', desc: 'Switch docs' },
    ],
  };
  const html = renderHtml(summary);
  assert.ok(html.startsWith('<!doctype html>'));
  assert.ok(html.includes('&lt;xss&gt;'));
  assert.ok(html.includes('pub.ext&quot;quote&#39;'));
  assert.ok(html.includes('tidyverse&amp;co'));
  assert.ok(html.includes('&lt;b&gt;bold&lt;/b&gt;'));
  assert.ok(html.includes('Open&#39;s studio'));
  assert.ok(html.includes('aria-label="Visual Studio Code"'));
  assert.ok(html.includes('aria-label="RStudio"'));
  assert.ok(html.includes('aria-label="Beekeeper Studio"'));
  assert.ok(!html.includes('>++<'));
  assert.ok(!html.includes('<xss>'));
});

test('handleRequest covers all routes, HTTP methods, defaults, and security headers', () => {
  // Default missing method and url -> GET /
  const resDefault = makeMockRes();
  handleRequest({}, resDefault);
  assert.equal(resDefault.statusCode, 200);
  assert.equal(resDefault.headers['X-Content-Type-Options'], 'nosniff');
  assert.equal(resDefault.headers['Referrer-Policy'], 'no-referrer');
  assert.equal(resDefault.headers['X-Frame-Options'], 'SAMEORIGIN');
  assert.ok(resDefault.body.includes('JavaFarmer Studio'));

  // HEAD /
  const resHeadRoot = makeMockRes();
  handleRequest({ method: 'HEAD', url: '/' }, resHeadRoot);
  assert.equal(resHeadRoot.statusCode, 200);
  assert.equal(resHeadRoot.body, undefined);

  // GET /health and HEAD /health
  const resHealth = makeMockRes();
  handleRequest({ method: 'GET', url: '/health?v=1' }, resHealth);
  assert.equal(resHealth.statusCode, 200);
  assert.equal(resHealth.body, 'ok');

  const resHeadHealth = makeMockRes();
  handleRequest({ method: 'HEAD', url: '/health' }, resHeadHealth);
  assert.equal(resHeadHealth.statusCode, 200);
  assert.equal(resHeadHealth.body, undefined);

  // GET /api/status and HEAD /api/status
  const resApi = makeMockRes();
  handleRequest({ method: 'GET', url: '/api/status?fmt=json' }, resApi);
  assert.equal(resApi.statusCode, 200);
  assert.equal(JSON.parse(resApi.body).vscodeExtensions.length, 14);

  const resHeadApi = makeMockRes();
  handleRequest({ method: 'HEAD', url: '/api/status' }, resHeadApi);
  assert.equal(resHeadApi.statusCode, 200);
  assert.equal(resHeadApi.body, undefined);

  // GET /api/unknown -> 404 JSON and HEAD /api/unknown -> 404 empty body
  const res404 = makeMockRes();
  handleRequest({ method: 'GET', url: '/api/nonexistent' }, res404);
  assert.equal(res404.statusCode, 404);
  assert.deepEqual(JSON.parse(res404.body), { error: 'Not Found' });

  const resHead404 = makeMockRes();
  handleRequest({ method: 'HEAD', url: '/api/nonexistent' }, resHead404);
  assert.equal(resHead404.statusCode, 404);
  assert.equal(resHead404.body, undefined);

  // POST -> 405 Method Not Allowed
  const res405 = makeMockRes();
  handleRequest({ method: 'POST', url: '/api/status' }, res405);
  assert.equal(res405.statusCode, 405);
  assert.equal(res405.headers.Allow, 'GET, HEAD');
  assert.deepEqual(JSON.parse(res405.body), { error: 'Method Not Allowed' });
});

test('createAppServer and startServer bind and serve live HTTP requests', async () => {
  const srv1 = createAppServer();
  await new Promise((resolve) => srv1.listen(0, '127.0.0.1', resolve));
  const { port: p1 } = srv1.address();
  try {
    const r = await fetch(`http://127.0.0.1:${p1}/health`);
    assert.equal(r.status, 200);
    assert.equal(await r.text(), 'ok');
  } finally {
    await new Promise((resolve) => srv1.close(resolve));
  }

  const srv2 = startServer(0);
  await new Promise((resolve) => srv2.once('listening', resolve));
  const { port: p2 } = srv2.address();
  try {
    const r = await fetch(`http://127.0.0.1:${p2}/api/status`);
    assert.equal(r.status, 200);
    const data = await r.json();
    assert.equal(data.sqliteTables.length, 19);
  } finally {
    await new Promise((resolve) => srv2.close(resolve));
  }

  // Also exercise startServer default port path via PORT=0
  const prevPort = process.env.PORT;
  process.env.PORT = '0';
  const srv3 = startServer();
  if (prevPort === undefined) delete process.env.PORT;
  else process.env.PORT = prevPort;
  await new Promise((resolve) => srv3.once('listening', resolve));
  await new Promise((resolve) => srv3.close(resolve));
});
