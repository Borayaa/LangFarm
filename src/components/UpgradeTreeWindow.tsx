import { useMemo, useState } from 'react';
import { Check, Lock, Sparkles, Coins } from 'lucide-react';
import { UPGRADE_NODES } from '../data/gameData';
import { GameState, UpgradeTrack } from '../types/game';

interface UpgradeTreeWindowProps {
  gameState: GameState;
  onUnlockNode: (id: string) => void;
  onGrantResources: () => void;
  onUnlockAllSandbox: () => void;
}

const TRACK_META: { id: 'all' | UpgradeTrack; label: string; subtitle: string }[] = [
  { id: 'all', label: 'All Tracks', subtitle: 'Full Farm, Java OOP, RStudio, and SQLite progression' },
  { id: 'farm', label: 'Farm Core', subtitle: 'Grass 1→10x Hay, Carrots, Grid Expansion, Power' },
  { id: 'java', label: 'Java OOP', subtitle: 'Classes, Constructors, Interfaces, Inheritance, Streams' },
  { id: 'r', label: 'R & RStudio', subtitle: 'Vectors, Data Frames, Base Graphics, ggplot2, lm, DBI' },
  { id: 'sql', label: 'SQL & D1', subtitle: 'SQLite .sql, JOINs, CTEs, Window Functions, D1 ERD' },
];

export function UpgradeTreeWindow({
  gameState,
  onUnlockNode,
  onGrantResources,
  onUnlockAllSandbox,
}: UpgradeTreeWindowProps) {
  const [selectedTrack, setSelectedTrack] = useState<'all' | UpgradeTrack>('all');
  const [feedback, setFeedback] = useState<string | null>(null);

  const visibleNodes = useMemo(
    () =>
      selectedTrack === 'all'
        ? UPGRADE_NODES
        : UPGRADE_NODES.filter((n) => n.track === selectedTrack),
    [selectedTrack]
  );

  const tiers = useMemo(() => {
    const map = new Map<number, typeof UPGRADE_NODES>();
    for (const node of visibleNodes) {
      const list = map.get(node.tier) ?? [];
      list.push(node);
      map.set(node.tier, list);
    }
    return Array.from(map.entries()).sort((a, b) => a[0] - b[0]);
  }, [visibleNodes]);

  const totalUnlocked = UPGRADE_NODES.filter((n) => (gameState.unlockedUpgrades[n.id] ?? 0) > 0).length;

  return (
    <div className="flex-1 min-h-0 flex flex-col bg-[#121821] text-slate-100" data-testid="upgrade-tree-window">
      {/* Track Filter & Sandbox Controls */}
      <div className="px-4 py-2.5 border-b border-slate-800 bg-[#161E29] flex flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-1 p-0.5 bg-[#0E141B] rounded-md border border-slate-800">
          {TRACK_META.map((t) => (
            <button
              key={t.id}
              type="button"
              onClick={() => setSelectedTrack(t.id)}
              className={`px-2.5 py-1 text-xs font-medium rounded transition-colors cursor-pointer whitespace-nowrap ${
                selectedTrack === t.id
                  ? 'bg-[#F6821F] text-white'
                  : 'text-slate-400 hover:text-slate-100'
              }`}
            >
              {t.label}
            </button>
          ))}
        </div>

        <div className="flex items-center gap-2 text-xs">
          <span className="font-mono text-slate-400 tabular-nums">
            {totalUnlocked}/{UPGRADE_NODES.length} unlocked
          </span>
          <button
            type="button"
            onClick={() => {
              onGrantResources();
              setFeedback('Added +100 of each resource to inventory.');
            }}
            className="inline-flex items-center gap-1 px-2.5 py-1 rounded bg-slate-800 hover:bg-slate-700 text-slate-200 font-medium cursor-pointer whitespace-nowrap"
          >
            <Coins className="w-3.5 h-3.5 text-amber-400" />
            +100 Resources
          </button>
          <button
            type="button"
            onClick={() => {
              onUnlockAllSandbox();
              setFeedback('All Farm, Java OOP, RStudio, and SQL nodes unlocked.');
            }}
            className="inline-flex items-center gap-1 px-2.5 py-1 rounded bg-slate-800 hover:bg-slate-700 text-slate-200 font-medium cursor-pointer whitespace-nowrap"
          >
            <Sparkles className="w-3.5 h-3.5 text-[#F6821F]" />
            Unlock All
          </button>
        </div>
      </div>

      {feedback && (
        <div className="px-4 py-1.5 bg-emerald-950/60 border-b border-emerald-800/60 text-xs text-emerald-200 flex items-center justify-between">
          <span>{feedback}</span>
          <button type="button" onClick={() => setFeedback(null)} className="text-emerald-400 hover:text-white cursor-pointer">
            Dismiss
          </button>
        </div>
      )}

      {/* Tiered Tree Grid */}
      <div className="flex-1 min-h-0 overflow-y-auto p-4 space-y-5">
        {tiers.map(([tierNum, nodes]) => (
          <div key={tierNum} className="space-y-2.5">
            <div className="flex items-center gap-3">
              <h3 className="font-display text-xs font-semibold text-slate-400">
                Tier {tierNum}
              </h3>
              <div className="flex-1 h-px bg-slate-800" />
            </div>

            <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
              {nodes.map((node) => {
                const level = gameState.unlockedUpgrades[node.id] ?? 0;
                const isMaxed = level >= node.maxLevel;
                const prereqNode = node.prerequisiteId
                  ? UPGRADE_NODES.find((n) => n.id === node.prerequisiteId)
                  : null;
                const prereqMet =
                  !node.prerequisiteId || (gameState.unlockedUpgrades[node.prerequisiteId] ?? 0) > 0;
                const cost = node.costAmount * (level + 1);
                const owned = gameState.resources[node.costResource] ?? 0;
                const canAfford = owned >= cost;

                return (
                  <div
                    key={node.id}
                    data-testid={`upgrade-node-${node.id}`}
                    className={`p-3.5 rounded-lg border transition-colors flex flex-col justify-between gap-2.5 ${
                      isMaxed
                        ? 'bg-emerald-950/25 border-emerald-700/60'
                        : prereqMet
                          ? 'bg-[#17202C] border-slate-700/80 hover:border-slate-500'
                          : 'bg-[#131922] border-slate-800/80 opacity-75'
                    }`}
                  >
                    <div>
                      <div className="flex items-start justify-between gap-2">
                        <div>
                          <div className="text-[11px] text-slate-400">
                            {node.track.toUpperCase()} · Lv {level}/{node.maxLevel}
                          </div>
                          <div className="font-display text-sm font-semibold text-slate-100 mt-0.5">
                            {node.name}
                          </div>
                        </div>
                        {isMaxed ? (
                          <span className="inline-flex items-center gap-1 text-xs font-medium text-emerald-400 shrink-0">
                            <Check className="w-3.5 h-3.5" />
                            Unlocked
                          </span>
                        ) : !prereqMet ? (
                          <span className="inline-flex items-center gap-1 text-xs text-slate-500 shrink-0">
                            <Lock className="w-3 h-3" />
                            Locked
                          </span>
                        ) : null}
                      </div>

                      <p className="text-xs text-slate-300 mt-1.5 leading-relaxed">
                        {node.effectSummary}
                      </p>

                      <div className="mt-2 px-2 py-1 rounded bg-[#0E141B] border border-slate-800 font-mono text-[11px] text-sky-300 overflow-x-auto whitespace-nowrap">
                        {node.syntaxUnlocked}
                      </div>
                    </div>

                    <div className="pt-2 border-t border-slate-800/80 flex items-center justify-between gap-2 text-xs">
                      <div className="text-slate-400 font-mono text-[11px] tabular-nums">
                        {prereqNode && !prereqMet ? (
                          <span>Requires: {prereqNode.name}</span>
                        ) : isMaxed ? (
                          <span className="text-emerald-400">Active in Farm & SQLite</span>
                        ) : (
                          <span>
                            Cost: <strong className={canAfford ? 'text-slate-100' : 'text-amber-400'}>{cost} {node.costResource}</strong> (have {owned})
                          </span>
                        )}
                      </div>

                      {!isMaxed && (
                        <button
                          type="button"
                          disabled={!prereqMet || !canAfford}
                          onClick={() => {
                            onUnlockNode(node.id);
                            setFeedback(`Unlocked ${node.name} — synced live to SQLite.`);
                          }}
                          className="px-3 py-1 rounded text-xs font-semibold text-white bg-[#F6821F] hover:bg-[#E07114] disabled:bg-slate-700 disabled:text-slate-400 disabled:cursor-not-allowed transition-colors cursor-pointer whitespace-nowrap"
                        >
                          Unlock {node.name.split(' ')[0]}
                        </button>
                      )}
                    </div>
                  </div>
                );
              })}
            </div>
          </div>
        ))}
      </div>
    </div>
  );
}
