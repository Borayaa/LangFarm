import { useState } from 'react';
import { RefreshCw, Sprout, Droplets, Shovel, Scissors } from 'lucide-react';
import { CROP_MAP } from '../data/gameData';
import { CropId, FarmTile, GameState, ResourceId } from '../types/game';
import { getCropCurrentYield } from '../engine/farmSimulation';

interface FarmCanvasProps {
  gameState: GameState;
  onAdvanceGrowth: () => void;
  onResetFarm: () => void;
  onManualAction: (action: 'harvest' | 'till' | 'water', x: number, y: number) => void;
}

const DISPLAY_RESOURCES: ResourceId[] = ['Hay', 'Wood', 'Carrot', 'Pumpkin', 'Power', 'Cactus', 'Gold'];

function CropGlyph({ crop, ready, petals }: { crop: CropId; ready: boolean; petals: number }) {
  const opacity = ready ? 1 : 0.65;
  switch (crop) {
    case 'Grass':
      return (
        <svg viewBox="0 0 36 36" className="w-8 h-8" style={{ opacity }} aria-hidden="true">
          <path d="M11 28 C10 20 8 15 6 11 C11 14 14 19 15 28 Z" fill="#65B756" />
          <path d="M17 28 C17 17 18 11 19 7 C21 13 22 19 21 28 Z" fill="#86EFAC" />
          <path d="M23 28 C25 20 27 16 30 12 C28 19 26 23 25 28 Z" fill="#4D9A43" />
        </svg>
      );
    case 'Bush':
      return (
        <svg viewBox="0 0 36 36" className="w-8 h-8" style={{ opacity }} aria-hidden="true">
          <circle cx="13" cy="21" r="7" fill="#2D6A4F" />
          <circle cx="23" cy="21" r="7" fill="#2D6A4F" />
          <circle cx="18" cy="15" r="8" fill="#40916C" />
          {ready && <circle cx="15" cy="14" r="1.8" fill="#FDE047" />}
          {ready && <circle cx="22" cy="18" r="1.8" fill="#FDE047" />}
        </svg>
      );
    case 'Tree':
      return (
        <svg viewBox="0 0 36 36" className="w-8 h-8" style={{ opacity }} aria-hidden="true">
          <rect x="15.5" y="21" width="5" height="9" rx="1" fill="#78350F" />
          <polygon points="18,4 7,19 29,19" fill="#1B4332" />
          <polygon points="18,9 9,23 27,23" fill="#2D6A4F" />
        </svg>
      );
    case 'Carrot':
      return (
        <svg viewBox="0 0 36 36" className="w-8 h-8" style={{ opacity }} aria-hidden="true">
          <path d="M18 12 L13 5 M18 12 L18 4 M18 12 L23 5" stroke="#4ADE80" strokeWidth="2.4" strokeLinecap="round" />
          <path d="M13 13 C13 11 23 11 23 13 L19 30 C18.5 31.5 17.5 31.5 17 30 Z" fill="#F97316" />
          <path d="M15 17 H20 M16 22 H19.5" stroke="#FDBA74" strokeWidth="1.4" strokeLinecap="round" />
        </svg>
      );
    case 'Pumpkin':
      return (
        <svg viewBox="0 0 36 36" className="w-8 h-8" style={{ opacity }} aria-hidden="true">
          <path d="M18 10 C18 7 20 6 21 7" stroke="#65A30D" strokeWidth="2.4" fill="none" strokeLinecap="round" />
          <ellipse cx="13" cy="21" rx="6" ry="8" fill="#D97706" />
          <ellipse cx="23" cy="21" rx="6" ry="8" fill="#D97706" />
          <ellipse cx="18" cy="21" rx="6" ry="8.5" fill="#F59E0B" />
        </svg>
      );
    case 'Sunflower':
      return (
        <svg viewBox="0 0 36 36" className="w-8 h-8" style={{ opacity }} aria-hidden="true">
          <line x1="18" y1="20" x2="18" y2="31" stroke="#4ADE80" strokeWidth="2.6" />
          <circle cx="18" cy="14" r="9" fill="#FACC15" />
          <circle cx="18" cy="14" r="4.6" fill="#713F12" />
          {petals > 0 && (
            <text x="18" y="16" textAnchor="middle" fontSize="6" fill="#FEF08A" fontFamily="monospace" fontWeight="700">
              {petals}
            </text>
          )}
        </svg>
      );
    case 'Cactus':
      return (
        <svg viewBox="0 0 36 36" className="w-8 h-8" style={{ opacity }} aria-hidden="true">
          <rect x="14.5" y="7" width="7" height="23" rx="3.5" fill="#16A34A" />
          <path d="M14.5 18 H10 C9 18 9 13 9 13" stroke="#16A34A" strokeWidth="4" strokeLinecap="round" fill="none" />
          <path d="M21.5 15 H26 C27 15 27 10 27 10" stroke="#16A34A" strokeWidth="4" strokeLinecap="round" fill="none" />
        </svg>
      );
    case 'Dinosaur':
      return (
        <svg viewBox="0 0 36 36" className="w-8 h-8" style={{ opacity }} aria-hidden="true">
          <path d="M10 26 L13 14 L22 10 L26 14 L23 18 L24 27 H19 L18 22 L14 27 Z" fill="#A78BFA" />
          <circle cx="22" cy="13" r="1.2" fill="#0F172A" />
        </svg>
      );
  }
}

export function FarmCanvas({
  gameState,
  onAdvanceGrowth,
  onResetFarm,
  onManualAction,
}: FarmCanvasProps) {
  const [selectedCoords, setSelectedCoords] = useState<{ x: number; y: number } | null>({ x: 0, y: 0 });
  const { gridSize, tiles, drone, resources, unlockedUpgrades, tick } = gameState;

  const selectedTile: FarmTile | undefined = selectedCoords
    ? tiles.find((t) => t.x === selectedCoords.x && t.y === selectedCoords.y)
    : undefined;

  const grassYield = getCropCurrentYield('Grass', unlockedUpgrades);

  return (
    <div
      data-testid="farm-canvas"
      className="relative w-full h-full bg-[#0E141B] overflow-hidden select-none"
    >
      {/* Subtle blueprint dot grid behind farm */}
      <div
        aria-hidden="true"
        className="absolute inset-0 opacity-25 pointer-events-none"
        style={{
          backgroundImage: 'radial-gradient(rgba(148,163,184,0.35) 1px, transparent 1px)',
          backgroundSize: '24px 24px',
        }}
      />

      {/* Top Resource Inventory Strip */}
      <div className="relative z-10 px-5 pt-3.5 pb-2 flex flex-wrap items-center justify-between gap-4 border-b border-slate-800/70 bg-[#101720]/90">
        <div className="flex flex-wrap items-center gap-5 text-xs">
          {DISPLAY_RESOURCES.map((res) => (
            <div key={res} className="flex items-baseline gap-1.5" data-testid={`res-${res.toLowerCase()}`}>
              <span className="text-slate-400 font-medium">{res}</span>
              <span className="font-mono font-semibold text-slate-100 tabular-nums text-sm">
                {resources[res]}
              </span>
            </div>
          ))}
        </div>

        <div className="flex items-center gap-3 text-xs text-slate-400">
          <span className="font-mono tabular-nums">
            Tick {tick} · Grass {grassYield}x · Drone ({drone.x},{drone.y})
          </span>
          <button
            type="button"
            onClick={onAdvanceGrowth}
            className="inline-flex items-center gap-1.5 px-2.5 py-1.5 rounded bg-slate-800 hover:bg-slate-700 text-slate-200 font-medium transition-colors cursor-pointer"
          >
            <Sprout className="w-3.5 h-3.5 text-emerald-400" />
            Grow Tick
          </button>
          <button
            type="button"
            onClick={onResetFarm}
            aria-label="Reset farm state"
            className="inline-flex items-center gap-1.5 px-2.5 py-1.5 rounded bg-slate-800 hover:bg-slate-700 text-slate-300 font-medium transition-colors cursor-pointer"
          >
            <RefreshCw className="w-3.5 h-3.5" />
            Reset
          </button>
        </div>
      </div>

      {/* Main Farm Field positioned cleanly in the left workspace lane */}
      <div className="relative z-10 p-5 flex flex-col items-start gap-3">
        <div className="flex items-center justify-between w-full max-w-[440px] text-xs text-slate-400">
          <span className="font-display font-semibold text-slate-200 text-sm">
            Live Farm ({gridSize}×{gridSize})
          </span>
          <span className="truncate max-w-[270px] font-mono text-[11px] text-slate-400">
            {drone.lastAction}
          </span>
        </div>

        <div
          className="grid gap-1.5 p-2.5 rounded-xl bg-[#131C16] border border-emerald-950/80 shadow-xl"
          style={{
            gridTemplateColumns: `repeat(${gridSize}, minmax(0, 1fr))`,
            width: gridSize <= 5 ? '420px' : '456px',
          }}
        >
          {tiles.map((tile) => {
            const isDroneHere = drone.x === tile.x && drone.y === tile.y;
            const isSelected = selectedCoords?.x === tile.x && selectedCoords?.y === tile.y;
            const isReady = tile.growth >= 100;
            const isSoil = tile.ground === 'Soil';
            return (
              <button
                key={`${tile.x}-${tile.y}`}
                type="button"
                onClick={() => setSelectedCoords({ x: tile.x, y: tile.y })}
                aria-label={`Tile ${tile.x},${tile.y} ${tile.crop} ${tile.growth}%`}
                className={`relative aspect-square rounded-md flex flex-col items-center justify-center transition-transform cursor-pointer focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#F6821F] ${
                  isSoil
                    ? 'bg-[#3D2B1F] hover:bg-[#4B3627] border border-[#5A402E]/70'
                    : 'bg-[#1D3525] hover:bg-[#23412D] border border-[#2C4E37]/70'
                } ${isSelected ? 'ring-2 ring-sky-400' : ''}`}
              >
                <CropGlyph crop={tile.crop} ready={isReady} petals={tile.petals} />

                {/* Growth hairline */}
                <div className="absolute bottom-1 left-1.5 right-1.5 h-1 bg-black/40 rounded-full overflow-hidden">
                  <div
                    className={`h-full transition-all ${isReady ? 'bg-emerald-400' : 'bg-amber-400/80'}`}
                    style={{ width: `${tile.growth}%` }}
                  />
                </div>

                {/* Coordinate micro-label */}
                <span className="absolute top-0.5 left-1 text-[9px] font-mono text-white/35">
                  {tile.x},{tile.y}
                </span>

                {/* Drone Indicator Overlay */}
                {isDroneHere && (
                  <div
                    data-testid="farm-drone"
                    className="absolute inset-0.5 rounded border-2 border-[#F6821F] bg-[#F6821F]/15 flex items-start justify-end p-1 pointer-events-none"
                  >
                    <span className="px-1 py-0.2 rounded bg-[#F6821F] text-[8px] font-mono font-bold text-white leading-tight">
                      BOT
                    </span>
                  </div>
                )}
              </button>
            );
          })}
        </div>

        {/* Compact Selected Tile Inspector */}
        {selectedTile && (
          <div className="w-full max-w-[420px] px-3.5 py-2.5 rounded-lg bg-[#151C25] border border-slate-800 flex items-center justify-between gap-3 text-xs">
            <div className="min-w-0">
              <div className="font-semibold text-slate-100">
                Tile ({selectedTile.x}, {selectedTile.y}) · {selectedTile.crop}
              </div>
              <div className="text-slate-400 font-mono text-[11px] tabular-nums">
                {selectedTile.ground} · {selectedTile.growth}% · Yield {getCropCurrentYield(selectedTile.crop, unlockedUpgrades)}{' '}
                {CROP_MAP[selectedTile.crop].yieldResource}
              </div>
            </div>
            <div className="flex items-center gap-1.5 shrink-0">
              <button
                type="button"
                onClick={() => onManualAction('harvest', selectedTile.x, selectedTile.y)}
                title="Move drone here & harvest"
                className="inline-flex items-center gap-1 px-2 py-1 rounded bg-emerald-700/80 hover:bg-emerald-600 text-white font-medium cursor-pointer"
              >
                <Scissors className="w-3 h-3" />
                Harvest
              </button>
              <button
                type="button"
                onClick={() => onManualAction('till', selectedTile.x, selectedTile.y)}
                title="Move drone here & till"
                className="inline-flex items-center gap-1 px-2 py-1 rounded bg-slate-700 hover:bg-slate-600 text-slate-100 font-medium cursor-pointer"
              >
                <Shovel className="w-3 h-3" />
                Till
              </button>
              <button
                type="button"
                onClick={() => onManualAction('water', selectedTile.x, selectedTile.y)}
                title="Move drone here & water"
                className="inline-flex items-center gap-1 px-2 py-1 rounded bg-sky-700/80 hover:bg-sky-600 text-white font-medium cursor-pointer"
              >
                <Droplets className="w-3 h-3" />
                Water
              </button>
            </div>
          </div>
        )}
      </div>
    </div>
  );
}
