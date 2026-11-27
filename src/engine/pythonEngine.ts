import { CropId, Direction, DroneAction, GameState, ResourceId, ScriptExecutionResult } from '../types/game';
import { applyDroneAction, cloneGameState, getCropCurrentYield, getTileAt } from './farmSimulation';

/**
 * Lightweight Python runner matching The Farmer Was Replaced base game API.
 */
export function executePythonScript(source: string, initialState: GameState): ScriptExecutionResult {
  const logs: string[] = [];
  const actions: DroneAction[] = [];
  let simState = cloneGameState(initialState);
  const env: Record<string, unknown> = {
    North: 'North',
    South: 'South',
    East: 'East',
    West: 'West',
    Entities: {
      Grass: 'Grass',
      Bush: 'Bush',
      Tree: 'Tree',
      Carrot: 'Carrot',
      Pumpkin: 'Pumpkin',
      Sunflower: 'Sunflower',
      Cactus: 'Cactus',
      Dinosaur: 'Dinosaur',
    },
    Grounds: { Grassland: 'Grassland', Soil: 'Soil' },
    Items: {
      Hay: 'Hay',
      Wood: 'Wood',
      Carrot: 'Carrot',
      Pumpkin: 'Pumpkin',
      Power: 'Power',
      Cactus: 'Cactus',
      Gold: 'Gold',
      Water: 'Water',
    },
    True: true,
    False: false,
  };

  const rawLines = source.split('\n');
  interface Line {
    indent: number;
    text: string;
  }
  const lines: Line[] = [];
  for (const r of rawLines) {
    const stripped = r.replace(/#.*$/, '');
    if (!stripped.trim()) continue;
    const indent = stripped.length - stripped.trimStart().length;
    lines.push({ indent, text: stripped.trim() });
  }

  let steps = 0;
  const MAX_STEPS = 2500;

  function evalExpr(exprStr: string): unknown {
    const e = exprStr.trim();
    if ((e.startsWith('"') && e.endsWith('"')) || (e.startsWith("'") && e.endsWith("'"))) {
      return e.slice(1, -1);
    }
    if (/^-?\d+(\.\d+)?$/.test(e)) return Number(e);
    if (e === 'True') return true;
    if (e === 'False') return false;

    // Comparisons
    for (const op of ['!=', '==', '<=', '>=', '<', '>'] as const) {
      const idx = e.indexOf(op);
      if (idx > 0) {
        const l = evalExpr(e.slice(0, idx));
        const r = evalExpr(e.slice(idx + op.length));
        if (op === '==') return l === r;
        if (op === '!=') return l !== r;
        if (op === '<') return Number(l) < Number(r);
        if (op === '>') return Number(l) > Number(r);
        if (op === '<=') return Number(l) <= Number(r);
        if (op === '>=') return Number(l) >= Number(r);
      }
    }

    // Addition / subtraction
    const plusIdx = e.lastIndexOf('+');
    if (plusIdx > 0) {
      const l = evalExpr(e.slice(0, plusIdx));
      const r = evalExpr(e.slice(plusIdx + 1));
      return typeof l === 'string' || typeof r === 'string' ? String(l) + String(r) : Number(l) + Number(r);
    }
    const minusIdx = e.lastIndexOf('-');
    if (minusIdx > 0) {
      return Number(evalExpr(e.slice(0, minusIdx))) - Number(evalExpr(e.slice(minusIdx + 1)));
    }

    // Function calls
    const call = e.match(/^([a-zA-Z_][a-zA-Z0-9_]*)\((.*)\)$/);
    if (call) {
      const fn = call[1];
      const args = call[2].trim() ? splitArgs(call[2]).map(evalExpr) : [];
      switch (fn) {
        case 'harvest': {
          const res = applyDroneAction(simState, { type: 'harvest' }, 'python');
          simState = res.state;
          actions.push({ type: 'harvest' });
          return res.ok;
        }
        case 'till': {
          const res = applyDroneAction(simState, { type: 'till' }, 'python');
          simState = res.state;
          actions.push({ type: 'till' });
          return res.ok;
        }
        case 'plant': {
          const crop = String(args[0] ?? 'Grass') as CropId;
          const res = applyDroneAction(simState, { type: 'plant', crop }, 'python');
          simState = res.state;
          actions.push({ type: 'plant', crop });
          return res.ok;
        }
        case 'move': {
          const direction = String(args[0] ?? 'North') as Direction;
          const res = applyDroneAction(simState, { type: 'move', direction }, 'python');
          simState = res.state;
          actions.push({ type: 'move', direction });
          return res.ok;
        }
        case 'can_harvest': {
          const tile = getTileAt(simState, simState.drone.x, simState.drone.y);
          return Boolean(tile && tile.growth >= 100);
        }
        case 'get_world_size':
          return simState.gridSize;
        case 'get_pos_x':
          return simState.drone.x;
        case 'get_pos_y':
          return simState.drone.y;
        case 'get_ground_type':
          return getTileAt(simState, simState.drone.x, simState.drone.y)?.ground ?? 'Grassland';
        case 'get_entity_type':
          return getTileAt(simState, simState.drone.x, simState.drone.y)?.crop ?? 'Grass';
        case 'num_items':
          return simState.resources[String(args[0]) as ResourceId] ?? 0;
        case 'get_yield':
          return getCropCurrentYield(String(args[0]) as CropId, simState.unlockedUpgrades);
        case 'print':
          logs.push(args.map((a) => String(a)).join(' '));
          return null;
        case 'range': {
          const n = Number(args[0] ?? 0);
          return Array.from({ length: n }, (_, idx) => idx);
        }
      }
    }

    // Dotted access (Entities.Carrot)
    if (e.includes('.')) {
      const [root, prop] = e.split('.');
      const obj = env[root] as Record<string, unknown> | undefined;
      if (obj && prop in obj) return obj[prop];
    }

    if (e in env) return env[e];
    throw new Error(`Python NameError: '${e}' is not defined`);
  }

  function execBlock(startIdx: number, endIdx: number, baseIndent: number): void {
    let i = startIdx;
    while (i < endIdx) {
      steps++;
      if (steps > MAX_STEPS) throw new Error('Python execution step limit reached');
      const line = lines[i];
      if (line.indent < baseIndent) break;

      if (line.text.startsWith('for ')) {
        const m = line.text.match(/^for\s+([a-zA-Z_][a-zA-Z0-9_]*)\s+in\s+(.+):$/);
        if (!m) throw new Error(`Invalid for loop: ${line.text}`);
        const iter = evalExpr(m[2]) as unknown[];
        const bodyStart = i + 1;
        let bodyEnd = bodyStart;
        while (bodyEnd < endIdx && lines[bodyEnd].indent > line.indent) bodyEnd++;
        for (const item of iter) {
          env[m[1]] = item;
          execBlock(bodyStart, bodyEnd, lines[bodyStart]?.indent ?? line.indent + 2);
        }
        i = bodyEnd;
        continue;
      }

      if (line.text.startsWith('if ')) {
        const condStr = line.text.slice(3, -1).trim();
        const bodyStart = i + 1;
        let bodyEnd = bodyStart;
        while (bodyEnd < endIdx && lines[bodyEnd].indent > line.indent) bodyEnd++;
        let elseStart = -1;
        let elseEnd = bodyEnd;
        if (bodyEnd < endIdx && lines[bodyEnd].indent === line.indent && lines[bodyEnd].text === 'else:') {
          elseStart = bodyEnd + 1;
          elseEnd = elseStart;
          while (elseEnd < endIdx && lines[elseEnd].indent > line.indent) elseEnd++;
        }
        if (evalExpr(condStr)) {
          execBlock(bodyStart, bodyEnd, lines[bodyStart]?.indent ?? line.indent + 2);
        } else if (elseStart !== -1) {
          execBlock(elseStart, elseEnd, lines[elseStart]?.indent ?? line.indent + 2);
        }
        i = elseEnd;
        continue;
      }

      const assign = line.text.match(/^([a-zA-Z_][a-zA-Z0-9_]*)\s*=\s*(.+)$/);
      if (assign && !line.text.includes('==')) {
        env[assign[1]] = evalExpr(assign[2]);
      } else {
        evalExpr(line.text);
      }
      i++;
    }
  }

  try {
    execBlock(0, lines.length, 0);
    return { language: 'python', logs, actions };
  } catch (err) {
    return {
      language: 'python',
      logs,
      actions,
      error: err instanceof Error ? err.message : String(err),
    };
  }
}

function splitArgs(s: string): string[] {
  const out: string[] = [];
  let cur = '';
  let depth = 0;
  let inS = false;
  let inD = false;
  for (let i = 0; i < s.length; i++) {
    const ch = s[i];
    if (ch === "'" && !inD) inS = !inS;
    else if (ch === '"' && !inS) inD = !inD;
    else if (!inS && !inD) {
      if (ch === '(') depth++;
      if (ch === ')') depth--;
      if (ch === ',' && depth === 0) {
        out.push(cur.trim());
        cur = '';
        continue;
      }
    }
    cur += ch;
  }
  if (cur.trim()) out.push(cur.trim());
  return out;
}
