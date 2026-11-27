import { useMemo, useState } from 'react';
import { Check, Copy, FolderOpen, Terminal } from 'lucide-react';
import {
  buildProtonEditorCommands,
  LinuxEditorType,
  SteamInstallType,
  TFWR_STEAM_APP_ID,
} from '../data/linuxGuideData';

export function LinuxGuideWindow() {
  const [installType, setInstallType] = useState<SteamInstallType>('arch_native');
  const [saveName, setSaveName] = useState('Fresh');
  const [editor, setEditor] = useState<LinuxEditorType>('nvim');
  const [customRoot, setCustomRoot] = useState('/mnt/games/SteamLibrary');
  const [copiedKey, setCopiedKey] = useState<string | null>(null);

  const cmds = useMemo(
    () =>
      buildProtonEditorCommands({
        installType,
        saveName,
        editor,
        customLibraryRoot: customRoot,
      }),
    [installType, saveName, editor, customRoot]
  );

  const copyText = (key: string, text: string) => {
    navigator.clipboard?.writeText(text).catch(() => {});
    setCopiedKey(key);
    setTimeout(() => setCopiedKey((prev) => (prev === key ? null : prev)), 1800);
  };

  return (
    <div
      className="flex-1 min-h-0 overflow-y-auto p-5 bg-[#121821] text-slate-100 space-y-5"
      data-testid="linux-guide-window"
    >
      {/* Explanation Header */}
      <div className="space-y-1.5">
        <div className="text-xs font-mono text-[#F6821F]">
          Omarchy / Arch Linux · Steam Proton Prefix (App ID {TFWR_STEAM_APP_ID})
        </div>
        <h3 className="font-display text-lg font-bold text-white">
          Connect The Farmer Was Replaced to an External Editor on Linux
        </h3>
        <p className="text-xs text-slate-300 leading-relaxed">
          When the game runs under Steam Proton, it reports a Windows-style path like{' '}
          <code className="font-mono text-amber-300">{cmds.windowsShownPath}</code>. There is no{' '}
          <code className="font-mono">C:\</code> on Omarchy/Arch—Proton maps{' '}
          <code className="font-mono">C:\</code> to a standard Linux directory inside{' '}
          <code className="font-mono text-sky-300">steamapps/compatdata/{TFWR_STEAM_APP_ID}/pfx/drive_c/</code>.
          It is not an isolated container; your Linux editor can read and edit files there directly.
        </p>
      </div>

      {/* Interactive Path Builder Controls */}
      <div className="p-3.5 rounded-lg bg-[#161F2B] border border-slate-800 grid grid-cols-1 sm:grid-cols-3 gap-3 text-xs">
        <div className="space-y-1">
          <label htmlFor="steam-install-type" className="block text-slate-400 font-medium">
            Steam Installation
          </label>
          <select
            id="steam-install-type"
            value={installType}
            onChange={(e) => setInstallType(e.target.value as SteamInstallType)}
            className="w-full px-2.5 py-1.5 rounded bg-[#0E141B] border border-slate-700 text-slate-100 focus:outline-none focus:border-[#F6821F]"
          >
            <option value="arch_native">Arch / Omarchy Native (~/.local/share/Steam)</option>
            <option value="steam_symlink">Steam Symlink (~/.steam/steam)</option>
            <option value="flatpak">Flatpak Steam (~/.var/app/...)</option>
            <option value="custom">Custom Steam Library Mount</option>
          </select>
        </div>

        <div className="space-y-1">
          <label htmlFor="save-folder-name" className="block text-slate-400 font-medium">
            Save Folder Name
          </label>
          <input
            id="save-folder-name"
            type="text"
            value={saveName}
            onChange={(e) => setSaveName(e.target.value)}
            placeholder="Fresh"
            className="w-full px-2.5 py-1.5 rounded bg-[#0E141B] border border-slate-700 text-slate-100 font-mono focus:outline-none focus:border-[#F6821F]"
          />
        </div>

        <div className="space-y-1">
          <label htmlFor="linux-editor-select" className="block text-slate-400 font-medium">
            External Editor
          </label>
          <select
            id="linux-editor-select"
            value={editor}
            onChange={(e) => setEditor(e.target.value as LinuxEditorType)}
            className="w-full px-2.5 py-1.5 rounded bg-[#0E141B] border border-slate-700 text-slate-100 focus:outline-none focus:border-[#F6821F]"
          >
            <option value="nvim">Neovim (Omarchy default)</option>
            <option value="code">VS Code (code)</option>
            <option value="zed">Zed (zeditor)</option>
            <option value="cursor">Cursor (cursor)</option>
          </select>
        </div>

        {installType === 'custom' && (
          <div className="sm:col-span-3 space-y-1">
            <label htmlFor="custom-lib-root" className="block text-slate-400 font-medium">
              Custom Steam Library Root Path
            </label>
            <input
              id="custom-lib-root"
              type="text"
              value={customRoot}
              onChange={(e) => setCustomRoot(e.target.value)}
              className="w-full px-2.5 py-1.5 rounded bg-[#0E141B] border border-slate-700 text-slate-100 font-mono focus:outline-none focus:border-[#F6821F]"
            />
          </div>
        )}
      </div>

      {/* Step-by-Step Guide Cards */}
      <div className="space-y-3.5 text-xs">
        {/* Step 1: Exact Resolved Path */}
        <div className="p-3.5 rounded-lg bg-[#161F2B] border border-slate-800 space-y-2">
          <div className="flex items-center justify-between gap-2">
            <div className="font-display font-semibold text-slate-100 flex items-center gap-2">
              <FolderOpen className="w-4 h-4 text-[#F6821F]" />
              01. Your Real Linux Save Directory
            </div>
            <button
              type="button"
              onClick={() => copyText('path', cmds.linuxProtonPath)}
              className="inline-flex items-center gap-1 px-2 py-1 rounded bg-slate-800 hover:bg-slate-700 text-slate-200 cursor-pointer"
            >
              {copiedKey === 'path' ? <Check className="w-3 h-3 text-emerald-400" /> : <Copy className="w-3 h-3" />}
              {copiedKey === 'path' ? 'Copied' : 'Copy Path'}
            </button>
          </div>
          <pre
            data-testid="resolved-linux-path"
            className="p-2.5 rounded bg-[#0B1016] border border-slate-800 font-mono text-[11px] text-emerald-300 whitespace-pre-wrap break-all leading-relaxed"
          >
            {cmds.linuxProtonPath}
          </pre>
        </div>

        {/* Step 2: Auto-locate if on secondary drive */}
        <div className="p-3.5 rounded-lg bg-[#161F2B] border border-slate-800 space-y-2">
          <div className="flex items-center justify-between gap-2">
            <div className="font-display font-semibold text-slate-100 flex items-center gap-2">
              <Terminal className="w-4 h-4 text-sky-400" />
              02. Auto-Locate the Proton Prefix (if stored on another mount)
            </div>
            <button
              type="button"
              onClick={() => copyText('find', cmds.autoFindCommand)}
              className="inline-flex items-center gap-1 px-2 py-1 rounded bg-slate-800 hover:bg-slate-700 text-slate-200 cursor-pointer"
            >
              {copiedKey === 'find' ? <Check className="w-3 h-3 text-emerald-400" /> : <Copy className="w-3 h-3" />}
              {copiedKey === 'find' ? 'Copied' : 'Copy'}
            </button>
          </div>
          <pre className="p-2.5 rounded bg-[#0B1016] border border-slate-800 font-mono text-[11px] text-slate-200 whitespace-pre-wrap break-all leading-relaxed">
            {cmds.autoFindCommand}
          </pre>
        </div>

        {/* Step 3: Symlink into Home Dir */}
        <div className="p-3.5 rounded-lg bg-[#161F2B] border border-slate-800 space-y-2">
          <div className="flex items-center justify-between gap-2">
            <div className="font-display font-semibold text-slate-100">
              03. Create a Clean Home Symlink (Recommended on Omarchy)
            </div>
            <button
              type="button"
              onClick={() => copyText('symlink', cmds.symlinkCommand)}
              className="inline-flex items-center gap-1 px-2 py-1 rounded bg-slate-800 hover:bg-slate-700 text-slate-200 cursor-pointer"
            >
              {copiedKey === 'symlink' ? <Check className="w-3 h-3 text-emerald-400" /> : <Copy className="w-3 h-3" />}
              {copiedKey === 'symlink' ? 'Copied' : 'Copy'}
            </button>
          </div>
          <p className="text-slate-400">
            Point a short symlink in your home folder straight to the Proton prefix so your file manager and editor open it effortlessly:
          </p>
          <pre className="p-2.5 rounded bg-[#0B1016] border border-slate-800 font-mono text-[11px] text-sky-300 whitespace-pre-wrap break-all leading-relaxed">
            {cmds.symlinkCommand}
          </pre>
        </div>

        {/* Step 4: Launch Editor & Enable File Watcher */}
        <div className="p-3.5 rounded-lg bg-[#161F2B] border border-slate-800 space-y-2">
          <div className="flex items-center justify-between gap-2">
            <div className="font-display font-semibold text-slate-100">
              04. Open in Editor & Enable In-Game File Watcher
            </div>
            <button
              type="button"
              onClick={() => copyText('open', cmds.openEditorCommand)}
              className="inline-flex items-center gap-1 px-2 py-1 rounded bg-slate-800 hover:bg-slate-700 text-slate-200 cursor-pointer"
            >
              {copiedKey === 'open' ? <Check className="w-3 h-3 text-emerald-400" /> : <Copy className="w-3 h-3" />}
              {copiedKey === 'open' ? 'Copied' : 'Copy'}
            </button>
          </div>
          <pre className="p-2.5 rounded bg-[#0B1016] border border-slate-800 font-mono text-[11px] text-amber-200 whitespace-pre-wrap break-all leading-relaxed">
            {cmds.openEditorCommand}
          </pre>
          <p className="text-slate-300 leading-relaxed pt-1">
            Inside <strong>The Farmer Was Replaced</strong>, open <strong>Options → File Watcher</strong> and enable it. Any changes saved to{' '}
            <code className="font-mono">.py</code>, <code className="font-mono">.java</code>,{' '}
            <code className="font-mono">.R</code>, or <code className="font-mono">.sql</code> files inside{' '}
            <code className="font-mono">~/farmer-{saveName.toLowerCase() || 'fresh'}</code> immediately hot-reload inside the game without restarting.
          </p>
        </div>
      </div>
    </div>
  );
}
