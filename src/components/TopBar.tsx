import { Play, Square } from 'lucide-react';
import { FloatingWindowId } from '../types/game';

interface TopBarProps {
  openWindows: Record<FloatingWindowId, boolean>;
  focusedWindow: FloatingWindowId | null;
  onToggleWindow: (id: FloatingWindowId) => void;
  onRunActiveFile: () => void;
  onStopExecution: () => void;
  isExecuting: boolean;
  activeFileName: string;
}

const NAV_ITEMS: { id: FloatingWindowId; label: string }[] = [
  { id: 'editor', label: 'Editor' },
  { id: 'sqlStudio', label: 'SQL Studio' },
  { id: 'rStudio', label: 'RStudio' },
  { id: 'upgrades', label: 'Upgrades' },
  { id: 'info', label: 'Info' },
  { id: 'linuxGuide', label: 'Linux Guide' },
];

export function TopBar({
  openWindows,
  focusedWindow,
  onToggleWindow,
  onRunActiveFile,
  onStopExecution,
  isExecuting,
  activeFileName,
}: TopBarProps) {
  return (
    <header className="h-14 shrink-0 bg-[#121821] border-b border-slate-800/90 px-5 flex items-center justify-between gap-8 z-50 relative select-none">
      {/* Zone 1: Single-line brand wordmark */}
      <div className="font-display text-lg font-bold tracking-tight text-slate-100 whitespace-nowrap shrink-0">
        JavaFarmer
      </div>

      {/* Zone 2: Clean single-line window navigation links */}
      <nav aria-label="Workspace windows" className="flex items-center gap-6 overflow-x-auto">
        {NAV_ITEMS.map((item) => {
          const isOpen = openWindows[item.id];
          const isFocused = focusedWindow === item.id && isOpen;
          return (
            <button
              key={item.id}
              type="button"
              onClick={() => onToggleWindow(item.id)}
              aria-pressed={isOpen}
              className={`relative py-1.5 text-sm font-medium transition-colors whitespace-nowrap shrink-0 cursor-pointer focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#F6821F] rounded-sm ${
                isFocused
                  ? 'text-white'
                  : isOpen
                    ? 'text-slate-200 hover:text-white'
                    : 'text-slate-400 hover:text-slate-200'
              }`}
            >
              {item.label}
              {isOpen && (
                <span
                  aria-hidden="true"
                  className={`absolute left-0 right-0 -bottom-[11px] h-[2px] transition-colors ${
                    isFocused ? 'bg-[#F6821F]' : 'bg-slate-600'
                  }`}
                />
              )}
            </button>
          );
        })}
      </nav>

      {/* Zone 3: Single primary action */}
      <div className="flex items-center shrink-0">
        {isExecuting ? (
          <button
            type="button"
            onClick={onStopExecution}
            className="inline-flex items-center gap-2 px-4 py-2 text-xs font-semibold text-white bg-rose-600 hover:bg-rose-500 rounded-md transition-colors whitespace-nowrap shrink-0 cursor-pointer focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-rose-400"
          >
            <Square className="w-3.5 h-3.5 fill-current" />
            Stop Script
          </button>
        ) : (
          <button
            type="button"
            onClick={onRunActiveFile}
            title={`Run ${activeFileName}`}
            className="inline-flex items-center gap-2 px-4 py-2 text-xs font-semibold text-white bg-[#F6821F] hover:bg-[#E07114] rounded-md transition-colors whitespace-nowrap shrink-0 cursor-pointer focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[#F6821F]/70"
          >
            <Play className="w-3.5 h-3.5 fill-current" />
            Run {activeFileName}
          </button>
        )}
      </div>
    </header>
  );
}
