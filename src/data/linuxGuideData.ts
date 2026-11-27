export type SteamInstallType = 'arch_native' | 'steam_symlink' | 'flatpak' | 'custom';
export type LinuxEditorType = 'nvim' | 'code' | 'zed' | 'cursor';

export interface ProtonPathConfig {
  installType: SteamInstallType;
  saveName: string;
  editor: LinuxEditorType;
  customLibraryRoot?: string;
}

export interface GeneratedLinuxCommands {
  appId: string;
  windowsShownPath: string;
  linuxProtonPath: string;
  autoFindCommand: string;
  symlinkCommand: string;
  openEditorCommand: string;
  verifyWatchCommand: string;
}

export const TFWR_STEAM_APP_ID = '2060160';

export function buildProtonEditorCommands(config: ProtonPathConfig): GeneratedLinuxCommands {
  const safeSave = (config.saveName || 'Fresh').trim().replace(/[^a-zA-Z0-9._-]/g, '') || 'Fresh';

  const baseRoot =
    config.installType === 'arch_native'
      ? '$HOME/.local/share/Steam'
      : config.installType === 'steam_symlink'
        ? '$HOME/.steam/steam'
        : config.installType === 'flatpak'
          ? '$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam'
          : (config.customLibraryRoot?.trim() || '/mnt/games/SteamLibrary').replace(/\/+$/, '');

  const relativeSuffix = `steamapps/compatdata/${TFWR_STEAM_APP_ID}/pfx/drive_c/users/steamuser/AppData/LocalLow/TheFarmerWasReplaced/TheFarmerWasReplaced/Saves/${safeSave}`;
  const linuxProtonPath = `${baseRoot}/${relativeSuffix}`;

  const editorBin =
    config.editor === 'nvim'
      ? 'nvim'
      : config.editor === 'code'
        ? 'code'
        : config.editor === 'zed'
          ? 'zeditor'
          : 'cursor';

  return {
    appId: TFWR_STEAM_APP_ID,
    windowsShownPath: `C:\\users\\steamuser\\AppData\\LocalLow\\TheFarmerWasReplaced\\TheFarmerWasReplaced\\Saves\\${safeSave}`,
    linuxProtonPath,
    autoFindCommand: `find "$HOME" /mnt /run/media -path "*${TFWR_STEAM_APP_ID}/pfx/drive_c/users/steamuser/AppData/LocalLow/TheFarmerWasReplaced/TheFarmerWasReplaced/Saves*" 2>/dev/null`,
    symlinkCommand: `ln -sfn "${linuxProtonPath}" "$HOME/farmer-${safeSave.toLowerCase()}" && ls -la "$HOME/farmer-${safeSave.toLowerCase()}"`,
    openEditorCommand:
      config.editor === 'nvim'
        ? `cd "$HOME/farmer-${safeSave.toLowerCase()}" && nvim .`
        : `${editorBin} "$HOME/farmer-${safeSave.toLowerCase()}"`,
    verifyWatchCommand: `ls -la "${linuxProtonPath}"`,
  };
}
