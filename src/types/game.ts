export type Language = 'python' | 'java' | 'r' | 'sql';

export type CropId =
  | 'Grass'
  | 'Bush'
  | 'Tree'
  | 'Carrot'
  | 'Pumpkin'
  | 'Sunflower'
  | 'Cactus'
  | 'Dinosaur';

export type ResourceId =
  | 'Hay'
  | 'Wood'
  | 'Carrot'
  | 'Pumpkin'
  | 'Power'
  | 'Cactus'
  | 'Gold'
  | 'Water';

export type GroundType = 'Grassland' | 'Soil';

export type Direction = 'North' | 'South' | 'East' | 'West';

export interface PlantingCost {
  resource: ResourceId;
  amount: number;
}

export interface CropDefinition {
  id: CropId;
  name: string;
  yieldResource: ResourceId;
  baseYield: number;
  upgradedYield: number;
  upgradeId: string;
  growthTicks: number;
  requiresTilled: boolean;
  costs: PlantingCost[];
  mechanic: string;
  color: string;
  accentColor: string;
}

export interface FarmTile {
  x: number;
  y: number;
  ground: GroundType;
  crop: CropId;
  growth: number; // 0..100
  water: number; // 0..1
  petals: number; // 7..15 for Sunflower, 0 otherwise
  companion: CropId | null;
}

export interface DroneState {
  x: number;
  y: number;
  lastAction: string;
  energy: number;
}

export type UpgradeTrack = 'farm' | 'java' | 'r' | 'sql';

export interface UpgradeNode {
  id: string;
  name: string;
  track: UpgradeTrack;
  tier: number;
  maxLevel: number;
  costResource: ResourceId;
  costAmount: number;
  prerequisiteId: string | null;
  effectSummary: string;
  syntaxUnlocked: string;
}

export interface HarvestLogEntry {
  id: number;
  tick: number;
  crop: CropId;
  resource: ResourceId;
  amount: number;
  x: number;
  y: number;
  language: Language;
}

export interface GameState {
  gridSize: number;
  tick: number;
  tiles: FarmTile[];
  drone: DroneState;
  resources: Record<ResourceId, number>;
  totalHarvested: Record<ResourceId, number>;
  unlockedUpgrades: Record<string, number>; // upgradeId -> level (0 = locked)
  harvestLog: HarvestLogEntry[];
}

export interface CodeFile {
  id: string;
  name: string;
  language: Language;
  content: string;
}

export type FloatingWindowId =
  | 'editor'
  | 'sqlStudio'
  | 'rStudio'
  | 'upgrades'
  | 'info'
  | 'linuxGuide';

export interface WindowState {
  id: FloatingWindowId;
  title: string;
  open: boolean;
  minimized: boolean;
  x: number;
  y: number;
  width: number;
  height: number;
  zIndex: number;
}

export interface SqlQueryResult {
  sql: string;
  columns: string[];
  rows: (string | number | null)[][];
  rowCount: number;
  executionMs: number;
  changes: number;
  statementType: 'SELECT' | 'PRAGMA' | 'DML' | 'DDL' | 'META';
  error?: string;
}

export interface SqlTableColumn {
  cid: number;
  name: string;
  type: string;
  notnull: boolean;
  pk: boolean;
  defaultValue: string | null;
}

export interface SqlForeignKey {
  fromColumn: string;
  toTable: string;
  toColumn: string;
}

export interface SqlTableMeta {
  name: string;
  type: 'table' | 'view';
  rowCount: number;
  columns: SqlTableColumn[];
  foreignKeys: SqlForeignKey[];
  sql: string;
}

export type RPlotType = 'bar' | 'scatter' | 'line' | 'both' | 'hist' | 'box' | 'area';

export interface RPlotSeriesPoint {
  label: string;
  x: number;
  y: number;
  group?: string;
}

export interface RPlotSpec {
  id: string;
  type: RPlotType;
  title: string;
  subtitle?: string;
  xlab: string;
  ylab: string;
  color: string;
  points: RPlotSeriesPoint[];
  regression?: { slope: number; intercept: number; rSquared: number };
  boxStats?: { label: string; min: number; q1: number; median: number; q3: number; max: number }[];
  timestamp: string;
}

export interface RDataFrame {
  columns: string[];
  rows: Record<string, string | number | boolean | null>[];
}

export interface REnvVariable {
  name: string;
  kind: 'numeric' | 'character' | 'logical' | 'vector' | 'data.frame' | 'function' | 'lm';
  summary: string;
  dimensions: string;
  dataFrame?: RDataFrame;
}

export type DroneAction =
  | { type: 'move'; direction: Direction }
  | { type: 'till' }
  | { type: 'plant'; crop: CropId }
  | { type: 'harvest' }
  | { type: 'use_water' };

export interface ScriptExecutionResult {
  language: Language;
  logs: string[];
  actions: DroneAction[];
  error?: string;
  javaStats?: {
    classes: string[];
    interfaces: string[];
    objectsCreated: number;
  };
  rPlots?: RPlotSpec[];
  rEnv?: REnvVariable[];
  sqlResults?: SqlQueryResult[];
}
