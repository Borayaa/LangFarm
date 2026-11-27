# External Editor

The in-game text editor is usually sufficient to play this game, but of course it cannot compete with more sophisticated text editors like Visual Studio Code, Neovim, or Zed.

With JavaFarmer every code file is saved with its real extension: a Java code window `main.java` is `main.java`, a SQL query `economy.sql` is `economy.sql`, an R analytics script `plots.R` is `plots.R`, a Rust window `utils.rs` is `utils.rs`, and a Python window `bot.py` is `bot.py`. Your editor recognises the language automatically.

You can find the files in the [save folder](persistent_data_path/Saves).

The extension also decides the language of a file in the game. Rename a code window (click its name) to `main.java`, `economy.sql`, `plots.R`, `bot.py`, or `utils.rs` to change its language. A new window gets the extension of the default language, which you choose in the Mods menu.

Each save also contains a `__builtins__.py` file with the game's Python definitions. Next to it, JavaFarmer writes an API file for every language used in the save (such as `JavaFarmerApi.java`, `farm_schema.sql`, and `JavaFarmerApi.R`).

To see external changes in-game without having to reload the save, you must enable the **"File Watcher"** option in the game's Options menu. If you create or delete files externally, reload the save once so the game picks them up.

---

## Using VS Code (Windows)

1. Install Visual Studio Code from [code.visualstudio.com](https://code.visualstudio.com/download).
2. Open the [save folder](persistent_data_path/Saves) in VS Code.
3. Turn on **"File Watcher"** inside the game's Options menu. Every save in VS Code now syncs live into the game.

---

## Using Linux / Omarchy (Arch Linux + Steam Proton)

On **Omarchy** (Arch Linux) and other Linux distributions, *The Farmer Was Replaced* is a Windows Unity game running inside a **Steam Proton Wine prefix**. Because of that, the game displays a Windows path like:

`C:\users\steamuser\AppData\LocalLow\TheFarmerWasReplaced\TheFarmerWasReplaced\Saves\Fresh`

Linux has no `C:` drive or `/users` directory. Proton transparently maps `C:\` to `drive_c/` inside Steam's `compatdata` directory for Steam App ID **`2060160`**:

```bash
~/.local/share/Steam/steamapps/compatdata/2060160/pfx/drive_c/users/steamuser/AppData/LocalLow/TheFarmerWasReplaced/TheFarmerWasReplaced/Saves/Fresh
```

*(If Steam is installed as a Flatpak, replace `~/.local/share/Steam` with `~/.var/app/com.valvesoftware.Steam/.local/share/Steam`.)*

### Step 1 — Auto-locate your save folder

```bash
find "$HOME" -path "*compatdata/2060160*TheFarmerWasReplaced/Saves*" -type d 2>/dev/null
```

### Step 2 — Create a convenient symlink in your home directory

```bash
ln -s "$HOME/.local/share/Steam/steamapps/compatdata/2060160/pfx/drive_c/users/steamuser/AppData/LocalLow/TheFarmerWasReplaced/TheFarmerWasReplaced/Saves/Fresh" "$HOME/farmer-fresh"
```

### Step 3 — Open in your editor (Neovim, VS Code, or Zed)

```bash
nvim ~/farmer-fresh
# or: code ~/farmer-fresh
# or: zed ~/farmer-fresh
```

### Step 4 — Enable File Watcher & BepInEx Proton Override

1. In Steam, right-click **The Farmer Was Replaced → Properties → Launch Options** and set:
   ```text
   WINEDLLOVERRIDES="winhttp=n,b" %command%
   ```
2. Inside the game, open **Options → Enable "File Watcher"**.
3. Save `.java`, `.R`, `.sql`, or `.py` files in `~/farmer-fresh` — the game hot-reloads them immediately through Proton!
