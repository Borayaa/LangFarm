import test from 'node:test';
import assert from 'node:assert/strict';
import http from 'node:http';
import { escapeHtml, renderHtml, createAppServer } from '../../server.mjs';

// Deterministic xorshift32 PRNG for reproducible fuzzing
function makeRng(seed = 0xCAFEBABE) {
  let s = seed >>> 0;
  return () => {
    s ^= s << 13;
    s ^= s >>> 17;
    s ^= s << 5;
    return (s >>> 0) / 0x100000000;
  };
}

const FUZZ_ALPHABET = Array.from(
  'abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789' +
  '<>&"\'`/\\?%#=+-_.:;()[]{}!@$^*~\t\n\r\u0000\u00e9\u2603\ud83c\udf3b'
);

function randomString(rng, maxLen = 64) {
  const len = Math.floor(rng() * maxLen);
  let out = '';
  for (let i = 0; i < len; i++) {
    out += FUZZ_ALPHABET[Math.floor(rng() * FUZZ_ALPHABET.length)];
  }
  return out;
}

test('Fuzz: escapeHtml never leaves raw unescaped <, >, ", or \' across 1,500 inputs', () => {
  const rng = makeRng(1337);
  const adversarial = [
    '<img src=x onerror=alert(1)>',
    '"><svg/onload=alert`1`>',
    "' OR '1'='1' --",
    '&&&&<<<<>>>>""""\'\'\'\'',
    '\u0000<script>\u202e</script>',
    'A'.repeat(4096) + '<>',
  ];

  for (const input of adversarial) {
    const escaped = escapeHtml(input);
    assert.ok(!escaped.includes('<'), `raw < leaked for ${input}`);
    assert.ok(!escaped.includes('>'), `raw > leaked for ${input}`);
    assert.ok(!escaped.includes('"'), `raw " leaked for ${input}`);
    assert.ok(!escaped.includes("'"), `raw ' leaked for ${input}`);
  }

  for (let i = 0; i < 1500; i++) {
    const raw = randomString(rng, 120);
    const escaped = escapeHtml(raw);
    assert.ok(!escaped.includes('<'));
    assert.ok(!escaped.includes('>'));
    assert.ok(!escaped.includes('"'));
    assert.ok(!escaped.includes("'"));
  }
});

test('Fuzz: renderHtml safely renders 300 randomized hostile summaries without script injection', () => {
  const rng = makeRng(4242);
  for (let i = 0; i < 300; i++) {
    const summary = {
      pluginCsFiles: Math.floor(rng() * 500),
      compilerCsFiles: Math.floor(rng() * 500),
      languages: Array.from({ length: 4 }, () => `<script>${randomString(rng, 30)}</script>`),
      vscodeExtensions: Array.from({ length: 3 }, () => `pub."${randomString(rng, 25)}'`),
      tidyversePackages: Array.from({ length: 3 }, () => `pkg<img src=x>${randomString(rng, 20)}`),
      sqliteTables: [
        {
          name: `tbl_${randomString(rng, 16)}`,
          cols: `${randomString(rng, 40)}`,
          desc: `"><svg onload=1>${randomString(rng, 40)}`,
        },
      ],
      nativeButtons: [
        {
          label: randomString(rng, 8),
          title: `<iframe src=x>${randomString(rng, 20)}`,
          desc: randomString(rng, 40),
        },
      ],
    };
    const html = renderHtml(summary);
    assert.ok(html.startsWith('<!doctype html>'));
    assert.ok(!html.includes('<script>'));
    assert.ok(!html.includes('<iframe'));
    assert.ok(!html.includes('<svg onload=1>'));
  }
});

test('Fuzz: live HTTP server handles 250 randomized/malformed routes, traversal paths, and methods without crashing', async () => {
  const server = createAppServer();
  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
  const { port } = server.address();

  const rng = makeRng(9001);
  const methods = ['GET', 'HEAD', 'POST', 'PUT', 'DELETE', 'PATCH', 'OPTIONS'];
  const fixedPaths = [
    '/',
    '/health',
    '/api/status',
    '/api/../../etc/passwd',
    '/../../etc/passwd',
    '/%2e%2e/%2e%2e/secret',
    '/api/%00',
    '/api/status?foo=' + 'a'.repeat(500),
    '/???&&&===',
    '//double//slash///',
    '/api/',
  ];

  const requestRaw = (method, rawPath) =>
    new Promise((resolve, reject) => {
      const req = http.request(
        { hostname: '127.0.0.1', port, method, path: rawPath, timeout: 3000 },
        (res) => {
          let body = '';
          res.on('data', (chunk) => {
            body += chunk.toString('utf8');
          });
          res.on('end', () => resolve({ status: res.statusCode, headers: res.headers, body }));
        }
      );
      req.on('error', reject);
      req.end();
    });

  try {
    for (const p of fixedPaths) {
      for (const m of methods) {
        const resp = await requestRaw(m, p);
        if (m !== 'GET' && m !== 'HEAD') {
          assert.equal(resp.status, 405, `${m} ${p} should be 405`);
        } else if (p.startsWith('/api/') && !p.startsWith('/api/status')) {
          assert.equal(resp.status, 404, `${m} ${p} should be 404`);
        } else {
          assert.equal(resp.status, 200, `${m} ${p} should be 200`);
        }
        assert.equal(resp.headers['x-content-type-options'], 'nosniff');
      }
    }

    for (let i = 0; i < 180; i++) {
      const m = methods[Math.floor(rng() * methods.length)];
      const segs = Array.from({ length: 1 + Math.floor(rng() * 4) }, () =>
        encodeURIComponent(randomString(rng, 24))
      );
      const p = (rng() < 0.4 ? '/api/' : '/') + segs.join('/') + (rng() < 0.5 ? `?q=${encodeURIComponent(randomString(rng, 20))}` : '');
      const resp = await requestRaw(m, p);
      assert.ok([200, 404, 405].includes(resp.status), `Unexpected status ${resp.status} for ${m} ${p}`);
      if (m === 'HEAD') {
        assert.equal(resp.body, '');
      }
    }

    // Verify server is still completely healthy after fuzz barrage
    const check = await requestRaw('GET', '/health');
    assert.equal(check.status, 200);
    assert.equal(check.body, 'ok');
  } finally {
    await new Promise((resolve) => server.close(resolve));
  }
});
