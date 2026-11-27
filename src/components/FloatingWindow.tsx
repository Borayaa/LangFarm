import React, { useRef } from 'react';
import { Minus, X } from 'lucide-react';
import { FloatingWindowId, WindowState } from '../types/game';

interface FloatingWindowProps {
  win: WindowState;
  isFocused: boolean;
  surface?: 'dark' | 'light';
  headerExtra?: React.ReactNode;
  onFocus: (id: FloatingWindowId) => void;
  onMove: (id: FloatingWindowId, x: number, y: number) => void;
  onClose: (id: FloatingWindowId) => void;
  onToggleMinimize: (id: FloatingWindowId) => void;
  children: React.ReactNode;
}

export function FloatingWindow({
  win,
  isFocused,
  surface = 'dark',
  headerExtra,
  onFocus,
  onMove,
  onClose,
  onToggleMinimize,
  children,
}: FloatingWindowProps) {
  const dragRef = useRef<{
    startX: number;
    startY: number;
    origX: number;
    origY: number;
  } | null>(null);

  if (!win.open) return null;

  const handlePointerDown = (e: React.PointerEvent<HTMLDivElement>) => {
    if ((e.target as HTMLElement).closest('button, input, select')) return;
    onFocus(win.id);
    dragRef.current = {
      startX: e.clientX,
      startY: e.clientY,
      origX: win.x,
      origY: win.y,
    };
    e.currentTarget.setPointerCapture(e.pointerId);
  };

  const handlePointerMove = (e: React.PointerEvent<HTMLDivElement>) => {
    if (!dragRef.current) return;
    const dx = e.clientX - dragRef.current.startX;
    const dy = e.clientY - dragRef.current.startY;
    const maxX = Math.max(40, window.innerWidth - 180);
    const maxY = Math.max(40, window.innerHeight - 100);
    const nextX = Math.max(8, Math.min(maxX, dragRef.current.origX + dx));
    const nextY = Math.max(8, Math.min(maxY, dragRef.current.origY + dy));
    onMove(win.id, nextX, nextY);
  };

  const handlePointerUp = () => {
    dragRef.current = null;
  };

  const isLight = surface === 'light';

  return (
    <section
      aria-label={win.title}
      data-testid={`window-${win.id}`}
      onMouseDown={() => onFocus(win.id)}
      style={{
        transform: `translate3d(${win.x}px, ${win.y}px, 0)`,
        width: `${win.width}px`,
        height: win.minimized ? 'auto' : `${win.height}px`,
        zIndex: win.zIndex,
      }}
      className={`absolute top-0 left-0 flex flex-col rounded-lg overflow-hidden shadow-2xl transition-shadow ${
        isLight
          ? `bg-white text-slate-900 border ${isFocused ? 'border-slate-400 shadow-black/45' : 'border-slate-300/90 shadow-black/30'}`
          : `bg-[#151C25] text-slate-100 border ${isFocused ? 'border-slate-500/80 shadow-black/60' : 'border-slate-700/80 shadow-black/40'}`
      }`}
    >
      {/* Draggable Title Bar */}
      <div
        onPointerDown={handlePointerDown}
        onPointerMove={handlePointerMove}
        onPointerUp={handlePointerUp}
        className={`h-10 shrink-0 px-3.5 flex items-center justify-between gap-3 cursor-grab active:cursor-grabbing select-none border-b ${
          isLight
            ? 'bg-slate-50 border-slate-200 text-slate-900'
            : 'bg-[#1B2430] border-slate-800 text-slate-100'
        }`}
      >
        <div className="flex items-center gap-3 min-w-0">
          <h2 className="font-display text-xs font-semibold tracking-tight truncate">
            {win.title}
          </h2>
          {headerExtra}
        </div>

        <div className="flex items-center gap-1 shrink-0">
          <button
            type="button"
            onClick={() => onToggleMinimize(win.id)}
            aria-label={win.minimized ? `Expand ${win.title}` : `Minimize ${win.title}`}
            className={`w-7 h-7 flex items-center justify-center rounded transition-colors cursor-pointer ${
              isLight
                ? 'text-slate-500 hover:text-slate-900 hover:bg-slate-200/70'
                : 'text-slate-400 hover:text-white hover:bg-slate-700/70'
            }`}
          >
            <Minus className="w-3.5 h-3.5" />
          </button>
          <button
            type="button"
            onClick={() => onClose(win.id)}
            aria-label={`Close ${win.title}`}
            className={`w-7 h-7 flex items-center justify-center rounded transition-colors cursor-pointer ${
              isLight
                ? 'text-slate-500 hover:text-rose-600 hover:bg-rose-50'
                : 'text-slate-400 hover:text-rose-400 hover:bg-rose-950/50'
            }`}
          >
            <X className="w-3.5 h-3.5" />
          </button>
        </div>
      </div>

      {/* Window Content */}
      {!win.minimized && <div className="flex-1 min-h-0 flex flex-col overflow-hidden">{children}</div>}
    </section>
  );
}
