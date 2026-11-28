import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const PORT = Number(process.env.PORT || 3000);

const VSCODE_EXTENSIONS = [
  'ms-python.python',
  'ms-python.vscode-pylance',
  'vscjava.vscode-java-pack',
  'redhat.java',
  'REditorSupport.r',
  'alexcvzz.vscode-sqlite',
  'mtxr.sqltools',
  'mtxr.sqltools-driver-sqlite',
  'ms-vscode.cpptools',
  'ms-dotnettools.csharp',
  'rust-lang.rust-analyzer',
  'ziglang.vscode-zig',
  'dbaeumer.vscode-eslint',
];

const R_TIDYVERSE_PACKAGES = [
  'tidyverse',
  'dplyr',
  'ggplot2',
  'tidyr',
  'readr',
  'purrr',
  'tibble',
  'stringr',
  'forcats',
  'DBI',
  'RSQLite',
  'jsonlite',
];

const SQLITE_TABLES = [
  { name: 'world_state', cols: 'key TEXT, value TEXT', desc: 'Active save name, world grid dimensions, speed factor, and tick metadata.' },
  { name: 'drones', cols: 'drone_id INTEGER, pos_x INTEGER, pos_y INTEGER, hat TEXT, active_file TEXT, is_running INTEGER', desc: 'Live drone positions, equipped hats, and active scripts.' },
  { name: 'crops', cols: 'id TEXT, name TEXT, yield_resource TEXT, base_yield INTEGER, current_yield INTEGER, upgraded_yield INTEGER, growth_seconds REAL', desc: 'Crop catalog with upgrade-adjusted yields and growth durations.' },
  { name: 'planting_costs', cols: 'crop_id TEXT, resource TEXT, cost_amount INTEGER', desc: 'Per-crop planting costs (e.g. Carrot = 2 Hay + 2 Wood).' },
  { name: 'grounds', cols: 'id TEXT, name TEXT, is_tilled INTEGER', desc: 'Ground types (Grassland, Soil) and tilling states.' },
  { name: 'polyculture_rules', cols: 'crop_id TEXT, bonus_multiplier INTEGER, note TEXT', desc: 'Polyculture companion yield rules.' },
  { name: 'hats', cols: 'id TEXT, name TEXT, is_special INTEGER', desc: 'Available drone hats.' },
  { name: 'player_resources', cols: 'resource TEXT, amount INTEGER', desc: 'Live inventory counts for Hay, Wood, Carrot, Pumpkin, Cactus, Power, Gold, Water, and more.' },
  { name: 'farm_tiles', cols: 'x INTEGER, y INTEGER, ground TEXT, crop TEXT, growth_pct INTEGER, water_level REAL, is_ready INTEGER, petals INTEGER, companion_crop TEXT, companion_x INTEGER, companion_y INTEGER', desc: 'Live per-tile grid state with water levels, petals, and polyculture companion targets.' },
  { name: 'sunflowers', cols: 'x INTEGER, y INTEGER, petals INTEGER, rank_desc INTEGER, is_max_bonus INTEGER', desc: 'Live sunflower petal rankings and 5x max-petal bonus flag.' },
  { name: 'pumpkin_patches', cols: 'patch_id INTEGER, min_x INTEGER, min_y INTEGER, width INTEGER, height INTEGER, tile_count INTEGER, is_square INTEGER, all_ready INTEGER', desc: 'Contiguous BFS pumpkin patch regions with square and readiness checks.' },
  { name: 'maze_grid', cols: 'x INTEGER, y INTEGER, cell_type TEXT, is_treasure INTEGER, is_hedge INTEGER', desc: 'Live hedge maze cells and treasure coordinates.' },
  { name: 'dino_state', cols: 'entity_type TEXT, x INTEGER, y INTEGER, tail_length INTEGER', desc: 'Live Dinosaur and Apple positions plus current tail length.' },
  { name: 'drone_traffic', cols: 'x INTEGER, y INTEGER, visits INTEGER', desc: 'Per-tile drone visit counts for heatmap analysis.' },
  { name: 'resource_history', cols: 'minute_index INTEGER, resource TEXT, amount INTEGER, delta_per_min REAL', desc: 'Time-series inventory snapshots and per-minute resource gain rates.' },
  { name: 'drone_actions', cols: 'seq INTEGER, drone_id INTEGER, action TEXT, x INTEGER, y INTEGER, detail TEXT', desc: 'Rolling log of recent drone harvest, plant, move, and SQL actions.' },
  { name: 'upgrades', cols: 'id TEXT, level INTEGER, unlocked INTEGER', desc: 'Current unlock levels across base game and mod mastery branches.' },
  { name: 'polyglot_bus', cols: 'channel TEXT, key TEXT, value TEXT, source_lang TEXT', desc: 'Two-way Java <-> RStudio/tidyverse <-> SQLite message bus.' },
  { name: 'harvest_log', cols: 'id INTEGER, crop TEXT, amount INTEGER, source_lang TEXT', desc: 'Recorded harvest events for RStudio tidyverse and Beekeeper analysis.' },
];

const NATIVE_BUTTONS = [
  { label: '++', title: 'Visual Studio Code', desc: 'Opens embedded VS Code on the active save folder with all 13 official language extensions, IntelliSense stubs, diagnostics, and Run/Stop/Pipeline tasks.' },
  { label: 'R', title: 'RStudio + Tidyverse', desc: 'Opens embedded RStudio Desktop preloaded with tidyverse, DBI, RSQLite, jsonlite, farm_send(), farm_highlight(), and farm_save_plot().' },
  { label: 'SQL', title: 'Beekeeper Studio', desc: 'Opens embedded Beekeeper Studio connected to live farm.sqlite with 19 tables, persistent CREATE VIEW views, and CSV/JSON exports.' },
  { label: 'Pipeline', title: 'SQL -> R -> Java', desc: 'Runs pipeline.sql, pipeline.R, and pipeline.java in sequence and bridges their results through polyglot_bus.' },
  { label: 'Lang', title: 'Info Language Picker', desc: 'Native button beside Back inside the Info Window to switch docs language on the fly.' },
];

function collectWorkspaceSummary() {
  const countCs = (dir) => {
    if (!fs.existsSync(dir)) return 0;
    let total = 0;
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
      const full = path.join(dir, entry.name);
      if (entry.isDirectory()) total += countCs(full);
      else if (entry.name.endsWith('.cs')) total += 1;
    }
    return total;
  };

  const contentDir = path.join(__dirname, 'content');
  const languages = fs.existsSync(contentDir)
    ? fs.readdirSync(contentDir, { withFileTypes: true })
        .filter((d) => d.isDirectory() && d.name !== 'extensions')
        .map((d) => d.name)
        .sort()
    : [];

  return {
    pluginCsFiles: countCs(path.join(__dirname, 'src', 'JavaFarmer.Plugin')),
    compilerCsFiles: countCs(path.join(__dirname, 'src', 'JavaFarmer.Compiler')),
    languages,
    hasSetupPs1: fs.existsSync(path.join(__dirname, 'scripts', 'setup-studios.ps1')),
    hasOfflineExePs1: fs.existsSync(path.join(__dirname, 'scripts', 'build-offline-exe.ps1')),
    hasBuildExeSh: fs.existsSync(path.join(__dirname, 'scripts', 'build-exe.sh')),
    hasPackageSh: fs.existsSync(path.join(__dirname, 'scripts', 'package.sh')),
    vscodeExtensions: VSCODE_EXTENSIONS,
    tidyversePackages: R_TIDYVERSE_PACKAGES,
    sqliteTables: SQLITE_TABLES,
    nativeButtons: NATIVE_BUTTONS,
  };
}

function escapeHtml(str) {
  return String(str)
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;');
}

function renderHtml(summary) {
  const extItems = summary.vscodeExtensions
    .map((e) => `<span class="tag">${escapeHtml(e)}</span>`)
    .join('');

  const tidyItems = summary.tidyversePackages
    .map((p) => `<span class="tag tidy">${escapeHtml(p)}</span>`)
    .join('');

  const langItems = summary.languages
    .map((l) => `<span class="tag lang">${escapeHtml(l)}</span>`)
    .join('');

  const buttonCards = summary.nativeButtons
    .map(
      (b) => `
      <div class="btn-item">
        <span class="btn-badge">${escapeHtml(b.label)}</span>
        <div>
          <div class="btn-title">${escapeHtml(b.title)}</div>
          <div class="btn-desc">${escapeHtml(b.desc)}</div>
        </div>
      </div>`
    )
    .join('');

  const tableRows = summary.sqliteTables
    .map(
      (t) => `
      <tr>
        <td><code>${escapeHtml(t.name)}</code></td>
        <td class="muted"><code>${escapeHtml(t.cols)}</code></td>
        <td>${escapeHtml(t.desc)}</td>
      </tr>`
    )
    .join('');

  return `<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>JavaFarmer Studio</title>
  <meta name="description" content="Multi-language automation workbench for The Farmer Was Replaced featuring Python, OOP Java + Streams, R + tidyverse, SQLite CTEs &amp; Window Functions, embedded VS Code (13 extensions), RStudio Desktop, Beekeeper Studio, and single-.exe offline bundling." />
  <meta property="og:title" content="JavaFarmer Studio" />
  <meta property="og:description" content="Multi-language automation workbench for The Farmer Was Replaced featuring Java, R + tidyverse, SQLite, embedded studios, and single-.exe offline packaging." />
  <style>
    :root {
      color-scheme: dark;
      --bg: #0f1318;
      --panel: #161c24;
      --border: #26303d;
      --text: #e6edf5;
      --muted: #93a1b3;
      --accent: #3b82f6;
      --green: #22c55e;
      --mono: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
      --sans: system-ui, -apple-system, Segoe UI, Roboto, sans-serif;
    }
    * { box-sizing: border-box; }
    body {
      margin: 0;
      background: var(--bg);
      color: var(--text);
      font-family: var(--sans);
      line-height: 1.5;
    }
    .wrap {
      max-width: 1160px;
      margin: 0 auto;
      padding: 28px 20px 56px;
    }
    header {
      display: flex;
      flex-wrap: wrap;
      justify-content: space-between;
      align-items: flex-end;
      gap: 16px;
      border-bottom: 1px solid var(--border);
      padding-bottom: 18px;
      margin-bottom: 24px;
    }
    h1 { margin: 0 0 6px; font-size: 26px; letter-spacing: -0.02em; }
    h2 { margin: 0 0 12px; font-size: 17px; }
    p { margin: 0; color: var(--muted); }
    .grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
      gap: 14px;
      margin-bottom: 22px;
    }
    .card {
      background: var(--panel);
      border: 1px solid var(--border);
      border-radius: 8px;
      padding: 16px;
    }
    .kpi { font-size: 24px; font-weight: 700; margin-top: 6px; }
    .btn-row {
      display: flex;
      flex-wrap: wrap;
      gap: 8px;
    }
    .btn-badge {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      min-width: 44px;
      height: 28px;
      padding: 0 10px;
      font-family: var(--mono);
      font-size: 12px;
      font-weight: 700;
      background: #1d2838;
      border: 1px solid #355078;
      border-radius: 5px;
      color: #dbeafe;
      flex-shrink: 0;
    }
    .btn-grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(290px, 1fr));
      gap: 12px;
      margin-top: 12px;
    }
    .btn-item {
      display: flex;
      gap: 12px;
      align-items: flex-start;
      padding: 10px 12px;
      background: #11161d;
      border: 1px solid var(--border);
      border-radius: 6px;
    }
    .btn-title { font-size: 14px; font-weight: 600; color: var(--text); }
    .btn-desc { font-size: 12.5px; color: var(--muted); margin-top: 2px; }
    .tags { display: flex; flex-wrap: wrap; gap: 6px; margin-top: 8px; }
    .tag {
      font-family: var(--mono);
      font-size: 12px;
      background: #11161d;
      border: 1px solid var(--border);
      padding: 3px 8px;
      border-radius: 4px;
      color: #cbd5e1;
    }
    .tag.lang { border-color: #2b4c7e; color: #93c5fd; }
    .tag.tidy { border-color: #1f5c3a; color: #86efac; }
    table {
      width: 100%;
      border-collapse: collapse;
      font-size: 13px;
    }
    th, td {
      text-align: left;
      padding: 9px 10px;
      border-bottom: 1px solid var(--border);
      vertical-align: top;
    }
    th { color: var(--muted); font-weight: 600; }
    code { font-family: var(--mono); font-size: 12px; color: #93c5fd; }
    .muted code { color: #a8b5c5; }
    .section { margin-bottom: 22px; }
    pre {
      background: #0b0e12;
      border: 1px solid var(--border);
      border-radius: 6px;
      padding: 12px 14px;
      overflow-x: auto;
      font-family: var(--mono);
      font-size: 12.5px;
      margin: 10px 0 0;
      color: #d1fae5;
    }
  </style>
</head>
<body>
  <div class="wrap">
    <header>
      <div>
        <h1>JavaFarmer Studio — BepInEx 5 Mod Companion</h1>
        <p>The Farmer Was Replaced · Java + R (tidyverse) + SQL (CTEs &amp; Window Functions) + Embedded VS Code, RStudio &amp; Beekeeper Studio</p>
      </div>
      <div class="btn-row">
        <span class="btn-badge">++</span>
        <span class="btn-badge">R</span>
        <span class="btn-badge">SQL</span>
        <span class="btn-badge">Pipeline</span>
        <span class="btn-badge">Lang</span>
      </div>
    </header>

    <div class="grid">
      <div class="card">
        <p>Plugin Modules (C#)</p>
        <div class="kpi">${summary.pluginCsFiles} files</div>
      </div>
      <div class="card">
        <p>Compiler Modules (C#)</p>
        <div class="kpi">${summary.compilerCsFiles} files</div>
      </div>
      <div class="card">
        <p>Live SQLite 3 Tables</p>
        <div class="kpi">${summary.sqliteTables.length} tables</div>
      </div>
      <div class="card">
        <p>VS Code Extensions</p>
        <div class="kpi">${summary.vscodeExtensions.length} bundled</div>
      </div>
    </div>

    <div class="card section">
      <h2>Native In-Game Buttons (No Keyboard Shortcuts)</h2>
      <p>Every studio tool launches from native uGUI buttons inside the game HUD and Info Window, with 3D tile highlight markers and collapsible RStudio plot display.</p>
      <div class="btn-grid">${buttonCards}</div>
    </div>

    <div class="card section">
      <h2>Supported Code Languages (${summary.languages.length})</h2>
      <p>Each code window selects its compiler by file extension, formats on save, exports diagnostics to VS Code, and supports Java Streams/Optional, R tidyverse pipes (<code>|&gt;</code> / <code>%&gt;%</code>), and SQL <code>WITH</code> CTEs &amp; Window Functions.</p>
      <div class="tags">${langItems}</div>
    </div>

    <div class="card section">
      <h2>Bundled R + Tidyverse Offline Stack</h2>
      <p>Supported inside the in-game R compiler and preinstalled into portable <code>studios/r-library/</code> for offline RStudio Desktop.</p>
      <div class="tags">${tidyItems}</div>
    </div>

    <div class="card section">
      <h2>VS Code Official Language Extensions (${summary.vscodeExtensions.length})</h2>
      <p>Written into <code>.vscode/extensions.json</code> and bundled offline inside the single <code>.exe</code>.</p>
      <div class="tags">${extItems}</div>
    </div>

    <div class="card section">
      <h2>Live <code>farm.sqlite</code> Schema (${summary.sqliteTables.length} Tables + Persistent Views + CSV/JSON)</h2>
      <table>
        <thead>
          <tr><th>Table</th><th>Columns</th><th>Description</th></tr>
        </thead>
        <tbody>${tableRows}</tbody>
      </table>
    </div>

    <div class="card section">
      <h2>All-in-One Single <code>.exe</code> (No Separate Studio Install Required)</h2>
      <p>Both <code>scripts/build-offline-exe.ps1</code> (Windows) and <code>scripts/build-exe.sh</code> (Linux/macOS cross-build) automatically bundle portable <strong>VS Code (+13 extensions)</strong>, portable <strong>RStudio Desktop + R + tidyverse</strong>, and portable <strong>Beekeeper Studio</strong> straight inside <code>dist/JavaFarmer.exe</code> with a native Windows extraction progress bar on first launch — zero fallback editors, zero manual installers:</p>
      <pre># Windows: builds ONE all-in-one dist\\JavaFarmer.exe with VS Code, RStudio + tidyverse &amp; Beekeeper ALREADY INSIDE
powershell -ExecutionPolicy Bypass -File scripts/build-offline-exe.ps1 -GameDir "C:\\Program Files (x86)\\Steam\\steamapps\\common\\The Farmer Was Replaced"

# Linux / macOS cross-build (auto-fetches all 3 portable Windows studios + 13 VS Code extensions + tidyverse into dist/JavaFarmer.exe)
GAME_DIR="/path/to/The Farmer Was Replaced" ./scripts/build-exe.sh</pre>
    </div>
  </div>
</body>
</html>`;
}

const server = http.createServer((req, res) => {
  const urlPath = (req.url || '/').split('?')[0];

  if (urlPath === '/api/status') {
    const body = JSON.stringify(collectWorkspaceSummary(), null, 2);
    res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' });
    res.end(body);
    return;
  }

  if (urlPath === '/health') {
    res.writeHead(200, { 'Content-Type': 'text/plain; charset=utf-8' });
    res.end('ok');
    return;
  }

  const html = renderHtml(collectWorkspaceSummary());
  res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' });
  res.end(html);
});

server.listen(PORT, '0.0.0.0', () => {
  console.log(`JavaFarmer Studio preview server listening on http://0.0.0.0:${PORT}`);
});
