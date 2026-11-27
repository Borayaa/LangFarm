import { useRef, useState } from 'react';
import {
  ChevronLeft,
  ChevronRight,
  Trash2,
  Download,
  BarChart3,
  Layers,
  Table2,
  Terminal,
  Send,
  Eye,
} from 'lucide-react';
import { RDataFrame, REnvVariable, RPlotSpec } from '../types/game';

interface RStudioWindowProps {
  plots: RPlotSpec[];
  environment: REnvVariable[];
  consoleLogs: string[];
  onRunReplCommand: (cmd: string) => void;
  onClearPlots: () => void;
}

type RStudioTab = 'plots' | 'environment' | 'viewer' | 'console';

const INSTALLED_R_PACKAGES = [
  { name: 'base', version: '4.4.1', desc: 'Core vectors, sequences, and arithmetic' },
  { name: 'stats', version: '4.4.1', desc: 'summary(), sd(), cor(), lm() linear models' },
  { name: 'graphics', version: '4.4.1', desc: 'plot(), barplot(), hist(), boxplot()' },
  { name: 'ggplot2', version: '3.5.1', desc: 'Grammar of graphics layered visualizations' },
  { name: 'DBI / RSQLite', version: '2.3.7', desc: 'farm_table() and farm_sql() live SQLite bridge' },
  { name: 'farmR', version: '1.2.0', desc: 'Drone automation bindings for The Farmer Was Replaced' },
];

function RPlotSvg({ plot, svgRef }: { plot: RPlotSpec; svgRef: React.RefObject<SVGSVGElement | null> }) {
  const width = 560;
  const height = 290;
  const padL = 56;
  const padR = 24;
  const padT = 36;
  const padB = 56;
  const plotW = width - padL - padR;
  const plotH = height - padT - padB;

  if (plot.type === 'box' && plot.boxStats && plot.boxStats.length > 0) {
    const stat = plot.boxStats[0];
    const minVal = Math.min(0, stat.min);
    const maxVal = Math.max(stat.max * 1.15, minVal + 1);
    const yScale = (v: number) => padT + plotH - ((v - minVal) / (maxVal - minVal)) * plotH;
    const cx = padL + plotW / 2;
    return (
      <svg ref={svgRef} viewBox={`0 0 ${width} ${height}`} className="w-full h-auto bg-white rounded border border-slate-200">
        <text x={width / 2} y={20} textAnchor="middle" className="fill-slate-900 font-semibold" fontSize="13">
          {plot.title}
        </text>
        <line x1={padL} y1={padT} x2={padL} y2={padT + plotH} stroke="#CBD5E1" strokeWidth="1" />
        <line x1={padL} y1={padT + plotH} x2={width - padR} y2={padT + plotH} stroke="#CBD5E1" strokeWidth="1" />
        {/* Whiskers */}
        <line x1={cx} y1={yScale(stat.min)} x2={cx} y2={yScale(stat.max)} stroke={plot.color} strokeWidth="2" />
        <line x1={cx - 24} y1={yScale(stat.min)} x2={cx + 24} y2={yScale(stat.min)} stroke={plot.color} strokeWidth="2" />
        <line x1={cx - 24} y1={yScale(stat.max)} x2={cx + 24} y2={yScale(stat.max)} stroke={plot.color} strokeWidth="2" />
        {/* Box Q1..Q3 */}
        <rect
          x={cx - 42}
          y={yScale(stat.q3)}
          width={84}
          height={Math.max(4, yScale(stat.q1) - yScale(stat.q3))}
          fill={plot.color}
          fillOpacity="0.2"
          stroke={plot.color}
          strokeWidth="2"
        />
        {/* Median */}
        <line x1={cx - 42} y1={yScale(stat.median)} x2={cx + 42} y2={yScale(stat.median)} stroke={plot.color} strokeWidth="3" />
        <text x={cx} y={padT + plotH + 22} textAnchor="middle" fontSize="11" fill="#475569">
          {stat.label} (Med: {stat.median})
        </text>
      </svg>
    );
  }

  const pts = plot.points;
  const maxY = Math.max(1, ...pts.map((p) => p.y)) * 1.15;
  const minX = Math.min(0, ...pts.map((p) => p.x));
  const maxX = Math.max(1, ...pts.map((p) => p.x));
  const yTicks = 4;

  const yPos = (val: number) => padT + plotH - (val / maxY) * plotH;

  return (
    <svg
      ref={svgRef}
      viewBox={`0 0 ${width} ${height}`}
      className="w-full h-auto bg-white rounded border border-slate-200"
      role="img"
      aria-label={plot.title}
    >
      {/* Title */}
      <text x={width / 2} y={20} textAnchor="middle" fill="#0F172A" fontSize="13" fontWeight="700">
        {plot.title}
      </text>

      {/* Horizontal Gridlines & Y Ticks */}
      {Array.from({ length: yTicks + 1 }, (_, i) => {
        const val = (maxY / yTicks) * i;
        const y = yPos(val);
        return (
          <g key={i}>
            <line x1={padL} y1={y} x2={width - padR} y2={y} stroke="#E2E8F0" strokeWidth="1" />
            <text x={padL - 8} y={y + 3.5} textAnchor="end" fontSize="10" fill="#64748B" fontFamily="monospace">
              {val >= 10 ? Math.round(val) : val.toFixed(1)}
            </text>
          </g>
        );
      })}

      {/* Axes */}
      <line x1={padL} y1={padT} x2={padL} y2={padT + plotH} stroke="#94A3B8" strokeWidth="1.2" />
      <line x1={padL} y1={padT + plotH} x2={width - padR} y2={padT + plotH} stroke="#94A3B8" strokeWidth="1.2" />

      {/* Bars / Histogram */}
      {(plot.type === 'bar' || plot.type === 'hist') &&
        pts.map((p, idx) => {
          const step = plotW / Math.max(1, pts.length);
          const barW = Math.max(14, step * (plot.type === 'hist' ? 0.92 : 0.65));
          const x = padL + idx * step + (step - barW) / 2;
          const y = yPos(p.y);
          const h = Math.max(1, padT + plotH - y);
          return (
            <g key={idx}>
              <rect x={x} y={y} width={barW} height={h} rx={plot.type === 'hist' ? 0 : 3} fill={plot.color} opacity="0.88" />
              <text x={x + barW / 2} y={y - 5} textAnchor="middle" fontSize="10" fill="#334155" fontFamily="monospace">
                {p.y}
              </text>
              <text
                x={x + barW / 2}
                y={padT + plotH + 16}
                textAnchor="middle"
                fontSize="10"
                fill="#475569"
              >
                {p.label.length > 9 ? `${p.label.slice(0, 8)}…` : p.label}
              </text>
            </g>
          );
        })}

      {/* Line / Scatter / Both / Area */}
      {(plot.type === 'line' || plot.type === 'scatter' || plot.type === 'both' || plot.type === 'area') && (() => {
        const sorted = [...pts].sort((a, b) => a.x - b.x);
        const xScale = (val: number) =>
          maxX === minX ? padL + plotW / 2 : padL + 16 + ((val - minX) / (maxX - minX)) * (plotW - 32);
        const pathD = sorted
          .map((p, i) => `${i === 0 ? 'M' : 'L'} ${xScale(p.x)} ${yPos(p.y)}`)
          .join(' ');

        return (
          <>
            {plot.type === 'area' && sorted.length > 1 && (
              <path
                d={`${pathD} L ${xScale(sorted[sorted.length - 1].x)} ${padT + plotH} L ${xScale(sorted[0].x)} ${padT + plotH} Z`}
                fill={plot.color}
                opacity="0.18"
              />
            )}
            {(plot.type === 'line' || plot.type === 'both' || plot.type === 'area') && sorted.length > 1 && (
              <path d={pathD} fill="none" stroke={plot.color} strokeWidth="2.2" />
            )}
            {(plot.type === 'scatter' || plot.type === 'both') &&
              sorted.map((p, idx) => (
                <g key={idx}>
                  <circle cx={xScale(p.x)} cy={yPos(p.y)} r="4.5" fill={plot.color} stroke="#FFFFFF" strokeWidth="1.5" />
                  <text x={xScale(p.x)} y={yPos(p.y) - 8} textAnchor="middle" fontSize="9.5" fill="#475569" fontFamily="monospace">
                    {p.y}
                  </text>
                </g>
              ))}
            {sorted.map((p, idx) => (
              <text
                key={`xl-${idx}`}
                x={xScale(p.x)}
                y={padT + plotH + 16}
                textAnchor="middle"
                fontSize="10"
                fill="#475569"
                fontFamily="monospace"
              >
                {p.label}
              </text>
            ))}
          </>
        );
      })()}

      {/* Axis Labels */}
      {plot.xlab && (
        <text x={padL + plotW / 2} y={height - 10} textAnchor="middle" fontSize="11" fill="#334155" fontWeight="600">
          {plot.xlab}
        </text>
      )}
      {plot.ylab && (
        <text
          x={14}
          y={padT + plotH / 2}
          textAnchor="middle"
          fontSize="11"
          fill="#334155"
          fontWeight="600"
          transform={`rotate(-90 14 ${padT + plotH / 2})`}
        >
          {plot.ylab}
        </text>
      )}
    </svg>
  );
}

export function RStudioWindow({
  plots,
  environment,
  consoleLogs,
  onRunReplCommand,
  onClearPlots,
}: RStudioWindowProps) {
  const [tab, setTab] = useState<RStudioTab>('plots');
  const [plotIndex, setPlotIndex] = useState<number>(0);
  const [viewedDf, setViewedDf] = useState<{ name: string; df: RDataFrame } | null>(null);
  const [replInput, setReplInput] = useState('');
  const svgRef = useRef<SVGSVGElement | null>(null);

  const safeIdx = plots.length === 0 ? 0 : Math.min(plotIndex, plots.length - 1);
  const currentPlot = plots[safeIdx];

  const handleExportSvg = () => {
    if (!svgRef.current || !currentPlot) return;
    const xml = new XMLSerializer().serializeToString(svgRef.current);
    const blob = new Blob([xml], { type: 'image/svg+xml;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `${currentPlot.title.toLowerCase().replace(/[^a-z0-9]+/g, '_')}.svg`;
    a.click();
    URL.revokeObjectURL(url);
  };

  const handleReplSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!replInput.trim()) return;
    onRunReplCommand(replInput.trim());
    setReplInput('');
  };

  return (
    <div className="flex-1 min-h-0 flex flex-col bg-white text-slate-900">
      {/* RStudio Pane Tabs */}
      <div className="px-3.5 py-2 border-b border-slate-200 bg-slate-50 flex items-center justify-between gap-2">
        <div className="flex items-center gap-1 p-0.5 bg-slate-200/70 rounded-md" role="tablist" aria-label="RStudio panes">
          <button
            type="button"
            role="tab"
            aria-selected={tab === 'plots'}
            onClick={() => setTab('plots')}
            className={`inline-flex items-center gap-1.5 px-2.5 py-1 text-xs font-medium rounded cursor-pointer whitespace-nowrap ${
              tab === 'plots' ? 'bg-white text-slate-900 shadow-xs' : 'text-slate-600 hover:text-slate-900'
            }`}
          >
            <BarChart3 className="w-3.5 h-3.5 text-sky-600" />
            Plots ({plots.length})
          </button>
          <button
            type="button"
            role="tab"
            aria-selected={tab === 'environment'}
            onClick={() => setTab('environment')}
            className={`inline-flex items-center gap-1.5 px-2.5 py-1 text-xs font-medium rounded cursor-pointer whitespace-nowrap ${
              tab === 'environment' ? 'bg-white text-slate-900 shadow-xs' : 'text-slate-600 hover:text-slate-900'
            }`}
          >
            <Layers className="w-3.5 h-3.5 text-sky-600" />
            Environment ({environment.length})
          </button>
          <button
            type="button"
            role="tab"
            aria-selected={tab === 'viewer'}
            onClick={() => setTab('viewer')}
            className={`inline-flex items-center gap-1.5 px-2.5 py-1 text-xs font-medium rounded cursor-pointer whitespace-nowrap ${
              tab === 'viewer' ? 'bg-white text-slate-900 shadow-xs' : 'text-slate-600 hover:text-slate-900'
            }`}
          >
            <Table2 className="w-3.5 h-3.5 text-sky-600" />
            Data Viewer
          </button>
          <button
            type="button"
            role="tab"
            aria-selected={tab === 'console'}
            onClick={() => setTab('console')}
            className={`inline-flex items-center gap-1.5 px-2.5 py-1 text-xs font-medium rounded cursor-pointer whitespace-nowrap ${
              tab === 'console' ? 'bg-white text-slate-900 shadow-xs' : 'text-slate-600 hover:text-slate-900'
            }`}
          >
            <Terminal className="w-3.5 h-3.5 text-sky-600" />
            Console & Packages
          </button>
        </div>

        <span className="text-[11px] font-mono text-slate-500">R 4.4 · RStudio Workbench</span>
      </div>

      {/* PLOTS PANE */}
      {tab === 'plots' && (
        <div className="flex-1 min-h-0 flex flex-col" data-testid="rstudio-plots-pane">
          <div className="px-3.5 py-1.5 border-b border-slate-200 bg-white flex items-center justify-between text-xs">
            <div className="flex items-center gap-1">
              <button
                type="button"
                disabled={safeIdx <= 0}
                onClick={() => setPlotIndex((i) => Math.max(0, i - 1))}
                aria-label="Previous plot"
                className="p-1 rounded border border-slate-200 disabled:opacity-40 hover:bg-slate-100 cursor-pointer"
              >
                <ChevronLeft className="w-3.5 h-3.5" />
              </button>
              <button
                type="button"
                disabled={safeIdx >= plots.length - 1}
                onClick={() => setPlotIndex((i) => Math.min(plots.length - 1, i + 1))}
                aria-label="Next plot"
                className="p-1 rounded border border-slate-200 disabled:opacity-40 hover:bg-slate-100 cursor-pointer"
              >
                <ChevronRight className="w-3.5 h-3.5" />
              </button>
              <span className="ml-2 font-mono text-[11px] text-slate-500 tabular-nums">
                {plots.length > 0 ? `Plot ${safeIdx + 1} of ${plots.length} · ${currentPlot.timestamp}` : 'No active plots'}
              </span>
            </div>

            <div className="flex items-center gap-2">
              {currentPlot && (
                <button
                  type="button"
                  onClick={handleExportSvg}
                  className="inline-flex items-center gap-1 px-2 py-1 text-xs font-medium text-slate-700 border border-slate-200 rounded hover:bg-slate-100 cursor-pointer"
                >
                  <Download className="w-3.5 h-3.5" />
                  Export SVG
                </button>
              )}
              {plots.length > 0 && (
                <button
                  type="button"
                  onClick={() => {
                    onClearPlots();
                    setPlotIndex(0);
                  }}
                  aria-label="Clear plots"
                  className="inline-flex items-center gap-1 px-2 py-1 text-xs font-medium text-rose-700 border border-rose-200 rounded hover:bg-rose-50 cursor-pointer"
                >
                  <Trash2 className="w-3.5 h-3.5" />
                  Clear
                </button>
              )}
            </div>
          </div>

          <div className="flex-1 min-h-0 overflow-auto p-4 bg-slate-50/70 flex flex-col items-center justify-center">
            {currentPlot ? (
              <div className="w-full max-w-[580px]">
                <RPlotSvg plot={currentPlot} svgRef={svgRef} />
                {plots.length > 1 && (
                  <div className="mt-2.5 flex items-center justify-center gap-1.5 flex-wrap">
                    {plots.map((p, idx) => (
                      <button
                        key={p.id}
                        type="button"
                        onClick={() => setPlotIndex(idx)}
                        title={p.title}
                        className={`px-2.5 py-1 text-[11px] rounded border cursor-pointer max-w-[180px] truncate ${
                          idx === safeIdx
                            ? 'bg-sky-600 text-white border-sky-600 font-medium'
                            : 'bg-white text-slate-600 border-slate-200 hover:border-sky-400'
                        }`}
                      >
                        {idx + 1}. {p.title}
                      </button>
                    ))}
                  </div>
                )}
              </div>
            ) : (
              <div className="text-center max-w-sm space-y-2">
                <p className="text-sm font-semibold text-slate-800">RStudio Graphics Device Ready</p>
                <p className="text-xs text-slate-500">
                  Run <code className="font-mono text-sky-700">yield_analysis.R</code> in the Editor or call{' '}
                  <code className="font-mono text-sky-700">barplot()</code>, <code className="font-mono text-sky-700">plot()</code>, or{' '}
                  <code className="font-mono text-sky-700">ggplot()</code> in the R Console.
                </p>
                <button
                  type="button"
                  onClick={() =>
                    onRunReplCommand(
                      'inv <- farm_table("player_resources"); barplot(inv$amount, names.arg = inv$resource_name, main = "Live Resource Inventory", col = "#2563EB")'
                    )
                  }
                  className="px-3 py-1.5 text-xs font-semibold text-white bg-sky-600 hover:bg-sky-700 rounded-md cursor-pointer"
                >
                  Quick Plot Live Inventory
                </button>
              </div>
            )}
          </div>
        </div>
      )}

      {/* ENVIRONMENT PANE */}
      {tab === 'environment' && (
        <div className="flex-1 min-h-0 overflow-auto p-3" data-testid="rstudio-env-pane">
          {environment.length === 0 ? (
            <div className="py-10 text-center text-xs text-slate-500">
              Global Environment is empty. Run an .R script to populate data frames, models, and vectors.
            </div>
          ) : (
            <table className="w-full text-left text-xs border-collapse">
              <thead>
                <tr className="border-b border-slate-200 text-slate-500 font-mono text-[11px]">
                  <th className="py-1.5 px-2">Object</th>
                  <th className="py-1.5 px-2">Type</th>
                  <th className="py-1.5 px-2">Structure / Summary</th>
                  <th className="py-1.5 px-2 text-right">Inspect</th>
                </tr>
              </thead>
              <tbody>
                {environment.map((v) => (
                  <tr key={v.name} className="border-b border-slate-100 hover:bg-sky-50/40">
                    <td className="py-2 px-2 font-mono font-semibold text-slate-900">{v.name}</td>
                    <td className="py-2 px-2 font-mono text-sky-700">{v.kind}</td>
                    <td className="py-2 px-2 font-mono text-slate-600">
                      <div className="text-[11px] text-slate-500">{v.dimensions}</div>
                      <div className="truncate max-w-[260px]">{v.summary}</div>
                    </td>
                    <td className="py-2 px-2 text-right">
                      {v.dataFrame && (
                        <button
                          type="button"
                          onClick={() => {
                            setViewedDf({ name: v.name, df: v.dataFrame! });
                            setTab('viewer');
                          }}
                          className="inline-flex items-center gap-1 px-2 py-1 text-[11px] font-medium text-sky-700 border border-sky-200 rounded hover:bg-sky-50 cursor-pointer"
                        >
                          <Eye className="w-3 h-3" />
                          View
                        </button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </div>
      )}

      {/* DATA VIEWER PANE */}
      {tab === 'viewer' && (
        <div className="flex-1 min-h-0 flex flex-col overflow-hidden">
          {viewedDf ? (
            <>
              <div className="px-3.5 py-2 border-b border-slate-200 bg-slate-50 text-xs font-mono text-slate-700">
                View({viewedDf.name}) · {viewedDf.df.rows.length} rows × {viewedDf.df.columns.length} cols
              </div>
              <div className="flex-1 overflow-auto">
                <table className="w-full text-left text-xs font-mono border-collapse tabular-nums">
                  <thead className="sticky top-0 bg-slate-50 border-b border-slate-200 text-slate-600">
                    <tr>
                      <th className="px-2.5 py-1.5 text-slate-400">#</th>
                      {viewedDf.df.columns.map((c) => (
                        <th key={c} className="px-2.5 py-1.5 whitespace-nowrap">
                          {c}
                        </th>
                      ))}
                    </tr>
                  </thead>
                  <tbody>
                    {viewedDf.df.rows.map((r, idx) => (
                      <tr key={idx} className="border-b border-slate-100 hover:bg-slate-50">
                        <td className="px-2.5 py-1.5 text-slate-400">{idx + 1}</td>
                        {viewedDf.df.columns.map((c) => (
                          <td key={c} className="px-2.5 py-1.5 whitespace-nowrap text-slate-800">
                            {String(r[c] ?? 'NA')}
                          </td>
                        ))}
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </>
          ) : (
            <div className="flex-1 flex flex-col items-center justify-center p-6 text-center text-xs text-slate-500">
              Open the Environment tab and click View on any data.frame (such as crops_df or inv_df).
            </div>
          )}
        </div>
      )}

      {/* CONSOLE & PACKAGES PANE */}
      {tab === 'console' && (
        <div className="flex-1 min-h-0 grid grid-cols-1 md:grid-cols-3 divide-y md:divide-y-0 md:divide-x divide-slate-200">
          <div className="md:col-span-2 flex flex-col min-h-0">
            <div className="flex-1 overflow-auto p-3 font-mono text-xs bg-slate-50 space-y-1.5">
              {consoleLogs.length === 0 ? (
                <div className="text-slate-500">
                  Interactive R Console ready. Try: mean(c(1, 10, 25)) or hist(c(2, 4, 4, 8, 12, 16))
                </div>
              ) : (
                consoleLogs.map((l, i) => (
                  <div key={i} className="text-slate-800 whitespace-pre-wrap">
                    {l}
                  </div>
                ))
              )}
            </div>
            <form onSubmit={handleReplSubmit} className="p-2 border-t border-slate-200 bg-white flex items-center gap-2">
              <span className="font-mono text-xs font-bold text-sky-600 pl-1">&gt;</span>
              <input
                type="text"
                aria-label="R Console command input"
                value={replInput}
                onChange={(e) => setReplInput(e.target.value)}
                placeholder='e.g. summary(c(1, 5, 10, 20)) or barplot(c(10, 20), names.arg=c("Hay","Wood"))'
                className="flex-1 text-xs font-mono px-2 py-1 border border-slate-200 rounded focus:outline-none focus:border-sky-500"
              />
              <button
                type="submit"
                className="inline-flex items-center gap-1 px-2.5 py-1 text-xs font-semibold text-white bg-sky-600 hover:bg-sky-700 rounded cursor-pointer"
              >
                <Send className="w-3 h-3" />
                Eval
              </button>
            </form>
          </div>

          <div className="overflow-auto p-3 bg-white">
            <div className="text-xs font-semibold text-slate-800 mb-2">Loaded Packages</div>
            <div className="space-y-2">
              {INSTALLED_R_PACKAGES.map((pkg) => (
                <div key={pkg.name} className="pb-2 border-b border-slate-100 last:border-0">
                  <div className="flex items-center justify-between text-xs font-mono">
                    <span className="font-semibold text-slate-900">{pkg.name}</span>
                    <span className="text-[10px] text-slate-400">{pkg.version}</span>
                  </div>
                  <div className="text-[11px] text-slate-500 mt-0.5">{pkg.desc}</div>
                </div>
              ))}
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
