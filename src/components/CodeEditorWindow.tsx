import { useState } from 'react';
import { Play, Plus, Database, BarChart3, CheckCircle2, AlertCircle } from 'lucide-react';
import { CodeFile, Language, ScriptExecutionResult } from '../types/game';

interface CodeEditorWindowProps {
  files: CodeFile[];
  activeFileId: string;
  onSelectFile: (id: string) => void;
  onUpdateFileContent: (id: string, content: string) => void;
  onCreateFile: (name: string, language: Language) => void;
  onRunFile: (file: CodeFile) => void;
  lastResult: ScriptExecutionResult | null;
  onOpenSqlStudio: () => void;
  onOpenRStudio: () => void;
}

const EXT_FOR_LANG: Record<Language, string> = {
  sql: '.sql',
  java: '.java',
  r: '.R',
  python: '.py',
};

const LANG_ACCENT: Record<Language, string> = {
  sql: 'text-[#F6821F]',
  java: 'text-amber-400',
  r: 'text-sky-400',
  python: 'text-emerald-400',
};

export function CodeEditorWindow({
  files,
  activeFileId,
  onSelectFile,
  onUpdateFileContent,
  onCreateFile,
  onRunFile,
  lastResult,
  onOpenSqlStudio,
  onOpenRStudio,
}: CodeEditorWindowProps) {
  const [creating, setCreating] = useState(false);
  const [newFileBase, setNewFileBase] = useState('custom_query');
  const [newFileLang, setNewFileLang] = useState<Language>('sql');

  const activeFile = files.find((f) => f.id === activeFileId) ?? files[0];
  const lineCount = activeFile ? activeFile.content.split('\n').length : 1;

  const handleCreateSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    const cleaned = newFileBase.trim().replace(/[^a-zA-Z0-9_-]/g, '');
    if (!cleaned) return;
    const ext = EXT_FOR_LANG[newFileLang];
    const finalName = cleaned.endsWith(ext) ? cleaned : `${cleaned}${ext}`;
    onCreateFile(finalName, newFileLang);
    setCreating(false);
    setNewFileBase('script');
  };

  return (
    <div className="flex-1 min-h-0 flex flex-col bg-[#121821]">
      {/* File Tabs Strip */}
      <div className="flex items-center justify-between border-b border-slate-800 bg-[#161E29] px-2 pt-1.5 gap-2">
        <div className="flex items-center gap-1 overflow-x-auto" role="tablist" aria-label="Code files">
          {files.map((file) => {
            const active = file.id === activeFile?.id;
            return (
              <button
                key={file.id}
                type="button"
                role="tab"
                aria-selected={active}
                onClick={() => onSelectFile(file.id)}
                className={`px-3 py-1.5 text-xs font-mono rounded-t-md transition-colors whitespace-nowrap shrink-0 cursor-pointer border-t border-x ${
                  active
                    ? 'bg-[#121821] text-white border-slate-700/80 -mb-px'
                    : 'bg-transparent text-slate-400 border-transparent hover:text-slate-200 hover:bg-slate-800/50'
                }`}
              >
                <span className={`mr-1.5 font-semibold ${LANG_ACCENT[file.language]}`}>
                  {file.language.toUpperCase()}
                </span>
                {file.name}
              </button>
            );
          })}
        </div>

        <button
          type="button"
          onClick={() => setCreating((v) => !v)}
          className="inline-flex items-center gap-1 px-2 py-1 mb-1 text-xs font-medium text-slate-300 hover:text-white hover:bg-slate-700/60 rounded transition-colors whitespace-nowrap shrink-0 cursor-pointer"
        >
          <Plus className="w-3.5 h-3.5" />
          New File
        </button>
      </div>

      {/* Inline New File Creator */}
      {creating && (
        <form
          onSubmit={handleCreateSubmit}
          className="px-3 py-2 bg-[#1A2330] border-b border-slate-800 flex items-center gap-2 text-xs"
        >
          <label htmlFor="new-file-name" className="text-slate-400 whitespace-nowrap">
            File name
          </label>
          <input
            id="new-file-name"
            type="text"
            value={newFileBase}
            onChange={(e) => setNewFileBase(e.target.value)}
            placeholder="my_query"
            className="flex-1 min-w-0 px-2.5 py-1 rounded bg-[#0E141B] border border-slate-700 text-slate-100 font-mono focus:outline-none focus:border-[#F6821F]"
          />
          <label htmlFor="new-file-ext" className="sr-only">
            Language extension
          </label>
          <select
            id="new-file-ext"
            value={newFileLang}
            onChange={(e) => setNewFileLang(e.target.value as Language)}
            className="px-2 py-1 rounded bg-[#0E141B] border border-slate-700 text-slate-100 font-mono"
          >
            <option value="sql">.sql (SQLite)</option>
            <option value="java">.java (Full OOP)</option>
            <option value="r">.R (RStudio)</option>
            <option value="python">.py (Python)</option>
          </select>
          <button
            type="submit"
            className="px-3 py-1 rounded bg-[#F6821F] hover:bg-[#E07114] text-white font-semibold cursor-pointer"
          >
            Create
          </button>
        </form>
      )}

      {/* Action Toolbar */}
      {activeFile && (
        <div className="px-3.5 py-2 border-b border-slate-800/80 flex items-center justify-between gap-2 text-xs bg-[#141B25]">
          <div className="text-slate-400 truncate">
            <span className="font-mono text-slate-200">{activeFile.name}</span>
            <span className="mx-2 text-slate-600">·</span>
            <span>
              {activeFile.language === 'sql'
                ? 'SQLite 3 WASM (Live Game DB)'
                : activeFile.language === 'java'
                  ? 'Java OOP Runtime (Classes, Constructors, Interfaces)'
                  : activeFile.language === 'r'
                    ? 'RStudio Runtime (Plots, lm, data.frame, SQLite Bridge)'
                    : 'Python Farm Runtime'}
            </span>
          </div>

          <div className="flex items-center gap-2 shrink-0">
            {activeFile.language === 'sql' && (
              <button
                type="button"
                onClick={onOpenSqlStudio}
                className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded bg-slate-800 hover:bg-slate-700 text-slate-200 font-medium cursor-pointer whitespace-nowrap"
              >
                <Database className="w-3.5 h-3.5 text-[#F6821F]" />
                D1 Studio
              </button>
            )}
            {activeFile.language === 'r' && (
              <button
                type="button"
                onClick={onOpenRStudio}
                className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded bg-slate-800 hover:bg-slate-700 text-slate-200 font-medium cursor-pointer whitespace-nowrap"
              >
                <BarChart3 className="w-3.5 h-3.5 text-sky-400" />
                RStudio Plots
              </button>
            )}
            <button
              type="button"
              onClick={() => onRunFile(activeFile)}
              className="inline-flex items-center gap-1.5 px-3 py-1 rounded bg-[#F6821F] hover:bg-[#E07114] text-white font-semibold cursor-pointer whitespace-nowrap"
            >
              <Play className="w-3 h-3 fill-current" />
              Run {EXT_FOR_LANG[activeFile.language]}
            </button>
          </div>
        </div>
      )}

      {/* Code Textarea with Line Numbers */}
      {activeFile && (
        <div className="flex-1 min-h-0 flex overflow-hidden bg-[#0E141B]">
          <div
            aria-hidden="true"
            className="w-10 shrink-0 py-3 pr-2 text-right font-mono text-[11px] leading-[1.6] text-slate-600 select-none bg-[#101720] border-r border-slate-800/70 overflow-hidden"
          >
            {Array.from({ length: Math.max(lineCount, 18) }, (_, i) => (
              <div key={i}>{i + 1}</div>
            ))}
          </div>
          <textarea
            aria-label={`Code editor for ${activeFile.name}`}
            spellCheck={false}
            value={activeFile.content}
            onChange={(e) => onUpdateFileContent(activeFile.id, e.target.value)}
            className="code-input flex-1 h-full p-3 bg-transparent text-slate-100 text-xs leading-[1.6] resize-none focus:outline-none overflow-auto whitespace-pre"
          />
        </div>
      )}

      {/* Execution Output Drawer */}
      <div
        data-testid="editor-output"
        className="h-32 shrink-0 border-t border-slate-800 bg-[#111720] flex flex-col overflow-hidden"
      >
        <div className="px-3.5 py-1.5 border-b border-slate-800/80 flex items-center justify-between text-[11px] text-slate-400">
          <span className="font-semibold text-slate-300">Execution Output</span>
          {lastResult && (
            <span className="font-mono flex items-center gap-1.5">
              {lastResult.error ? (
                <>
                  <AlertCircle className="w-3.5 h-3.5 text-rose-400" />
                  <span className="text-rose-400">Error</span>
                </>
              ) : (
                <>
                  <CheckCircle2 className="w-3.5 h-3.5 text-emerald-400" />
                  <span className="text-emerald-400">
                    {lastResult.language === 'java' && lastResult.javaStats
                      ? `${lastResult.javaStats.interfaces.length} interface · ${lastResult.javaStats.classes.length} classes · ${lastResult.javaStats.objectsCreated} object(s)`
                      : lastResult.language === 'sql' && lastResult.sqlResults
                        ? `${lastResult.sqlResults.length} query result(s)`
                        : lastResult.language === 'r' && lastResult.rPlots
                          ? `${lastResult.rPlots.length} plot(s) · ${lastResult.rEnv?.length ?? 0} env object(s)`
                          : `${lastResult.actions.length} drone action(s)`}
                  </span>
                </>
              )}
            </span>
          )}
        </div>

        <div className="flex-1 overflow-auto p-3 font-mono text-xs space-y-2">
          {!lastResult ? (
            <div className="text-slate-500">
              Click Run to execute {activeFile?.name} against the live farm and SQLite database.
            </div>
          ) : (
            <>
              {lastResult.error && (
                <div className="p-2 rounded bg-rose-950/60 border border-rose-800/70 text-rose-200">
                  {lastResult.error}
                </div>
              )}

              {lastResult.logs.map((line, i) => (
                <div key={i} className="text-slate-200 whitespace-pre-wrap">
                  {line}
                </div>
              ))}

              {/* Compact SQL result preview when running .sql files */}
              {lastResult.sqlResults &&
                lastResult.sqlResults.map((res, idx) => (
                  <div key={idx} className="border border-slate-800 rounded overflow-hidden">
                    <div className="px-2.5 py-1 bg-slate-900/90 text-[11px] text-slate-400 flex items-center justify-between">
                      <span>
                        Result #{idx + 1} · {res.rowCount} rows · {res.executionMs}ms
                      </span>
                      {res.error && <span className="text-rose-400">{res.error}</span>}
                    </div>
                    {res.columns.length > 0 && (
                      <div className="overflow-x-auto">
                        <table className="w-full text-left text-[11px] border-collapse tabular-nums">
                          <thead>
                            <tr className="border-b border-slate-800 text-slate-400 bg-slate-900/40">
                              {res.columns.map((col) => (
                                <th key={col} className="px-2.5 py-1 font-medium whitespace-nowrap">
                                  {col}
                                </th>
                              ))}
                            </tr>
                          </thead>
                          <tbody>
                            {res.rows.slice(0, 8).map((row, rIdx) => (
                              <tr key={rIdx} className="border-b border-slate-800/50 text-slate-200">
                                {row.map((cell, cIdx) => (
                                  <td key={cIdx} className="px-2.5 py-1 whitespace-nowrap">
                                    {cell === null ? 'NULL' : String(cell)}
                                  </td>
                                ))}
                              </tr>
                            ))}
                          </tbody>
                        </table>
                      </div>
                    )}
                  </div>
                ))}
            </>
          )}
        </div>
      </div>
    </div>
  );
}
