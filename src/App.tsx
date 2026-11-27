import { useCallback, useEffect, useRef, useState } from 'react';
import {
  createInitialGameState,
  DEFAULT_FILES,
  UPGRADE_NODES,
} from './data/gameData';
import {
  CodeFile,
  DroneAction,
  FloatingWindowId,
  GameState,
  Language,
  REnvVariable,
  RPlotSpec,
  ResourceId,
  ScriptExecutionResult,
  SqlQueryResult,
  SqlTableMeta,
  WindowState,
} from './types/game';
import {
  applyDroneAction,
  cloneGameState,
  stepFarmGrowth,
  unlockUpgradeNode,
} from './engine/farmSimulation';
import { D1_PRESET_QUERIES, FarmDatabase } from './engine/sqliteEngine';
import { executeJavaScript } from './engine/javaEngine';
import { executeRScript } from './engine/rEngine';
import { executePythonScript } from './engine/pythonEngine';
import { TopBar } from './components/TopBar';
import { FarmCanvas } from './components/FarmCanvas';
import { FloatingWindow } from './components/FloatingWindow';
import { CodeEditorWindow } from './components/CodeEditorWindow';
import { D1SqlStudioWindow } from './components/D1SqlStudioWindow';
import { RStudioWindow } from './components/RStudioWindow';
import { UpgradeTreeWindow } from './components/UpgradeTreeWindow';
import { InfoWindow } from './components/InfoWindow';
import { LinuxGuideWindow } from './components/LinuxGuideWindow';

function createInitialWindows(): Record<FloatingWindowId, WindowState> {
  const vw = typeof window !== 'undefined' ? window.innerWidth : 1440;
  const rightX = Math.max(464, Math.min(474, vw - 600));
  const rightW = Math.max(520, Math.min(946, vw - rightX - 18));

  return {
    editor: {
      id: 'editor',
      title: 'Code Editor — Multi-Language (.sql / .java / .R / .py)',
      open: true,
      minimized: false,
      x: rightX,
      y: 54,
      width: rightW,
      height: 386,
      zIndex: 21,
    },
    sqlStudio: {
      id: 'sqlStudio',
      title: 'Cloudflare D1 Studio — farm_game.sqlite',
      open: true,
      minimized: false,
      x: rightX,
      y: 448,
      width: rightW,
      height: 384,
      zIndex: 20,
    },
    rStudio: {
      id: 'rStudio',
      title: 'RStudio Workbench — Plots, Environment & Console',
      open: false,
      minimized: false,
      x: Math.max(40, Math.round((vw - 820) / 2)),
      y: 78,
      width: Math.min(820, vw - 48),
      height: 580,
      zIndex: 22,
    },
    upgrades: {
      id: 'upgrades',
      title: 'Extended Upgrade & Unlock Tree — Farm, Java, R & SQL',
      open: false,
      minimized: false,
      x: Math.max(40, Math.round((vw - 860) / 2)),
      y: 72,
      width: Math.min(860, vw - 48),
      height: 610,
      zIndex: 23,
    },
    info: {
      id: 'info',
      title: 'Info & API Reference — Multi-Language Edition',
      open: false,
      minimized: false,
      x: Math.max(40, Math.round((vw - 820) / 2) + 20),
      y: 86,
      width: Math.min(820, vw - 48),
      height: 570,
      zIndex: 24,
    },
    linuxGuide: {
      id: 'linuxGuide',
      title: 'Linux / Omarchy External Editor Guide (Steam Proton)',
      open: false,
      minimized: false,
      x: Math.max(40, Math.round((vw - 760) / 2) + 30),
      y: 74,
      width: Math.min(760, vw - 48),
      height: 615,
      zIndex: 25,
    },
  };
}

export default function App() {
  const [gameState, setGameState] = useState<GameState>(() => createInitialGameState());
  const [files, setFiles] = useState<CodeFile[]>(() => DEFAULT_FILES);
  const [activeFileId, setActiveFileId] = useState<string>(DEFAULT_FILES[0].id);
  const [windows, setWindows] = useState<Record<FloatingWindowId, WindowState>>(() =>
    createInitialWindows()
  );
  const [focusedWindow, setFocusedWindow] = useState<FloatingWindowId>('editor');
  const zCounterRef = useRef<number>(30);

  // SQLite / Cloudflare D1 Studio state
  const dbRef = useRef<FarmDatabase | null>(null);
  const [dbReady, setDbReady] = useState(false);
  const [tablesMeta, setTablesMeta] = useState<SqlTableMeta[]>([]);
  const [selectedTableName, setSelectedTableName] = useState<string>('crops');
  const [activeTableData, setActiveTableData] = useState<{
    columns: string[];
    rows: (string | number | null)[][];
  } | null>(null);
  const [d1SqlInput, setD1SqlInput] = useState<string>(D1_PRESET_QUERIES[0].sql);
  const [d1Results, setD1Results] = useState<SqlQueryResult[]>([]);
  const [queryHistory, setQueryHistory] = useState<string[]>([D1_PRESET_QUERIES[0].sql]);

  // Code Execution & Drone Animation state
  const [lastResult, setLastResult] = useState<ScriptExecutionResult | null>(null);
  const [isExecuting, setIsExecuting] = useState(false);
  const animTimerRef = useRef<number | null>(null);

  // RStudio state
  const [rPlots, setRPlots] = useState<RPlotSpec[]>([]);
  const [rEnv, setREnv] = useState<REnvVariable[]>([]);
  const [rConsoleLogs, setRConsoleLogs] = useState<string[]>([]);
  const rEnvMapRef = useRef<Map<string, any>>(new Map());

  // Multi-Language Info Window state
  const [infoLanguage, setInfoLanguage] = useState<Language>('java');

  const refreshSqlViews = useCallback((tableToRead?: string) => {
    const db = dbRef.current;
    if (!db) return;
    const meta = db.getSchemaMetadata();
    setTablesMeta(meta);
    const target = tableToRead ?? selectedTableName;
    const validTarget = meta.some((m) => m.name === target) ? target : meta[0]?.name ?? 'crops';
    if (validTarget !== target) setSelectedTableName(validTarget);
    const res = db.executeSingle(`SELECT * FROM "${validTarget.replace(/"/g, '""')}";`);
    setActiveTableData(res.error ? null : { columns: res.columns, rows: res.rows });
  }, [selectedTableName]);

  // Initialize real SQLite WASM DB on mount
  useEffect(() => {
    let active = true;
    FarmDatabase.create(gameState)
      .then((db) => {
        if (!active) {
          db.close();
          return;
        }
        dbRef.current = db;
        setDbReady(true);
        const meta = db.getSchemaMetadata();
        setTablesMeta(meta);
        const cropsRes = db.executeSingle('SELECT * FROM crops;');
        setActiveTableData({ columns: cropsRes.columns, rows: cropsRes.rows });
        // Run initial D1 Carrot Planting Cost query so Studio opens populated
        const initialRes = db.executeScript(D1_PRESET_QUERIES[0].sql);
        setD1Results(initialRes);
      })
      .catch((err) => {
        console.error('Failed to initialize SQLite WASM:', err);
      });
    return () => {
      active = false;
      if (dbRef.current) {
        dbRef.current.close();
        dbRef.current = null;
      }
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // Live-sync gameState -> SQLite whenever farm state or upgrades change
  useEffect(() => {
    if (!dbReady || !dbRef.current) return;
    dbRef.current.syncFromGameState(gameState);
    refreshSqlViews(selectedTableName);
  }, [gameState, dbReady, selectedTableName, refreshSqlViews]);

  // Cleanup animation timers on unmount
  useEffect(() => {
    return () => {
      if (animTimerRef.current !== null) {
        window.clearTimeout(animTimerRef.current);
      }
    };
  }, []);

  const focusWindow = useCallback((id: FloatingWindowId) => {
    zCounterRef.current += 1;
    const nextZ = zCounterRef.current;
    setFocusedWindow(id);
    setWindows((prev) => ({
      ...prev,
      [id]: { ...prev[id], open: true, minimized: false, zIndex: nextZ },
    }));
  }, []);

  const toggleWindow = useCallback(
    (id: FloatingWindowId) => {
      setWindows((prev) => {
        const current = prev[id];
        if (current.open && focusedWindow === id && !current.minimized) {
          return { ...prev, [id]: { ...current, open: false } };
        }
        zCounterRef.current += 1;
        setFocusedWindow(id);
        return {
          ...prev,
          [id]: { ...current, open: true, minimized: false, zIndex: zCounterRef.current },
        };
      });
    },
    [focusedWindow]
  );

  const moveWindow = useCallback((id: FloatingWindowId, x: number, y: number) => {
    setWindows((prev) => ({
      ...prev,
      [id]: { ...prev[id], x, y },
    }));
  }, []);

  const closeWindow = useCallback((id: FloatingWindowId) => {
    setWindows((prev) => ({
      ...prev,
      [id]: { ...prev[id], open: false },
    }));
  }, []);

  const toggleMinimizeWindow = useCallback((id: FloatingWindowId) => {
    setWindows((prev) => ({
      ...prev,
      [id]: { ...prev[id], minimized: !prev[id].minimized },
    }));
  }, []);

  const stopExecution = useCallback(() => {
    if (animTimerRef.current !== null) {
      window.clearTimeout(animTimerRef.current);
      animTimerRef.current = null;
    }
    setIsExecuting(false);
  }, []);

  const animateDroneActions = useCallback(
    (actions: DroneAction[], language: Language) => {
      if (actions.length === 0) return;
      stopExecution();
      setIsExecuting(true);
      let idx = 0;

      const step = () => {
        if (idx >= actions.length) {
          setIsExecuting(false);
          animTimerRef.current = null;
          return;
        }
        const action = actions[idx];
        idx += 1;
        setGameState((prev) => applyDroneAction(prev, action, language).state);
        animTimerRef.current = window.setTimeout(step, 140);
      };
      step();
    },
    [stopExecution]
  );

  const handleExecuteD1Sql = useCallback(
    (sql: string) => {
      const db = dbRef.current;
      if (!db) return;
      const results = db.executeScript(sql);
      setD1Results(results);
      if (sql.trim()) {
        setQueryHistory((prev) => {
          const deduped = [sql.trim(), ...prev.filter((q) => q !== sql.trim())];
          return deduped.slice(0, 12);
        });
      }
      refreshSqlViews();
    },
    [refreshSqlViews]
  );

  const handleRunFile = useCallback(
    (file: CodeFile) => {
      stopExecution();
      if (file.language === 'sql') {
        const db = dbRef.current;
        if (!db) {
          setLastResult({
            language: 'sql',
            logs: [],
            actions: [],
            error: 'SQLite engine is still initializing...',
          });
          return;
        }
        const sqlResults = db.executeScript(file.content);
        setD1SqlInput(file.content);
        setD1Results(sqlResults);
        refreshSqlViews();
        const firstErr = sqlResults.find((r) => r.error)?.error;
        setLastResult({
          language: 'sql',
          logs: sqlResults.map(
            (r, i) =>
              `Query #${i + 1} (${r.statementType}): ${r.rowCount} rows in ${r.executionMs}ms`
          ),
          actions: [],
          sqlResults,
          error: firstErr,
        });
        return;
      }

      if (file.language === 'java') {
        const res = executeJavaScript(file.content, gameState, dbRef.current);
        setLastResult(res);
        if (res.sqlResults && res.sqlResults.length > 0) {
          setD1Results(res.sqlResults);
          refreshSqlViews();
        }
        if (!res.error && res.actions.length > 0) {
          animateDroneActions(res.actions, 'java');
        }
        return;
      }

      if (file.language === 'r') {
        const { result, envMap } = executeRScript(file.content, gameState, dbRef.current);
        rEnvMapRef.current = envMap;
        setLastResult(result);
        if (result.sqlResults && result.sqlResults.length > 0) {
          setD1Results(result.sqlResults);
          refreshSqlViews();
        }
        if (result.rEnv) setREnv(result.rEnv);
        if (result.rPlots && result.rPlots.length > 0) {
          setRPlots((prev) => [...result.rPlots!, ...prev].slice(0, 15));
          focusWindow('rStudio');
        }
        if (result.logs.length > 0) {
          setRConsoleLogs((prev) => [...prev, `> source("${file.name}")`, ...result.logs].slice(-40));
        }
        if (!result.error && result.actions.length > 0) {
          animateDroneActions(result.actions, 'r');
        }
        return;
      }

      if (file.language === 'python') {
        const res = executePythonScript(file.content, gameState);
        setLastResult(res);
        if (!res.error && res.actions.length > 0) {
          animateDroneActions(res.actions, 'python');
        }
      }
    },
    [animateDroneActions, focusWindow, gameState, refreshSqlViews, stopExecution]
  );

  const handleRunRRepl = useCallback(
    (cmd: string) => {
      const { result, envMap } = executeRScript(cmd, gameState, dbRef.current, rEnvMapRef.current);
      rEnvMapRef.current = envMap;
      if (result.rEnv) setREnv(result.rEnv);
      if (result.rPlots && result.rPlots.length > 0) {
        setRPlots((prev) => [...result.rPlots!, ...prev].slice(0, 15));
      }
      const nextLines = [`> ${cmd}`, ...result.logs];
      if (result.error) nextLines.push(`Error: ${result.error}`);
      setRConsoleLogs((prev) => [...prev, ...nextLines].slice(-40));
      if (!result.error && result.actions.length > 0) {
        animateDroneActions(result.actions, 'r');
      }
    },
    [animateDroneActions, gameState]
  );

  const handleCreateFile = useCallback((name: string, language: Language) => {
    const starter: Record<Language, string> = {
      sql: `-- ${name}\nSELECT name, yield_resource, base_yield, current_yield\nFROM crops\nORDER BY current_yield DESC;`,
      java: `interface Worker {\n    void run();\n}\n\nclass SimpleWorker implements Worker {\n    private String label;\n    public SimpleWorker(String label) { this.label = label; }\n    public void run() {\n        if (Farm.canHarvest()) Farm.harvest();\n        System.out.println(this.label + " checked tile (" + Farm.getPosX() + "," + Farm.getPosY() + ")");\n    }\n}\n\npublic class Main {\n    public static void main(String[] args) {\n        Worker w = new SimpleWorker("${name}");\n        w.run();\n    }\n}`,
      r: `# ${name}\ncrops <- farm_table("crops")\nbarplot(crops$current_yield, names.arg = crops$name, main = "Crop Yields", col = "#2563EB")`,
      python: `# ${name}\nif can_harvest():\n    harvest()\nmove(East)\nprint("Step complete")`,
    };
    const newFile: CodeFile = {
      id: `file-${Date.now()}`,
      name,
      language,
      content: starter[language],
    };
    setFiles((prev) => [...prev, newFile]);
    setActiveFileId(newFile.id);
  }, []);

  const handleLoadExampleInEditor = useCallback(
    (fileName: string, language: Language, code: string) => {
      const existing = files.find((f) => f.name === fileName);
      if (existing) {
        setFiles((prev) =>
          prev.map((f) => (f.id === existing.id ? { ...f, content: code } : f))
        );
        setActiveFileId(existing.id);
      } else {
        const created: CodeFile = {
          id: `file-${Date.now()}`,
          name: fileName,
          language,
          content: code,
        };
        setFiles((prev) => [...prev, created]);
        setActiveFileId(created.id);
      }
      focusWindow('editor');
    },
    [files, focusWindow]
  );

  const handleManualTileAction = useCallback(
    (action: 'harvest' | 'till' | 'water', x: number, y: number) => {
      setGameState((prev) => {
        const moved = cloneGameState(prev);
        moved.drone.x = x;
        moved.drone.y = y;
        const droneAction: DroneAction =
          action === 'water' ? { type: 'use_water' } : { type: action };
        return applyDroneAction(moved, droneAction, 'python').state;
      });
    },
    []
  );

  const handleUnlockNode = useCallback((nodeId: string) => {
    setGameState((prev) => unlockUpgradeNode(prev, nodeId, false).state);
  }, []);

  const handleGrantResources = useCallback(() => {
    setGameState((prev) => {
      const next = cloneGameState(prev);
      (Object.keys(next.resources) as ResourceId[]).forEach((k) => {
        next.resources[k] += 100;
      });
      next.drone.lastAction = 'Added +100 resources';
      return next;
    });
  }, []);

  const handleUnlockAllSandbox = useCallback(() => {
    setGameState((prev) => {
      let current = cloneGameState(prev);
      for (const node of UPGRADE_NODES) {
        while ((current.unlockedUpgrades[node.id] ?? 0) < node.maxLevel) {
          current = unlockUpgradeNode(current, node.id, true).state;
        }
      }
      current.drone.lastAction = 'Unlocked all language & farm upgrades';
      return current;
    });
  }, []);

  const activeFile = files.find((f) => f.id === activeFileId) ?? files[0];

  const openWindowsMap: Record<FloatingWindowId, boolean> = {
    editor: windows.editor.open,
    sqlStudio: windows.sqlStudio.open,
    rStudio: windows.rStudio.open,
    upgrades: windows.upgrades.open,
    info: windows.info.open,
    linuxGuide: windows.linuxGuide.open,
  };

  return (
    <div className="h-screen w-screen flex flex-col overflow-hidden bg-[#0E141B] text-slate-100">
      <TopBar
        openWindows={openWindowsMap}
        focusedWindow={focusedWindow}
        onToggleWindow={toggleWindow}
        onRunActiveFile={() => activeFile && handleRunFile(activeFile)}
        onStopExecution={stopExecution}
        isExecuting={isExecuting}
        activeFileName={activeFile?.name ?? 'script'}
      />

      <main className="flex-1 min-h-0 relative overflow-hidden">
        <FarmCanvas
          gameState={gameState}
          onAdvanceGrowth={() => setGameState((prev) => stepFarmGrowth(prev))}
          onResetFarm={() => {
            stopExecution();
            setGameState(createInitialGameState());
          }}
          onManualAction={handleManualTileAction}
        />

        {/* Floating Code Editor Window */}
        <FloatingWindow
          win={windows.editor}
          isFocused={focusedWindow === 'editor'}
          surface="dark"
          onFocus={focusWindow}
          onMove={moveWindow}
          onClose={closeWindow}
          onToggleMinimize={toggleMinimizeWindow}
        >
          <CodeEditorWindow
            files={files}
            activeFileId={activeFileId}
            onSelectFile={setActiveFileId}
            onUpdateFileContent={(id, content) =>
              setFiles((prev) => prev.map((f) => (f.id === id ? { ...f, content } : f)))
            }
            onCreateFile={handleCreateFile}
            onRunFile={handleRunFile}
            lastResult={lastResult}
            onOpenSqlStudio={() => focusWindow('sqlStudio')}
            onOpenRStudio={() => focusWindow('rStudio')}
          />
        </FloatingWindow>

        {/* Floating Cloudflare D1 SQLite Studio Window */}
        <FloatingWindow
          win={windows.sqlStudio}
          isFocused={focusedWindow === 'sqlStudio'}
          surface="light"
          onFocus={focusWindow}
          onMove={moveWindow}
          onClose={closeWindow}
          onToggleMinimize={toggleMinimizeWindow}
        >
          <D1SqlStudioWindow
            tables={tablesMeta}
            activeTableData={activeTableData}
            selectedTableName={selectedTableName}
            onSelectTable={(name) => {
              setSelectedTableName(name);
              refreshSqlViews(name);
            }}
            sqlInput={d1SqlInput}
            onChangeSqlInput={setD1SqlInput}
            onExecuteSql={handleExecuteD1Sql}
            results={d1Results}
            queryHistory={queryHistory}
            onRefreshSchema={() => refreshSqlViews()}
            onLoadIntoSqlFile={(sql) =>
              handleLoadExampleInEditor('d1_query.sql', 'sql', sql)
            }
          />
        </FloatingWindow>

        {/* Floating RStudio Plots & Environment Window */}
        <FloatingWindow
          win={windows.rStudio}
          isFocused={focusedWindow === 'rStudio'}
          surface="light"
          onFocus={focusWindow}
          onMove={moveWindow}
          onClose={closeWindow}
          onToggleMinimize={toggleMinimizeWindow}
        >
          <RStudioWindow
            plots={rPlots}
            environment={rEnv}
            consoleLogs={rConsoleLogs}
            onRunReplCommand={handleRunRRepl}
            onClearPlots={() => setRPlots([])}
          />
        </FloatingWindow>

        {/* Floating Extended Upgrade & Unlock Tree Window */}
        <FloatingWindow
          win={windows.upgrades}
          isFocused={focusedWindow === 'upgrades'}
          surface="dark"
          onFocus={focusWindow}
          onMove={moveWindow}
          onClose={closeWindow}
          onToggleMinimize={toggleMinimizeWindow}
        >
          <UpgradeTreeWindow
            gameState={gameState}
            onUnlockNode={handleUnlockNode}
            onGrantResources={handleGrantResources}
            onUnlockAllSandbox={handleUnlockAllSandbox}
          />
        </FloatingWindow>

        {/* Floating Multi-Language Info & Docs Window */}
        <FloatingWindow
          win={windows.info}
          isFocused={focusedWindow === 'info'}
          surface="dark"
          onFocus={focusWindow}
          onMove={moveWindow}
          onClose={closeWindow}
          onToggleMinimize={toggleMinimizeWindow}
        >
          <InfoWindow
            selectedLanguage={infoLanguage}
            onChangeLanguage={setInfoLanguage}
            onLoadExampleInEditor={handleLoadExampleInEditor}
            onOpenLinuxGuide={() => focusWindow('linuxGuide')}
          />
        </FloatingWindow>

        {/* Floating Linux / Omarchy External Editor Guide Window */}
        <FloatingWindow
          win={windows.linuxGuide}
          isFocused={focusedWindow === 'linuxGuide'}
          surface="dark"
          onFocus={focusWindow}
          onMove={moveWindow}
          onClose={closeWindow}
          onToggleMinimize={toggleMinimizeWindow}
        >
          <LinuxGuideWindow />
        </FloatingWindow>
      </main>
    </div>
  );
}
