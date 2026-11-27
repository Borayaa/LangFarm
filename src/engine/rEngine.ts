import {
  CropId,
  Direction,
  DroneAction,
  GameState,
  RDataFrame,
  REnvVariable,
  RPlotSeriesPoint,
  RPlotSpec,
  ScriptExecutionResult,
  SqlQueryResult,
} from '../types/game';
import { applyDroneAction, cloneGameState, getTileAt } from './farmSimulation';
import { FarmDatabase } from './sqliteEngine';

/**
 * RStudio-Compatible R Interpreter & Visualization Engine:
 * Supports <- / = assignment, c() vectors, sequences a:b, 1-based indexing,
 * data.frame(), df$col, |> pipe, summary(), mean/median/sd/var/min/max/sum/cor,
 * lm(y ~ x, data = df), farm_table(), farm_sql(), base graphics (plot, barplot,
 * hist, boxplot), and ggplot(df, aes(...)) + geom_*() + labs().
 */

type RValue =
  | number
  | string
  | boolean
  | null
  | RValue[]
  | { __df: true; df: RDataFrame }
  | { __lm: true; formula: string; xName: string; yName: string; slope: number; intercept: number; rSquared: number; n: number; residuals: number[] }
  | { __ggplot: true; df: RDataFrame; xCol: string; yCol: string; geom: 'bar' | 'line' | 'point' | 'area'; color: string; title: string; xlab: string; ylab: string }
  | { __geom: true; geom: 'bar' | 'line' | 'point' | 'area'; color?: string }
  | { __labs: true; title?: string; subtitle?: string; x?: string; y?: string };

function isDataFrame(v: RValue): v is { __df: true; df: RDataFrame } {
  return Boolean(v && typeof v === 'object' && !Array.isArray(v) && '__df' in v);
}

function isLm(v: RValue): v is Extract<RValue, { __lm: true }> {
  return Boolean(v && typeof v === 'object' && !Array.isArray(v) && '__lm' in v);
}

function isGgplot(v: RValue): v is Extract<RValue, { __ggplot: true }> {
  return Boolean(v && typeof v === 'object' && !Array.isArray(v) && '__ggplot' in v);
}

function toNumArray(v: RValue): number[] {
  if (typeof v === 'number') return [v];
  if (Array.isArray(v)) return v.map((x) => Number(x)).filter((n) => !Number.isNaN(n));
  return [];
}

function toStrArray(v: RValue): string[] {
  if (typeof v === 'string' || typeof v === 'number') return [String(v)];
  if (Array.isArray(v)) return v.map((x) => String(x));
  return [];
}

function splitTopLevel(expr: string, sep: string): string[] {
  const parts: string[] = [];
  let current = '';
  let paren = 0;
  let bracket = 0;
  let brace = 0;
  let inSingle = false;
  let inDouble = false;

  for (let i = 0; i < expr.length; i++) {
    const ch = expr[i];
    if (ch === "'" && !inDouble) inSingle = !inSingle;
    else if (ch === '"' && !inSingle) inDouble = !inDouble;
    else if (!inSingle && !inDouble) {
      if (ch === '(') paren++;
      else if (ch === ')') paren--;
      else if (ch === '[') bracket++;
      else if (ch === ']') bracket--;
      else if (ch === '{') brace++;
      else if (ch === '}') brace--;
    }

    if (
      !inSingle &&
      !inDouble &&
      paren === 0 &&
      bracket === 0 &&
      brace === 0 &&
      expr.slice(i, i + sep.length) === sep
    ) {
      parts.push(current.trim());
      current = '';
      i += sep.length - 1;
      continue;
    }
    current += ch;
  }
  if (current.trim()) parts.push(current.trim());
  return parts;
}

function groupStatements(source: string): string[] {
  let commentInS = false;
  let commentInD = false;
  const cleanedLines = source.split('\n').map((line) => {
    for (let i = 0; i < line.length; i++) {
      if (line[i] === "'" && !commentInD) commentInS = !commentInS;
      else if (line[i] === '"' && !commentInS) commentInD = !commentInD;
      else if (line[i] === '#' && !commentInS && !commentInD) return line.slice(0, i);
    }
    return line;
  });

  const statements: string[] = [];
  let buffer = '';
  let paren = 0;
  let brace = 0;
  let inS = false;
  let inD = false;

  for (const rawLine of cleanedLines) {
    const line = rawLine.trim();
    if (!line) continue;

    buffer = buffer ? `${buffer} ${line}` : line;
    for (let i = 0; i < line.length; i++) {
      const ch = line[i];
      if (ch === "'" && !inD) inS = !inS;
      else if (ch === '"' && !inS) inD = !inD;
      else if (!inS && !inD) {
        if (ch === '(') paren++;
        else if (ch === ')') paren--;
        else if (ch === '{') brace++;
        else if (ch === '}') brace--;
      }
    }

    const continuesNext =
      inS ||
      inD ||
      paren > 0 ||
      brace > 0 ||
      buffer.endsWith('+') ||
      buffer.endsWith('|>') ||
      buffer.endsWith(',') ||
      buffer.endsWith('<-');

    if (!continuesNext) {
      // Split by top-level semicolons
      for (const s of splitTopLevel(buffer, ';')) {
        if (s.trim()) statements.push(s.trim());
      }
      buffer = '';
    }
  }
  if (buffer.trim()) {
    statements.push(buffer.trim());
  }
  return statements;
}

export function executeRScript(
  source: string,
  initialState: GameState,
  db: FarmDatabase | null,
  existingEnv?: Map<string, RValue>
): { result: ScriptExecutionResult; envMap: Map<string, RValue> } {
  const logs: string[] = [];
  const actions: DroneAction[] = [];
  const plots: RPlotSpec[] = [];
  const sqlResults: SqlQueryResult[] = [];
  const env = existingEnv ? new Map<string, RValue>(existingEnv) : new Map<string, RValue>();
  let simState = cloneGameState(initialState);

  const nowTime = () => new Date().toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', second: '2-digit' });

  function parseNamedArgs(rawArgStr: string): { positional: RValue[]; named: Record<string, RValue>; rawPositional: string[] } {
    const parts = splitTopLevel(rawArgStr, ',');
    const positional: RValue[] = [];
    const rawPositional: string[] = [];
    const named: Record<string, RValue> = {};

    for (const part of parts) {
      if (!part) continue;
      // Check named arg `key = value` (not ==, <=, >=, !=)
      const eqIdx = findTopLevelSingleEquals(part);
      if (eqIdx > 0) {
        const key = part.slice(0, eqIdx).trim();
        const valExpr = part.slice(eqIdx + 1).trim();
        named[key] = evalExpr(valExpr);
      } else {
        rawPositional.push(part);
        positional.push(evalExpr(part));
      }
    }
    return { positional, named, rawPositional };
  }

  function evalExpr(raw: string): RValue {
    const expr = raw.trim();
    if (!expr) return null;

    // Assignment `var <- expr`
    const arrowParts = splitTopLevel(expr, '<-');
    if (arrowParts.length === 2 && /^[a-zA-Z_.][a-zA-Z0-9_.]*$/.test(arrowParts[0])) {
      const val = evalExpr(arrowParts[1]);
      env.set(arrowParts[0], val);
      return val;
    }

    // Native pipe `lhs |> fn(args)`
    const pipeParts = splitTopLevel(expr, '|>');
    if (pipeParts.length > 1) {
      let currentVal = evalExpr(pipeParts[0]);
      for (let i = 1; i < pipeParts.length; i++) {
        const callStr = pipeParts[i].trim();
        const match = callStr.match(/^([a-zA-Z_.][a-zA-Z0-9_.]*)\s*\((.*)\)$/);
        if (match) {
          const fnName = match[1];
          const innerArgs = match[2].trim();
          const parsed = parseNamedArgs(innerArgs);
          currentVal = callFunction(fnName, [currentVal, ...parsed.positional], parsed.named, [pipeParts[0], ...parsed.rawPositional]);
        } else {
          currentVal = callFunction(callStr, [currentVal], {}, [pipeParts[0]]);
        }
      }
      return currentVal;
    }

    // ggplot layered `+` composition OR arithmetic `+`
    const plusParts = splitTopLevel(expr, '+');
    if (plusParts.length > 1) {
      const evaluated = plusParts.map((p) => evalExpr(p));
      if (isGgplot(evaluated[0])) {
        const spec = { ...evaluated[0] };
        for (let i = 1; i < evaluated.length; i++) {
          const layer = evaluated[i];
          if (layer && typeof layer === 'object' && !Array.isArray(layer)) {
            if ('__geom' in layer) {
              spec.geom = layer.geom;
              if (layer.color) spec.color = layer.color;
            } else if ('__labs' in layer) {
              if (layer.title) spec.title = layer.title;
              if (layer.x) spec.xlab = layer.x;
              if (layer.y) spec.ylab = layer.y;
            }
          }
        }
        return spec;
      }
      // Vectorized / numeric addition
      return evaluated.reduce((acc, val) => vectorizedBinary(acc, val, (a, b) => a + b));
    }

    // Subtraction / multiplication / division (top level)
    for (const op of ['-', '*', '/'] as const) {
      const parts = splitTopLevel(expr, op);
      if (parts.length > 1 && parts[0] !== '') {
        const fn = op === '-' ? (a: number, b: number) => a - b : op === '*' ? (a: number, b: number) => a * b : (a: number, b: number) => a / b;
        return parts.map((p) => evalExpr(p)).reduce((acc, val) => vectorizedBinary(acc, val, fn));
      }
    }

    // Sequence `a:b`
    const colonParts = splitTopLevel(expr, ':');
    if (colonParts.length === 2 && !expr.includes('http')) {
      const start = Number(evalExpr(colonParts[0]));
      const end = Number(evalExpr(colonParts[1]));
      if (!Number.isNaN(start) && !Number.isNaN(end)) {
        const arr: number[] = [];
        const step = start <= end ? 1 : -1;
        for (let n = start; step > 0 ? n <= end : n >= end; n += step) arr.push(n);
        return arr;
      }
    }

    // String literal
    if ((expr.startsWith('"') && expr.endsWith('"')) || (expr.startsWith("'") && expr.endsWith("'"))) {
      return expr.slice(1, -1);
    }

    // Booleans / NULL
    if (expr === 'TRUE' || expr === 'T') return true;
    if (expr === 'FALSE' || expr === 'F') return false;
    if (expr === 'NULL' || expr === 'NA') return null;

    // Numeric literal
    if (/^-?\d+(\.\d+)?$/.test(expr)) {
      return Number(expr);
    }

    // Parenthesized expression
    if (expr.startsWith('(') && expr.endsWith(')')) {
      return evalExpr(expr.slice(1, -1));
    }

    // Data frame column access `df$col`
    if (/^[a-zA-Z_.][a-zA-Z0-9_.]*\$[a-zA-Z_.][a-zA-Z0-9_.]*$/.test(expr)) {
      const [dfName, colName] = expr.split('$');
      const target = env.get(dfName);
      if (target !== undefined && isDataFrame(target)) {
        return target.df.rows.map((r) => (r[colName] ?? null) as RValue);
      }
      throw new Error(`Object '${dfName}' is not a data.frame`);
    }

    // 1-based vector indexing `vec[i]`
    const idxMatch = expr.match(/^([a-zA-Z_.][a-zA-Z0-9_.]*)\[(.+)\]$/);
    if (idxMatch) {
      const arr = env.get(idxMatch[1]);
      const idxVal = Number(evalExpr(idxMatch[2]));
      if (Array.isArray(arr)) {
        return arr[idxVal - 1] ?? null;
      }
      return arr ?? null;
    }

    // Function call `fn(args)` or namespaced `pkg::fn(args)`
    const callMatch = expr.match(/^((?:[a-zA-Z_.][a-zA-Z0-9_.]*::)?[a-zA-Z_.][a-zA-Z0-9_.]*)\s*\(([\s\S]*)\)$/);
    if (callMatch) {
      const rawFnName = callMatch[1];
      const fnName = rawFnName.includes('::') ? rawFnName.split('::')[1] : rawFnName;
      const rawArgs = callMatch[2].trim();
      // Special handling for `aes(x = col1, y = col2)` and `lm(y ~ x, data = df)`
      if (fnName === 'aes') {
        const parts = splitTopLevel(rawArgs, ',');
        const map: Record<string, string> = {};
        for (const p of parts) {
          const eq = findTopLevelSingleEquals(p);
          if (eq > 0) {
            map[p.slice(0, eq).trim()] = p.slice(eq + 1).trim().replace(/^["']|["']$/g, '');
          }
        }
        return [map.x ?? '', map.y ?? ''];
      }
      if (fnName === 'lm') {
        return evalLm(rawArgs);
      }
      if (fnName === 'library' || fnName === 'require') {
        const pkg = rawArgs.replace(/^["']|["']$/g, '').trim();
        logs.push(`[RStudio] Attached package: '${pkg}'`);
        return true;
      }
      const parsed = parseNamedArgs(rawArgs);
      return callFunction(fnName, parsed.positional, parsed.named, parsed.rawPositional);
    }

    // Variable lookup
    if (/^[a-zA-Z_.][a-zA-Z0-9_.]*$/.test(expr)) {
      if (env.has(expr)) return env.get(expr)!;
      throw new Error(`Error: object '${expr}' not found`);
    }

    return null;
  }

  function evalLm(rawArgs: string): RValue {
    const parts = splitTopLevel(rawArgs, ',');
    const formulaPart = parts[0].trim();
    const [yRaw, xRaw] = formulaPart.split('~').map((s) => s.trim());
    let dataObj: RDataFrame | null = null;

    for (let i = 1; i < parts.length; i++) {
      const eq = findTopLevelSingleEquals(parts[i]);
      if (eq > 0 && parts[i].slice(0, eq).trim() === 'data') {
        const dfVal = evalExpr(parts[i].slice(eq + 1).trim());
        if (isDataFrame(dfVal)) dataObj = dfVal.df;
      }
    }

    const xs = dataObj
      ? dataObj.rows.map((r) => Number(r[xRaw])).filter((n) => !Number.isNaN(n))
      : toNumArray(evalExpr(xRaw));
    const ys = dataObj
      ? dataObj.rows.map((r) => Number(r[yRaw])).filter((n) => !Number.isNaN(n))
      : toNumArray(evalExpr(yRaw));

    const n = Math.min(xs.length, ys.length);
    if (n < 2) throw new Error('lm() requires at least 2 numeric observations');
    const meanX = xs.slice(0, n).reduce((a, b) => a + b, 0) / n;
    const meanY = ys.slice(0, n).reduce((a, b) => a + b, 0) / n;
    let num = 0;
    let den = 0;
    for (let i = 0; i < n; i++) {
      num += (xs[i] - meanX) * (ys[i] - meanY);
      den += (xs[i] - meanX) ** 2;
    }
    const slope = den === 0 ? 0 : num / den;
    const intercept = meanY - slope * meanX;

    let ssRes = 0;
    let ssTot = 0;
    const residuals: number[] = [];
    for (let i = 0; i < n; i++) {
      const fitted = intercept + slope * xs[i];
      const res = ys[i] - fitted;
      residuals.push(Number(res.toFixed(3)));
      ssRes += res ** 2;
      ssTot += (ys[i] - meanY) ** 2;
    }
    const rSquared = ssTot === 0 ? 1 : Math.max(0, 1 - ssRes / ssTot);

    return {
      __lm: true,
      formula: `${yRaw} ~ ${xRaw}`,
      xName: xRaw,
      yName: yRaw,
      slope: Number(slope.toFixed(4)),
      intercept: Number(intercept.toFixed(4)),
      rSquared: Number(rSquared.toFixed(4)),
      n,
      residuals,
    };
  }

  function callFunction(
    name: string,
    args: RValue[],
    named: Record<string, RValue>,
    rawPositional: string[]
  ): RValue {
    switch (name) {
      case 'c': {
        const flat: RValue[] = [];
        for (const a of args) {
          if (Array.isArray(a)) flat.push(...a);
          else flat.push(a);
        }
        return flat;
      }
      case 'seq': {
        const from = Number(named.from ?? args[0] ?? 1);
        const to = Number(named.to ?? args[1] ?? 10);
        const by = Number(named.by ?? args[2] ?? 1);
        const res: number[] = [];
        for (let x = from; by > 0 ? x <= to : x >= to; x += by) res.push(Number(x.toFixed(4)));
        return res;
      }
      case 'rep': {
        const val = args[0];
        const times = Number(named.times ?? args[1] ?? 1);
        const res: RValue[] = [];
        for (let i = 0; i < times; i++) {
          if (Array.isArray(val)) res.push(...val);
          else res.push(val);
        }
        return res;
      }
      case 'data.frame': {
        const columns = Object.keys(named);
        const maxLen = Math.max(
          0,
          ...columns.map((k) => (Array.isArray(named[k]) ? (named[k] as RValue[]).length : 1))
        );
        const rows: Record<string, string | number | boolean | null>[] = [];
        for (let i = 0; i < maxLen; i++) {
          const row: Record<string, string | number | boolean | null> = {};
          for (const col of columns) {
            const v = named[col];
            const item = Array.isArray(v) ? v[i % v.length] : v;
            row[col] = (typeof item === 'object' ? null : item) as string | number | boolean | null;
          }
          rows.push(row);
        }
        return { __df: true, df: { columns, rows } };
      }
      case 'nrow':
        return isDataFrame(args[0]) ? args[0].df.rows.length : 0;
      case 'ncol':
        return isDataFrame(args[0]) ? args[0].df.columns.length : 0;
      case 'head': {
        const n = Number(args[1] ?? 6);
        if (isDataFrame(args[0])) {
          return { __df: true, df: { columns: args[0].df.columns, rows: args[0].df.rows.slice(0, n) } };
        }
        if (Array.isArray(args[0])) return args[0].slice(0, n);
        return args[0];
      }
      case 'length':
        return Array.isArray(args[0]) ? args[0].length : 1;
      case 'sum':
        return Number(toNumArray(args[0]).reduce((a, b) => a + b, 0).toFixed(4));
      case 'mean': {
        const nums = toNumArray(args[0]);
        return nums.length ? Number((nums.reduce((a, b) => a + b, 0) / nums.length).toFixed(4)) : 0;
      }
      case 'median': {
        const nums = [...toNumArray(args[0])].sort((a, b) => a - b);
        if (!nums.length) return 0;
        const mid = Math.floor(nums.length / 2);
        return nums.length % 2 === 0 ? (nums[mid - 1] + nums[mid]) / 2 : nums[mid];
      }
      case 'sd': {
        const nums = toNumArray(args[0]);
        if (nums.length < 2) return 0;
        const avg = nums.reduce((a, b) => a + b, 0) / nums.length;
        const variance = nums.reduce((acc, x) => acc + (x - avg) ** 2, 0) / (nums.length - 1);
        return Number(Math.sqrt(variance).toFixed(4));
      }
      case 'min':
        return Math.min(...toNumArray(args[0]));
      case 'max':
        return Math.max(...toNumArray(args[0]));
      case 'round': {
        const digits = Number(args[1] ?? 0);
        const factor = 10 ** digits;
        if (Array.isArray(args[0])) return toNumArray(args[0]).map((n) => Math.round(n * factor) / factor);
        return Math.round(Number(args[0]) * factor) / factor;
      }
      case 'cor': {
        const xs = toNumArray(args[0]);
        const ys = toNumArray(args[1]);
        const n = Math.min(xs.length, ys.length);
        if (n < 2) return 0;
        const mx = xs.slice(0, n).reduce((a, b) => a + b, 0) / n;
        const my = ys.slice(0, n).reduce((a, b) => a + b, 0) / n;
        let num = 0;
        let dx = 0;
        let dy = 0;
        for (let i = 0; i < n; i++) {
          num += (xs[i] - mx) * (ys[i] - my);
          dx += (xs[i] - mx) ** 2;
          dy += (ys[i] - my) ** 2;
        }
        return dx === 0 || dy === 0 ? 0 : Number((num / Math.sqrt(dx * dy)).toFixed(4));
      }
      case 'summary': {
        const target = args[0];
        if (isLm(target)) {
          const text = `Call: lm(${target.formula}) | Intercept: ${target.intercept} | Slope(${target.xName}): ${target.slope} | R-squared: ${target.rSquared} (n=${target.n})`;
          logs.push(text);
          return text;
        }
        const nums = [...toNumArray(target)].sort((a, b) => a - b);
        if (!nums.length) {
          logs.push('Empty vector');
          return null;
        }
        const min = nums[0];
        const q1 = nums[Math.floor(nums.length * 0.25)];
        const med = nums[Math.floor(nums.length * 0.5)];
        const avg = Number((nums.reduce((a, b) => a + b, 0) / nums.length).toFixed(2));
        const q3 = nums[Math.floor(nums.length * 0.75)];
        const max = nums[nums.length - 1];
        const summaryLine = `Min: ${min}  |  1st Qu: ${q1}  |  Median: ${med}  |  Mean: ${avg}  |  3rd Qu: ${q3}  |  Max: ${max}`;
        logs.push(summaryLine);
        return summaryLine;
      }
      case 'print':
      case 'cat': {
        const line = args.map(formatRValue).join(' ');
        logs.push(line);
        return line;
      }
      // ========== LIVE SQLITE & DBI / RSQLite BRIDGE ==========
      case 'SQLite':
      case 'RSQLite':
        return 'SQLiteDriver';
      case 'dbConnect': {
        const target = String(args[1] ?? ':memory:');
        return `SQLiteConnection<${target}>`;
      }
      case 'dbDisconnect':
        return true;
      case 'dbListTables': {
        if (!db) throw new Error('SQLite database not ready');
        return db.getSchemaMetadata().map((m) => m.name);
      }
      case 'dbReadTable': {
        const tableName = String(args[1] ?? args[0] ?? 'crops');
        if (!db) throw new Error('SQLite database not ready');
        const data = db.getTableAsObjects(tableName);
        return { __df: true, df: data };
      }
      case 'dbGetQuery': {
        const query = String(args[1] ?? args[0] ?? '');
        if (!db) throw new Error('SQLite database not ready');
        const res = db.executeSingle(query);
        sqlResults.push(res);
        if (res.error) throw new Error(`SQL error in dbGetQuery(): ${res.error}`);
        const rows = res.rows.map((r) => {
          const obj: Record<string, string | number | null> = {};
          res.columns.forEach((c, idx) => {
            obj[c] = r[idx];
          });
          return obj;
        });
        return { __df: true, df: { columns: res.columns, rows } };
      }
      case 'dbExecute': {
        const query = String(args[1] ?? args[0] ?? '');
        if (!db) throw new Error('SQLite database not ready');
        const res = db.executeSingle(query);
        sqlResults.push(res);
        if (res.error) throw new Error(`SQL error in dbExecute(): ${res.error}`);
        return res.changes;
      }
      case 'farm_table': {
        const tableName = String(args[0] ?? 'crops');
        if (!db) throw new Error('SQLite database not ready');
        const data = db.getTableAsObjects(tableName);
        return { __df: true, df: data };
      }
      case 'farm_sql': {
        const query = String(args[0] ?? '');
        if (!db) throw new Error('SQLite database not ready');
        const res = db.executeSingle(query);
        sqlResults.push(res);
        if (res.error) throw new Error(`SQL error in farm_sql(): ${res.error}`);
        const rows = res.rows.map((r) => {
          const obj: Record<string, string | number | null> = {};
          res.columns.forEach((c, idx) => {
            obj[c] = r[idx];
          });
          return obj;
        });
        return { __df: true, df: { columns: res.columns, rows } };
      }
      case 'harvest': {
        const res = applyDroneAction(simState, { type: 'harvest' }, 'r');
        simState = res.state;
        actions.push({ type: 'harvest' });
        return res.ok;
      }
      case 'till': {
        const res = applyDroneAction(simState, { type: 'till' }, 'r');
        simState = res.state;
        actions.push({ type: 'till' });
        return res.ok;
      }
      case 'plant': {
        const crop = String(args[0] ?? 'Grass') as CropId;
        const res = applyDroneAction(simState, { type: 'plant', crop }, 'r');
        simState = res.state;
        actions.push({ type: 'plant', crop });
        return res.ok;
      }
      case 'move': {
        const dir = String(args[0] ?? 'North') as Direction;
        const res = applyDroneAction(simState, { type: 'move', direction: dir }, 'r');
        simState = res.state;
        actions.push({ type: 'move', direction: dir });
        return res.ok;
      }
      case 'can_harvest': {
        const tile = getTileAt(simState, simState.drone.x, simState.drone.y);
        return Boolean(tile && tile.growth >= 100);
      }

      // ========== RSTUDIO PLOTTING ENGINE ==========
      case 'barplot': {
        const values = toNumArray(args[0]);
        const labels = named['names.arg']
          ? toStrArray(named['names.arg'])
          : values.map((_, i) => `#${i + 1}`);
        const points: RPlotSeriesPoint[] = values.map((y, i) => ({
          label: labels[i] ?? `#${i + 1}`,
          x: i + 1,
          y,
        }));
        const plot: RPlotSpec = {
          id: `plot-${plots.length + 1}-${Date.now()}`,
          type: 'bar',
          title: String(named.main ?? 'Barplot'),
          xlab: String(named.xlab ?? ''),
          ylab: String(named.ylab ?? 'Value'),
          color: String(named.col ?? '#2563EB'),
          points,
          timestamp: nowTime(),
        };
        plots.push(plot);
        logs.push(`[RStudio Plot] Rendered barplot: "${plot.title}" (${points.length} bars)`);
        return null;
      }
      case 'plot': {
        const xs = toNumArray(args[0]);
        const ys = args[1] !== undefined ? toNumArray(args[1]) : xs;
        const xSeries = args[1] !== undefined ? xs : ys.map((_, i) => i + 1);
        const typeFlag = String(named.type ?? 'p');
        const plotType: RPlotSpec['type'] = typeFlag === 'l' ? 'line' : typeFlag === 'b' ? 'both' : 'scatter';
        const n = Math.min(xSeries.length, ys.length);
        const points: RPlotSeriesPoint[] = [];
        for (let i = 0; i < n; i++) {
          points.push({ label: `${xSeries[i]}`, x: xSeries[i], y: ys[i] });
        }
        const plot: RPlotSpec = {
          id: `plot-${plots.length + 1}-${Date.now()}`,
          type: plotType,
          title: String(named.main ?? 'Scatter Plot'),
          xlab: String(named.xlab ?? rawPositional[0] ?? 'x'),
          ylab: String(named.ylab ?? rawPositional[1] ?? 'y'),
          color: String(named.col ?? '#16A34A'),
          points,
          timestamp: nowTime(),
        };
        plots.push(plot);
        logs.push(`[RStudio Plot] Rendered plot(${typeFlag}): "${plot.title}" (${points.length} points)`);
        return null;
      }
      case 'hist': {
        const nums = toNumArray(args[0]);
        const breaks = Math.max(3, Math.min(12, Number(named.breaks ?? 5)));
        const min = Math.min(...nums);
        const max = Math.max(...nums);
        const width = max === min ? 1 : (max - min) / breaks;
        const bins = Array.from({ length: breaks }, (_, idx) => {
          const lo = min + idx * width;
          const hi = lo + width;
          const count = nums.filter((v) => (idx === breaks - 1 ? v >= lo && v <= hi : v >= lo && v < hi)).length;
          return {
            label: `${lo.toFixed(0)}–${hi.toFixed(0)}`,
            x: idx + 1,
            y: count,
          };
        });
        const plot: RPlotSpec = {
          id: `plot-${plots.length + 1}-${Date.now()}`,
          type: 'hist',
          title: String(named.main ?? 'Histogram'),
          xlab: String(named.xlab ?? rawPositional[0] ?? 'Values'),
          ylab: String(named.ylab ?? 'Frequency'),
          color: String(named.col ?? '#0284C7'),
          points: bins,
          timestamp: nowTime(),
        };
        plots.push(plot);
        logs.push(`[RStudio Plot] Rendered histogram: "${plot.title}" (${breaks} bins)`);
        return null;
      }
      case 'boxplot': {
        const nums = [...toNumArray(args[0])].sort((a, b) => a - b);
        if (nums.length) {
          const q = (p: number) => nums[Math.min(nums.length - 1, Math.floor(nums.length * p))];
          const plot: RPlotSpec = {
            id: `plot-${plots.length + 1}-${Date.now()}`,
            type: 'box',
            title: String(named.main ?? 'Boxplot'),
            xlab: String(named.xlab ?? ''),
            ylab: String(named.ylab ?? rawPositional[0] ?? 'Distribution'),
            color: String(named.col ?? '#7C3AED'),
            points: [],
            boxStats: [
              {
                label: rawPositional[0] ?? 'Series',
                min: nums[0],
                q1: q(0.25),
                median: q(0.5),
                q3: q(0.75),
                max: nums[nums.length - 1],
              },
            ],
            timestamp: nowTime(),
          };
          plots.push(plot);
          logs.push(`[RStudio Plot] Rendered boxplot: "${plot.title}"`);
        }
        return null;
      }
      case 'ggplot': {
        const dfVal = args[0];
        const aesPair = Array.isArray(args[1]) ? (args[1] as string[]) : ['', ''];
        if (!isDataFrame(dfVal)) throw new Error('ggplot() first argument must be a data.frame');
        return {
          __ggplot: true,
          df: dfVal.df,
          xCol: aesPair[0] || dfVal.df.columns[0] || '',
          yCol: aesPair[1] || dfVal.df.columns[1] || '',
          geom: 'bar',
          color: '#F6821F',
          title: `${aesPair[1]} by ${aesPair[0]}`,
          xlab: aesPair[0],
          ylab: aesPair[1],
        };
      }
      case 'geom_bar':
      case 'geom_col':
        return { __geom: true, geom: 'bar', color: named.fill ? String(named.fill) : named.color ? String(named.color) : undefined };
      case 'geom_line':
        return { __geom: true, geom: 'line', color: named.color ? String(named.color) : undefined };
      case 'geom_point':
        return { __geom: true, geom: 'point', color: named.color ? String(named.color) : undefined };
      case 'geom_area':
        return { __geom: true, geom: 'area', color: named.fill ? String(named.fill) : undefined };
      case 'labs':
        return {
          __labs: true,
          title: named.title ? String(named.title) : undefined,
          subtitle: named.subtitle ? String(named.subtitle) : undefined,
          x: named.x ? String(named.x) : undefined,
          y: named.y ? String(named.y) : undefined,
        };
      default:
        throw new Error(`could not find function "${name}"`);
    }
  }

  try {
    const statements = groupStatements(source);
    for (const stmt of statements) {
      const val = evalExpr(stmt);
      // If a ggplot expression was evaluated at top-level, emit it as an RStudio Plot!
      if (isGgplot(val)) {
        const points: RPlotSeriesPoint[] = val.df.rows.map((row, idx) => ({
          label: String(row[val.xCol] ?? idx + 1),
          x: typeof row[val.xCol] === 'number' ? Number(row[val.xCol]) : idx + 1,
          y: Number(row[val.yCol] ?? 0),
        }));
        const plotType: RPlotSpec['type'] =
          val.geom === 'point' ? 'scatter' : val.geom === 'line' ? 'line' : val.geom === 'area' ? 'area' : 'bar';
        const plot: RPlotSpec = {
          id: `plot-${plots.length + 1}-${Date.now()}`,
          type: plotType,
          title: val.title,
          xlab: val.xlab,
          ylab: val.ylab,
          color: val.color,
          points,
          timestamp: nowTime(),
        };
        plots.push(plot);
        logs.push(`[RStudio ggplot2] Rendered ${val.geom} chart: "${plot.title}" (${points.length} obs)`);
      } else if (
        !stmt.includes('<-') &&
        !stmt.startsWith('print(') &&
        !stmt.startsWith('cat(') &&
        !stmt.startsWith('summary(') &&
        !stmt.startsWith('barplot(') &&
        !stmt.startsWith('plot(') &&
        !stmt.startsWith('hist(') &&
        !stmt.startsWith('boxplot(') &&
        val !== null &&
        val !== undefined
      ) {
        logs.push(`[1] ${formatRValue(val)}`);
      }
    }

    const rEnv = buildEnvSnapshot(env);
    return {
      result: {
        language: 'r',
        logs,
        actions,
        sqlResults: sqlResults.length > 0 ? sqlResults : undefined,
        rPlots: plots,
        rEnv,
      },
      envMap: env,
    };
  } catch (err) {
    return {
      result: {
        language: 'r',
        logs,
        actions,
        sqlResults: sqlResults.length > 0 ? sqlResults : undefined,
        rPlots: plots,
        rEnv: buildEnvSnapshot(env),
        error: err instanceof Error ? err.message : String(err),
      },
      envMap: env,
    };
  }
}

function buildEnvSnapshot(env: Map<string, RValue>): REnvVariable[] {
  const vars: REnvVariable[] = [];
  for (const [name, val] of env.entries()) {
    if (isDataFrame(val)) {
      vars.push({
        name,
        kind: 'data.frame',
        dimensions: `${val.df.rows.length} obs. of ${val.df.columns.length} variables`,
        summary: val.df.columns.slice(0, 4).join(', '),
        dataFrame: val.df,
      });
    } else if (isLm(val)) {
      vars.push({
        name,
        kind: 'lm',
        dimensions: `List (R² = ${val.rSquared})`,
        summary: `${val.formula}: y = ${val.intercept} + ${val.slope}x`,
      });
    } else if (Array.isArray(val)) {
      const firstType = typeof val[0] === 'string' ? 'chr' : 'num';
      vars.push({
        name,
        kind: 'vector',
        dimensions: `${firstType} [1:${val.length}]`,
        summary: val.slice(0, 6).join(', ') + (val.length > 6 ? ', ...' : ''),
      });
    } else {
      const kind = typeof val === 'number' ? 'numeric' : typeof val === 'boolean' ? 'logical' : 'character';
      vars.push({
        name,
        kind,
        dimensions: '1 value',
        summary: String(val),
      });
    }
  }
  return vars;
}

function vectorizedBinary(a: RValue, b: RValue, fn: (x: number, y: number) => number): RValue {
  if (Array.isArray(a) && Array.isArray(b)) {
    const len = Math.max(a.length, b.length);
    return Array.from({ length: len }, (_, i) => fn(Number(a[i % a.length]), Number(b[i % b.length])));
  }
  if (Array.isArray(a)) return a.map((x) => fn(Number(x), Number(b)));
  if (Array.isArray(b)) return b.map((y) => fn(Number(a), Number(y)));
  return fn(Number(a), Number(b));
}

function findTopLevelSingleEquals(str: string): number {
  let paren = 0;
  let inS = false;
  let inD = false;
  for (let i = 0; i < str.length; i++) {
    const ch = str[i];
    if (ch === "'" && !inD) inS = !inS;
    else if (ch === '"' && !inS) inD = !inD;
    else if (!inS && !inD) {
      if (ch === '(') paren++;
      else if (ch === ')') paren--;
      else if (ch === '=' && paren === 0 && str[i - 1] !== '=' && str[i + 1] !== '=' && str[i - 1] !== '!' && str[i - 1] !== '<' && str[i - 1] !== '>') {
        return i;
      }
    }
  }
  return -1;
}

function formatRValue(val: RValue): string {
  if (val === null || val === undefined) return 'NULL';
  if (isDataFrame(val)) {
    return `<data.frame: ${val.df.rows.length} rows x ${val.df.columns.length} cols [${val.df.columns.join(', ')}]>`;
  }
  if (isLm(val)) {
    return `lm(${val.formula}) -> Intercept: ${val.intercept}, Slope: ${val.slope}, R²: ${val.rSquared}`;
  }
  if (Array.isArray(val)) return val.join(' ');
  return String(val);
}
