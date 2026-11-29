import test from 'node:test';
import assert from 'node:assert/strict';
import { startServer } from '../../server.mjs';

test('E2E: full companion server lifecycle, concurrent requests, and contract verification', async () => {
  const server = startServer(0);
  await new Promise((resolve) => server.once('listening', resolve));
  const { port } = server.address();
  const base = `http://127.0.0.1:${port}`;

  try {
    // 1. Health endpoint
    const health = await fetch(`${base}/health`);
    assert.equal(health.status, 200);
    assert.equal(await health.text(), 'ok');

    // 2. JSON status contract
    const statusResp = await fetch(`${base}/api/status`);
    assert.equal(statusResp.status, 200);
    assert.match(statusResp.headers.get('content-type') || '', /application\/json/);
    const status = await statusResp.json();
    assert.equal(status.modVersion, '0.2.1');
    assert.equal(status.vscodeExtensions.length, 14);
    assert.ok(status.vscodeExtensions.includes('REditorSupport.r-syntax'));
    assert.equal(status.sqliteTables.length, 19);
    assert.ok(status.tidyversePackages.includes('tidyverse'));
    assert.ok(status.tidyversePackages.includes('dplyr'));
    assert.ok(status.tidyversePackages.includes('ggplot2'));
    assert.ok(status.tidyversePackages.includes('RSQLite'));
    assert.ok(status.tidyversePackages.includes('languageserver'));
    assert.equal(status.nativeButtons.length, 5);
    assert.ok(!status.nativeButtons.some((b) => /F6|F7|F8|F9/i.test(b.label + b.title)));

    // 3. HTML dashboard contract
    const htmlResp = await fetch(`${base}/`);
    assert.equal(htmlResp.status, 200);
    assert.match(htmlResp.headers.get('content-type') || '', /text\/html/);
    const html = await htmlResp.text();
    assert.ok(html.includes('<title>JavaFarmer Studio</title>'));
    assert.ok(html.includes('Native In-Game Buttons (No Keyboard Shortcuts)'));
    assert.ok(html.includes('Bundled R + Tidyverse Offline Stack'));
    assert.ok(html.includes('All-in-One Single <code>.exe</code>'));
    assert.ok(html.includes('aria-label="Visual Studio Code"'));
    assert.ok(html.includes('aria-label="RStudio"'));
    assert.ok(html.includes('aria-label="Beekeeper Studio"'));
    assert.ok(!html.includes('>++<'));
    assert.ok(html.includes('farm_tiles'));
    assert.ok(html.includes('polyglot_bus'));

    // 4. Unknown API route returns JSON 404
    const notFound = await fetch(`${base}/api/unknown-endpoint`);
    assert.equal(notFound.status, 404);
    assert.deepEqual(await notFound.json(), { error: 'Not Found' });

    // 5. Disallowed HTTP method returns 405
    const badMethod = await fetch(`${base}/`, { method: 'DELETE' });
    assert.equal(badMethod.status, 405);
    assert.equal(badMethod.headers.get('allow'), 'GET, HEAD');

    // 6. Concurrent request burst (25 parallel clients)
    const burst = await Promise.all(
      Array.from({ length: 25 }, (_, idx) =>
        fetch(`${base}${idx % 3 === 0 ? '/api/status' : idx % 3 === 1 ? '/health' : '/'}`)
      )
    );
    for (const r of burst) {
      assert.equal(r.status, 200);
      await r.text();
    }
  } finally {
    await new Promise((resolve) => server.close(resolve));
  }
});
