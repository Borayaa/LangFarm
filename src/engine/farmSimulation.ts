import { CROP_MAP, UPGRADE_NODES } from '../data/gameData';
import {
  CropId,
  Direction,
  DroneAction,
  FarmTile,
  GameState,
  Language,
  ResourceId,
} from '../types/game';

export function getCropCurrentYield(cropId: CropId, unlockedUpgrades: Record<string, number>): number {
  const def = CROP_MAP[cropId];
  if (!def) return 1;
  const level = unlockedUpgrades[def.upgradeId] ?? 0;
  return level > 0 ? def.upgradedYield : def.baseYield;
}

export function getTileAt(state: GameState, x: number, y: number): FarmTile | undefined {
  return state.tiles.find((t) => t.x === x && t.y === y);
}

export function canAffordCrop(state: GameState, cropId: CropId): boolean {
  const def = CROP_MAP[cropId];
  if (!def) return false;
  return def.costs.every((cost) => (state.resources[cost.resource] ?? 0) >= cost.amount);
}

export function cloneGameState(state: GameState): GameState {
  return {
    ...state,
    tiles: state.tiles.map((t) => ({ ...t })),
    drone: { ...state.drone },
    resources: { ...state.resources },
    totalHarvested: { ...state.totalHarvested },
    unlockedUpgrades: { ...state.unlockedUpgrades },
    harvestLog: [...state.harvestLog],
  };
}

export function applyDroneAction(
  prevState: GameState,
  action: DroneAction,
  language: Language = 'java'
): { state: GameState; note: string; ok: boolean } {
  const state = cloneGameState(prevState);
  const { gridSize } = state;

  if (action.type === 'move') {
    const dir: Direction = action.direction;
    let nx = state.drone.x;
    let ny = state.drone.y;
    if (dir === 'North') ny = (ny - 1 + gridSize) % gridSize;
    if (dir === 'South') ny = (ny + 1) % gridSize;
    if (dir === 'East') nx = (nx + 1) % gridSize;
    if (dir === 'West') nx = (nx - 1 + gridSize) % gridSize;
    state.drone.x = nx;
    state.drone.y = ny;
    state.drone.lastAction = `Moved ${dir} to (${nx}, ${ny})`;
    state.tick += 1;
    advanceTilesGrowth(state, 12);
    return { state, note: state.drone.lastAction, ok: true };
  }

  const tile = getTileAt(state, state.drone.x, state.drone.y);
  if (!tile) {
    return { state, note: 'Invalid tile coordinate', ok: false };
  }

  if (action.type === 'till') {
    tile.ground = tile.ground === 'Grassland' ? 'Soil' : 'Grassland';
    if (tile.ground === 'Grassland') {
      tile.crop = 'Grass';
      tile.growth = 40;
    }
    state.drone.lastAction = `Tilled (${tile.x}, ${tile.y}) to ${tile.ground}`;
    state.tick += 1;
    return { state, note: state.drone.lastAction, ok: true };
  }

  if (action.type === 'use_water') {
    if (state.resources.Water <= 0) {
      state.drone.lastAction = 'Out of Water';
      return { state, note: 'Out of Water', ok: false };
    }
    state.resources.Water -= 1;
    tile.water = Math.min(1, Number((tile.water + 0.35).toFixed(2)));
    tile.growth = Math.min(100, tile.growth + 25);
    state.drone.lastAction = `Watered (${tile.x}, ${tile.y})`;
    state.tick += 1;
    return { state, note: state.drone.lastAction, ok: true };
  }

  if (action.type === 'plant') {
    const def = CROP_MAP[action.crop];
    if (!def) return { state, note: `Unknown crop ${action.crop}`, ok: false };

    if (def.requiresTilled && tile.ground !== 'Soil') {
      state.drone.lastAction = `Cannot plant ${def.name} on Grassland (till first)`;
      return { state, note: state.drone.lastAction, ok: false };
    }

    if (!canAffordCrop(state, action.crop)) {
      const req = def.costs.map((c) => `${c.amount} ${c.resource}`).join(' + ');
      state.drone.lastAction = `Need ${req} to plant ${def.name}`;
      return { state, note: state.drone.lastAction, ok: false };
    }

    for (const cost of def.costs) {
      state.resources[cost.resource] -= cost.amount;
    }

    tile.crop = action.crop;
    tile.growth = 20;
    tile.petals = action.crop === 'Sunflower' ? 7 + ((state.tick + tile.x * 3 + tile.y) % 9) : 0;
    state.drone.lastAction = `Planted ${def.name} at (${tile.x}, ${tile.y})`;
    state.tick += 1;
    return { state, note: state.drone.lastAction, ok: true };
  }

  if (action.type === 'harvest') {
    if (tile.growth < 100) {
      state.drone.lastAction = `${tile.crop} at (${tile.x}, ${tile.y}) is only ${tile.growth}% grown`;
      return { state, note: state.drone.lastAction, ok: false };
    }

    const def = CROP_MAP[tile.crop];
    const yieldAmount = getCropCurrentYield(tile.crop, state.unlockedUpgrades);
    const res: ResourceId = def.yieldResource;

    state.resources[res] = (state.resources[res] ?? 0) + yieldAmount;
    state.totalHarvested[res] = (state.totalHarvested[res] ?? 0) + yieldAmount;

    state.tick += 1;
    const nextLogId = state.harvestLog.length > 0 ? state.harvestLog[state.harvestLog.length - 1].id + 1 : 1;
    state.harvestLog.push({
      id: nextLogId,
      tick: state.tick,
      crop: tile.crop,
      resource: res,
      amount: yieldAmount,
      x: tile.x,
      y: tile.y,
      language,
    });
    if (state.harvestLog.length > 60) {
      state.harvestLog = state.harvestLog.slice(-60);
    }

    // After harvest, grassland regrows Grass naturally; Soil waits for planting
    if (tile.ground === 'Grassland') {
      tile.crop = 'Grass';
      tile.growth = 35;
    } else {
      tile.growth = 15;
    }

    state.drone.lastAction = `Harvested +${yieldAmount} ${res} from ${def.name}`;
    return { state, note: state.drone.lastAction, ok: true };
  }

  return { state, note: 'No-op', ok: false };
}

export function advanceTilesGrowth(state: GameState, baseBoost = 25): void {
  for (const tile of state.tiles) {
    if (tile.growth < 100) {
      const def = CROP_MAP[tile.crop];
      const speedFactor = def ? Math.max(0.4, 3 / def.growthTicks) : 1;
      const waterBonus = 1 + tile.water * 0.6;
      tile.growth = Math.min(100, Math.round(tile.growth + baseBoost * speedFactor * waterBonus));
    }
  }
}

export function stepFarmGrowth(prevState: GameState): GameState {
  const state = cloneGameState(prevState);
  state.tick += 1;
  advanceTilesGrowth(state, 35);
  state.drone.lastAction = `Advanced growth tick #${state.tick}`;
  return state;
}

export function unlockUpgradeNode(
  prevState: GameState,
  upgradeId: string,
  ignoreCosts = false
): { state: GameState; ok: boolean; message: string } {
  const node = UPGRADE_NODES.find((n) => n.id === upgradeId);
  if (!node) return { state: prevState, ok: false, message: 'Upgrade not found' };

  const currentLevel = prevState.unlockedUpgrades[upgradeId] ?? 0;
  if (currentLevel >= node.maxLevel) {
    return { state: prevState, ok: false, message: `${node.name} is already maxed` };
  }

  if (node.prerequisiteId && !(prevState.unlockedUpgrades[node.prerequisiteId] > 0) && !ignoreCosts) {
    const prereq = UPGRADE_NODES.find((n) => n.id === node.prerequisiteId);
    return {
      state: prevState,
      ok: false,
      message: `Requires ${prereq?.name ?? node.prerequisiteId} first`,
    };
  }

  const effectiveCost = node.costAmount * (currentLevel + 1);
  if (!ignoreCosts && (prevState.resources[node.costResource] ?? 0) < effectiveCost) {
    return {
      state: prevState,
      ok: false,
      message: `Need ${effectiveCost} ${node.costResource} (have ${prevState.resources[node.costResource] ?? 0})`,
    };
  }

  const state = cloneGameState(prevState);
  if (!ignoreCosts) {
    state.resources[node.costResource] -= effectiveCost;
  }
  state.unlockedUpgrades[upgradeId] = currentLevel + 1;

  // Special effect: Expand Farm Grid
  if (upgradeId === 'expand_farm') {
    const newSize = Math.min(7, state.gridSize + 1);
    if (newSize > state.gridSize) {
      for (let y = 0; y < newSize; y++) {
        for (let x = 0; x < newSize; x++) {
          if (!state.tiles.some((t) => t.x === x && t.y === y)) {
            state.tiles.push({
              x,
              y,
              ground: 'Grassland',
              crop: 'Grass',
              growth: 100,
              water: 0.4,
              petals: 0,
              companion: 'Bush',
            });
          }
        }
      }
      state.gridSize = newSize;
    }
  }

  state.drone.lastAction = `Unlocked ${node.name}`;
  return { state, ok: true, message: `Unlocked ${node.name}` };
}
