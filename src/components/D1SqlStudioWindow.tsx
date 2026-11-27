import { useMemo, useState } from 'react';
import {
  Play,
  Table2,
  TerminalSquare,
  Network,
  Search,
  Download,
  RefreshCw,
  KeyRound,
  Link2,
  ArrowUpDown,
} from 'lucide-react';
import { D1_PRESET_QUERIES } from '../engine/sqliteEngine';
import { SqlQueryResult, SqlTableMeta } from '../types/game';

interface D1SqlStudioWindowProps {
  tables: SqlTableMeta[];
  activeTableData: { columns: string[]; rows: (string | number | null)[][] } | null;
  selectedTableName: string;
  onSelectTable: (name: string) => void;
  sqlInput: string;
  onChangeSqlInput: (sql: string) => void;
  onExecuteSql: (sql: string) => void;
  results: SqlQueryResult[];
  queryHistory: string[];
  onRefreshSchema: () => void;
  onLoadIntoSqlFile: (sql: string) => void;
}

type StudioTab = 'console' | 'tables' | 'erd';

export function D1SqlStudioWindow({
  tables,
  activeTableData,
  selectedTableName,
  onSelectTable,
  sqlInput,
  onChangeSqlInput,
  onExecuteSql,
  results,
  queryHistory,
  onRefreshSchema,
  onLoadIntoSqlFile,
}: D1SqlStudioWindowProps) {
  const [tab, setTab] = useState<StudioTab>('console');
  const [tableFilter, setTableFilter] = useState('');
  const [rowSearch, setRowSearch] = useState('');
  const [sortColIdx, setSortColIdx] = useState<number | null>(null);
  const [sortAsc, setSortAsc] = useState(true);

  const filteredTables = useMemo(
    () => tables.filter((t) => t.name.toLowerCase().includes(tableFilter.toLowerCase())),
    [tables, tableFilter]
  );

  const activeTableMeta = tables.find((t) => t.name === selectedTableName) ?? tables[0];

  const sortedFilteredRows = useMemo(() => {
    if (!activeTableData) return [];
    let rows = activeTableData.rows;
    if (rowSearch.trim()) {
      const q = rowSearch.toLowerCase();
      rows = rows.filter((r) => r.some((cell) => String(cell ?? '').toLowerCase().includes(q)));
    }
    if (sortColIdx !== null) {
      rows = [...rows].sort((a, b) => {
        const av = a[sortColIdx];
        const bv = b[sortColIdx];
        if (typeof av === 'number' && typeof bv === 'number') {
          return sortAsc ? av - bv : bv - av;
        }
        return sortAsc
          ? String(av ?? '').localeCompare(String(bv ?? ''))
          : String(bv ?? '').localeCompare(String(av ?? ''));
      });
    }
    return rows;
  }, [activeTableData, rowSearch, sortColIdx, sortAsc]);

  const handleSort = (idx: number) => {
    if (sortColIdx === idx) setSortAsc((v) => !v);
    else {
      setSortColIdx(idx);
      setSortAsc(true);
    }
  };

  const exportCsv = (columns: string[], rows: (string | number | null)[][], filename: string) => {
    const header = columns.join(',');
    const body = rows
      .map((r) =>
        r
          .map((cell) => {
            const s = cell === null ? '' : String(cell);
            return s.includes(',') || s.includes('"') ? `"${s.replace(/"/g, '""')}"` : s;
          })
          .join(',')
      )
      .join('\n');
    const blob = new Blob([`${header}\n${body}`], { type: 'text/csv;charset=utf-8;' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = filename;
    a.click();
    URL.revokeObjectURL(url);
  };

  // Compact 3-column ERD layout fitting cleanly inside the D1 Studio pane
  const erdPositions: Record<string, { x: number; y: number }> = {
    crops: { x: 16, y: 16 },
    planting_costs: { x: 242, y: 16 },
    player_resources: { x: 468, y: 16 },
    farm_tiles: { x: 16, y: 204 },
    harvest_log: { x: 242, y: 204 },
    upgrades: { x: 468, y: 204 },
  };

  const getErdPos = (name: string, idx: number) =>
    erdPositions[name] ?? { x: 16 + (idx % 3) * 226, y: 392 + Math.floor(idx / 3) * 184 };

  return (
    <div className="flex-1 min-h-0 flex bg-white text-slate-900">
      {/* Cloudflare D1 Left Schema Sidebar */}
      <aside className="w-48 shrink-0 border-r border-slate-200 bg-slate-50/80 flex flex-col">
        <div className="p-2.5 border-b border-slate-200">
          <div className="flex items-center justify-between mb-2">
            <span className="text-[11px] font-semibold text-slate-500">
              farm_game.sqlite
            </span>
            <button
              type="button"
              onClick={onRefreshSchema}
              aria-label="Refresh SQLite schema"
              className="p-1 text-slate-500 hover:text-slate-900 rounded hover:bg-slate-200/70 cursor-pointer"
            >
              <RefreshCw className="w-3 h-3" />
            </button>
          </div>
          <div className="relative">
            <Search className="w-3.5 h-3.5 text-slate-400 absolute left-2 top-1/2 -translate-y-1/2" />
            <input
              type="text"
              aria-label="Filter database tables"
              value={tableFilter}
              onChange={(e) => setTableFilter(e.target.value)}
              placeholder="Filter tables..."
              className="w-full pl-7 pr-2 py-1 text-xs bg-white border border-slate-200 rounded focus:outline-none focus:border-[#F6821F]"
            />
          </div>
        </div>

        <div className="flex-1 overflow-y-auto p-1.5 space-y-0.5">
          {filteredTables.map((t) => {
            const active = t.name === selectedTableName;
            return (
              <button
                key={t.name}
                type="button"
                onClick={() => {
                  onSelectTable(t.name);
                  setTab('tables');
                  setSortColIdx(null);
                  setRowSearch('');
                }}
                className={`w-full px-2 py-1.5 rounded text-left text-xs flex items-center justify-between gap-2 transition-colors cursor-pointer ${
                  active
                    ? 'bg-[#FFF3E6] text-[#C2410C] font-semibold'
                    : 'text-slate-700 hover:bg-slate-200/60'
                }`}
              >
                <span className="font-mono truncate">{t.name}</span>
                <span className="text-[11px] font-mono tabular-nums text-slate-500 shrink-0">
                  {t.rowCount}
                </span>
              </button>
            );
          })}
        </div>

        <div className="p-2.5 border-t border-slate-200 text-[11px] text-slate-500 font-mono">
          {tables.length} relations · SQLite 3
        </div>
      </aside>

      {/* Main D1 Content Area */}
      <div className="flex-1 min-w-0 flex flex-col">
        {/* D1 Studio Sub-Navigation */}
        <div className="px-4 py-2 border-b border-slate-200 flex items-center justify-between gap-3 bg-white">
          <div className="flex items-center gap-1 p-0.5 bg-slate-100 rounded-md" role="tablist" aria-label="SQL Studio views">
            <button
              type="button"
              role="tab"
              aria-selected={tab === 'console'}
              onClick={() => setTab('console')}
              className={`inline-flex items-center gap-1.5 px-3 py-1 text-xs font-medium rounded transition-colors cursor-pointer whitespace-nowrap ${
                tab === 'console'
                  ? 'bg-white text-slate-900 shadow-xs'
                  : 'text-slate-600 hover:text-slate-900'
              }`}
            >
              <TerminalSquare className="w-3.5 h-3.5 text-[#F6821F]" />
              Console
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={tab === 'tables'}
              onClick={() => setTab('tables')}
              className={`inline-flex items-center gap-1.5 px-3 py-1 text-xs font-medium rounded transition-colors cursor-pointer whitespace-nowrap ${
                tab === 'tables'
                  ? 'bg-white text-slate-900 shadow-xs'
                  : 'text-slate-600 hover:text-slate-900'
              }`}
            >
              <Table2 className="w-3.5 h-3.5 text-[#F6821F]" />
              Tables
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={tab === 'erd'}
              onClick={() => setTab('erd')}
              className={`inline-flex items-center gap-1.5 px-3 py-1 text-xs font-medium rounded transition-colors cursor-pointer whitespace-nowrap ${
                tab === 'erd'
                  ? 'bg-white text-slate-900 shadow-xs'
                  : 'text-slate-600 hover:text-slate-900'
              }`}
            >
              <Network className="w-3.5 h-3.5 text-[#F6821F]" />
              Schema & ERD
            </button>
          </div>

          <div className="text-xs text-slate-500 font-mono truncate">
            D1 Local · Live Sync
          </div>
        </div>

        {/* CONSOLE TAB */}
        {tab === 'console' && (
          <div className="flex-1 min-h-0 flex flex-col">
            {/* Preset Query Selector */}
            <div className="px-4 py-2 border-b border-slate-200 bg-slate-50/70 flex items-center gap-2 overflow-x-auto">
              <span className="text-[11px] font-medium text-slate-500 whitespace-nowrap">
                Templates:
              </span>
              {D1_PRESET_QUERIES.map((preset) => (
                <button
                  key={preset.label}
                  type="button"
                  onClick={() => {
                    onChangeSqlInput(preset.sql);
                    onExecuteSql(preset.sql);
                  }}
                  title={preset.description}
                  className="px-2.5 py-1 text-xs font-medium rounded border border-slate-200 bg-white hover:border-[#F6821F] hover:text-[#C2410C] text-slate-700 transition-colors whitespace-nowrap shrink-0 cursor-pointer"
                >
                  {preset.label}
                </button>
              ))}
            </div>

            {/* SQL Input */}
            <div className="p-3 border-b border-slate-200 bg-white">
              <textarea
                aria-label="Cloudflare D1 SQL Console input"
                rows={4}
                spellCheck={false}
                value={sqlInput}
                onChange={(e) => onChangeSqlInput(e.target.value)}
                placeholder="Write SQLite SQL or type /tables..."
                className="code-input w-full p-2.5 text-xs bg-slate-50 border border-slate-200 rounded-md text-slate-900 focus:outline-none focus:border-[#F6821F] focus:bg-white resize-y"
              />
              <div className="mt-2 flex items-center justify-between gap-2">
                <div className="flex items-center gap-2 text-[11px] text-slate-500">
                  <span>Supports SQLite 3, JOIN, CTE, window functions, and /tables</span>
                  {queryHistory.length > 0 && (
                    <select
                      aria-label="Recent SQL query history"
                      defaultValue=""
                      onChange={(e) => {
                        if (e.target.value) onChangeSqlInput(e.target.value);
                      }}
                      className="max-w-[160px] px-1.5 py-0.5 text-[11px] bg-slate-100 border border-slate-200 rounded text-slate-700"
                    >
                      <option value="">History ({queryHistory.length})</option>
                      {queryHistory.map((h, idx) => (
                        <option key={idx} value={h}>
                          {h.replace(/\s+/g, ' ').slice(0, 42)}
                        </option>
                      ))}
                    </select>
                  )}
                </div>

                <div className="flex items-center gap-2">
                  <button
                    type="button"
                    onClick={() => onLoadIntoSqlFile(sqlInput)}
                    className="px-2.5 py-1.5 text-xs font-medium text-slate-700 hover:bg-slate-100 border border-slate-200 rounded-md cursor-pointer whitespace-nowrap"
                  >
                    Open as .sql
                  </button>
                  <button
                    type="button"
                    onClick={() => onExecuteSql(sqlInput)}
                    className="inline-flex items-center gap-1.5 px-3.5 py-1.5 text-xs font-semibold text-white bg-[#F6821F] hover:bg-[#E07114] rounded-md transition-colors cursor-pointer whitespace-nowrap"
                  >
                    <Play className="w-3 h-3 fill-current" />
                    Execute
                  </button>
                </div>
              </div>
            </div>

            {/* Results Grid */}
            <div className="flex-1 min-h-0 overflow-auto p-3 space-y-3 bg-slate-50/50" data-testid="d1-console-results">
              {results.length === 0 ? (
                <div className="py-8 text-center text-xs text-slate-500">
                  Run a query or select a template above to inspect live farm data.
                </div>
              ) : (
                results.map((res, idx) => (
                  <div key={idx} className="bg-white border border-slate-200 rounded-md overflow-hidden">
                    <div className="px-3 py-1.5 bg-slate-50 border-b border-slate-200 flex items-center justify-between text-[11px] text-slate-600 font-mono">
                      <span>
                        {res.statementType} · {res.rowCount} row(s) · {res.executionMs} ms
                        {res.changes > 0 ? ` · ${res.changes} modified` : ''}
                      </span>
                      {res.columns.length > 0 && (
                        <button
                          type="button"
                          onClick={() => exportCsv(res.columns, res.rows, `d1_query_${idx + 1}.csv`)}
                          className="inline-flex items-center gap-1 text-slate-600 hover:text-[#C2410C] cursor-pointer"
                        >
                          <Download className="w-3 h-3" />
                          CSV
                        </button>
                      )}
                    </div>

                    {res.error ? (
                      <div className="p-3 text-xs font-mono text-rose-700 bg-rose-50">
                        SQLite Error: {res.error}
                      </div>
                    ) : res.columns.length === 0 ? (
                      <div className="p-3 text-xs text-emerald-700 bg-emerald-50/50">
                        Statement executed cleanly ({res.changes} row change(s)).
                      </div>
                    ) : (
                      <div className="overflow-x-auto">
                        <table className="w-full text-left text-xs border-collapse tabular-nums">
                          <thead>
                            <tr className="border-b border-slate-200 bg-slate-50/70 text-slate-600 font-mono text-[11px]">
                              {res.columns.map((c) => (
                                <th key={c} className="px-3 py-2 font-semibold whitespace-nowrap">
                                  {c}
                                </th>
                              ))}
                            </tr>
                          </thead>
                          <tbody>
                            {res.rows.map((row, rIdx) => (
                              <tr
                                key={rIdx}
                                className="border-b border-slate-100 hover:bg-orange-50/40 text-slate-800"
                              >
                                {row.map((cell, cIdx) => (
                                  <td
                                    key={cIdx}
                                    className={`px-3 py-1.5 whitespace-nowrap font-mono ${
                                      typeof cell === 'number' ? 'text-right text-slate-900' : 'text-left'
                                    }`}
                                  >
                                    {cell === null ? (
                                      <span className="text-slate-400 italic">NULL</span>
                                    ) : (
                                      String(cell)
                                    )}
                                  </td>
                                ))}
                              </tr>
                            ))}
                          </tbody>
                        </table>
                      </div>
                    )}
                  </div>
                ))
              )}
            </div>
          </div>
        )}

        {/* TABLES BROWSER TAB */}
        {tab === 'tables' && (
          <div className="flex-1 min-h-0 flex flex-col">
            <div className="px-4 py-2 border-b border-slate-200 bg-slate-50/70 flex items-center justify-between gap-3">
              <div className="flex items-center gap-2 min-w-0">
                <span className="font-mono text-xs font-semibold text-slate-900 truncate">
                  {activeTableMeta?.name ?? 'Select a table'}
                </span>
                <span className="text-xs text-slate-500 font-mono tabular-nums">
                  · {sortedFilteredRows.length} rows
                </span>
              </div>

              <div className="flex items-center gap-2">
                <div className="relative">
                  <Search className="w-3.5 h-3.5 text-slate-400 absolute left-2 top-1/2 -translate-y-1/2" />
                  <input
                    type="text"
                    aria-label="Search table rows"
                    value={rowSearch}
                    onChange={(e) => setRowSearch(e.target.value)}
                    placeholder="Filter rows..."
                    className="pl-7 pr-2 py-1 text-xs bg-white border border-slate-200 rounded focus:outline-none focus:border-[#F6821F]"
                  />
                </div>
                {activeTableData && (
                  <button
                    type="button"
                    onClick={() =>
                      exportCsv(activeTableData.columns, sortedFilteredRows, `${selectedTableName}.csv`)
                    }
                    className="inline-flex items-center gap-1 px-2.5 py-1 text-xs font-medium text-slate-700 bg-white border border-slate-200 hover:border-slate-300 rounded cursor-pointer"
                  >
                    <Download className="w-3.5 h-3.5" />
                    Export CSV
                  </button>
                )}
              </div>
            </div>

            <div className="flex-1 min-h-0 overflow-auto bg-white" data-testid="d1-table-browser">
              {activeTableData && activeTableData.columns.length > 0 ? (
                <table className="w-full text-left text-xs border-collapse tabular-nums">
                  <thead className="sticky top-0 bg-slate-50 border-b border-slate-200 z-10">
                    <tr>
                      {activeTableData.columns.map((col, idx) => {
                        const colMeta = activeTableMeta?.columns.find((c) => c.name === col);
                        return (
                          <th key={col} className="px-3 py-2 font-mono text-[11px] text-slate-700 whitespace-nowrap">
                            <button
                              type="button"
                              onClick={() => handleSort(idx)}
                              className="inline-flex items-center gap-1.5 hover:text-[#C2410C] cursor-pointer"
                            >
                              {colMeta?.pk && <KeyRound className="w-3 h-3 text-[#F6821F]" />}
                              <span className="font-semibold">{col}</span>
                              <span className="text-[10px] text-slate-400 font-normal">
                                {colMeta?.type ?? 'TEXT'}
                              </span>
                              <ArrowUpDown className="w-2.5 h-2.5 text-slate-400" />
                            </button>
                          </th>
                        );
                      })}
                    </tr>
                  </thead>
                  <tbody>
                    {sortedFilteredRows.map((row, rIdx) => (
                      <tr key={rIdx} className="border-b border-slate-100 hover:bg-orange-50/40">
                        {row.map((cell, cIdx) => (
                          <td
                            key={cIdx}
                            className={`px-3 py-1.5 font-mono whitespace-nowrap max-w-[260px] truncate ${
                              typeof cell === 'number' ? 'text-right text-slate-900' : 'text-slate-700'
                            }`}
                            title={cell === null ? 'NULL' : String(cell)}
                          >
                            {cell === null ? <span className="text-slate-400 italic">NULL</span> : String(cell)}
                          </td>
                        ))}
                      </tr>
                    ))}
                  </tbody>
                </table>
              ) : (
                <div className="p-8 text-center text-xs text-slate-500">
                  No rows found in {selectedTableName}.
                </div>
              )}
            </div>
          </div>
        )}

        {/* SCHEMA & ERD VISUALIZER TAB */}
        {tab === 'erd' && (
          <div className="flex-1 min-h-0 overflow-auto bg-slate-50 p-4" data-testid="d1-erd-view">
            <div className="mb-3 flex items-center justify-between text-xs text-slate-600">
              <span>Live SQLite Entity-Relationship Diagram (PK & Foreign Key links)</span>
              <span className="font-mono text-[11px] text-slate-500">
                Click any table card to browse its rows
              </span>
            </div>

            <div className="relative min-w-[686px] min-h-[396px] bg-white border border-slate-200 rounded-lg overflow-hidden">
              {/* SVG Foreign Key Connector Lines */}
              <svg
                className="absolute inset-0 w-full h-full pointer-events-none"
                viewBox="0 0 686 396"
                preserveAspectRatio="none"
              >
                {tables.map((t, idx) =>
                  t.foreignKeys.map((fk, fkIdx) => {
                    const from = getErdPos(t.name, idx);
                    const toIdx = tables.findIndex((x) => x.name === fk.toTable);
                    if (toIdx === -1) return null;
                    const to = getErdPos(fk.toTable, toIdx);
                    const x1 = from.x + 101;
                    const y1 = from.y + 34;
                    const x2 = to.x + 101;
                    const y2 = to.y + 34;
                    const midX = (x1 + x2) / 2;
                    return (
                      <g key={`${t.name}-${fk.fromColumn}-${fkIdx}`}>
                        <path
                          d={`M ${x1} ${y1} C ${midX} ${y1}, ${midX} ${y2}, ${x2} ${y2}`}
                          fill="none"
                          stroke="#F6821F"
                          strokeWidth="1.75"
                          strokeDasharray="4 3"
                          opacity="0.75"
                        />
                        <circle cx={x1} cy={y1} r="3.5" fill="#F6821F" />
                        <circle cx={x2} cy={y2} r="3.5" fill="#0F172A" />
                      </g>
                    );
                  })
                )}
              </svg>

              {/* Table Cards */}
              {tables.map((t, idx) => {
                const pos = getErdPos(t.name, idx);
                return (
                  <button
                    key={t.name}
                    type="button"
                    onClick={() => {
                      onSelectTable(t.name);
                      setTab('tables');
                    }}
                    style={{ left: `${pos.x}px`, top: `${pos.y}px`, width: '202px' }}
                    className="absolute text-left bg-white border border-slate-200 hover:border-[#F6821F] rounded-md shadow-xs overflow-hidden transition-colors cursor-pointer"
                  >
                    <div className="px-2.5 py-1 bg-slate-900 text-white flex items-center justify-between text-[11px] font-mono">
                      <span className="font-semibold">{t.name}</span>
                      <span className="text-slate-400 tabular-nums">{t.rowCount}r</span>
                    </div>
                    <div className="divide-y divide-slate-100 max-h-[132px] overflow-y-auto">
                      {t.columns.slice(0, 7).map((col) => {
                        const isFk = t.foreignKeys.some((fk) => fk.fromColumn === col.name);
                        return (
                          <div
                            key={col.name}
                            className="px-2.5 py-1 flex items-center justify-between text-[10px] font-mono"
                          >
                            <span className="flex items-center gap-1 text-slate-800 truncate">
                              {col.pk && <KeyRound className="w-2.5 h-2.5 text-[#F6821F] shrink-0" />}
                              {isFk && <Link2 className="w-2.5 h-2.5 text-sky-600 shrink-0" />}
                              {col.name}
                            </span>
                            <span className="text-slate-400 shrink-0">{col.type}</span>
                          </div>
                        );
                      })}
                    </div>
                  </button>
                );
              })}
            </div>
          </div>
        )}
      </div>
    </div>
  );
}
