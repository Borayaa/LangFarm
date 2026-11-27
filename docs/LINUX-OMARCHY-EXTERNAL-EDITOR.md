# Connecting *The Farmer Was Replaced* to an External Editor on Linux / Omarchy (Arch Linux + Steam Proton)

## Why Does the Game Show `C:\users\steamuser\...` on Linux?

*The Farmer Was Replaced* (Steam App ID **`2060160`**) runs on Linux via **Steam Proton**, which creates a sandboxed Windows compatibility prefix (`pfx/drive_c`) on your Linux filesystem.

When you click **"Open Save Folder"** in-game, Unity reports:

```text
C:\users\steamuser\AppData\LocalLow\TheFarmerWasReplaced\TheFarmerWasReplaced\Saves\Fresh
```

There is no `C:` drive or `/users` folder in your Arch/Omarchy root directory because Proton translates `C:\` into:

### Native Arch / Omarchy Steam (`pacman -S steam`)
```bash
~/.local/share/Steam/steamapps/compatdata/2060160/pfx/drive_c/users/steamuser/AppData/LocalLow/TheFarmerWasReplaced/TheFarmerWasReplaced/Saves/Fresh
```

### Flatpak Steam (`com.valvesoftware.Steam`)
```bash
~/.var/app/com.valvesoftware.Steam/.local/share/Steam/steamapps/compatdata/2060160/pfx/drive_c/users/steamuser/AppData/LocalLow/TheFarmerWasReplaced/TheFarmerWasReplaced/Saves/Fresh
```

### Secondary Steam Library Drive (e.g., `/mnt/games/SteamLibrary`)
```bash
/mnt/games/SteamLibrary/steamapps/compatdata/2060160/pfx/drive_c/users/steamuser/AppData/LocalLow/TheFarmerWasReplaced/TheFarmerWasReplaced/Saves/Fresh
```

---

## Step-by-Step Setup on Omarchy

### 1. Find Your Exact Save Folder Automatically
```bash
find "$HOME" /mnt /run/media -path "*compatdata/2060160*TheFarmerWasReplaced/Saves*" -type d 2>/dev/null
```

### 2. Create a Permanent Symlink (`~/farmer-fresh`)
```bash
ln -s \
  "$HOME/.local/share/Steam/steamapps/compatdata/2060160/pfx/drive_c/users/steamuser/AppData/LocalLow/TheFarmerWasReplaced/TheFarmerWasReplaced/Saves/Fresh" \
  "$HOME/farmer-fresh"
```

Verify that your `.java`, `.R`, `.sql`, and `.py` files appear:
```bash
ls -la ~/farmer-fresh
```

### 3. Open in Your Omarchy Editor
- **Neovim** (Omarchy default):
  ```bash
  nvim ~/farmer-fresh
  ```
- **VS Code**:
  ```bash
  code ~/farmer-fresh
  ```
- **Zed**:
  ```bash
  zed ~/farmer-fresh
  ```

### 4. Enable Live Reload ("File Watcher")
1. In-game, open **Options → File Watcher** and toggle it **ON**.
2. Edit and save any existing `.java`, `.R`, `.sql`, or `.py` file in `~/farmer-fresh`; Unity detects the change automatically over Proton.
3. If you create a brand-new file externally (e.g. `touch ~/farmer-fresh/economy.sql`), reload the save once so the game creates its code window.

### 5. Required Steam Launch Option for BepInEx + JavaFarmer on Proton
In Steam → **The Farmer Was Replaced → Properties → General → Launch Options**:
```text
WINEDLLOVERRIDES="winhttp=n,b" %command%
```
This allows BepInEx's `winhttp.dll` proxy to load `JavaFarmer.Plugin.dll` under Proton.
