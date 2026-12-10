# Running CoDUO FoV Changer on Linux (Bazzite, SteamOS, Proton & Wine)

CoDUO FoV Changer is a Windows (.NET Framework 4.8) application, and it works on Linux through **Proton** (Valve's Wine-based compatibility layer used by Steam, Bazzite, and SteamOS) as well as **Lutris**, **Heroic Games Launcher**, **Bottles**, and **standalone Wine**.

Because the app reads and writes the game's memory while it is running, **both the game and CoDUO FoV Changer must run inside the same Proton/Wine prefix and session**.

---

## Which Script Should I Use?

| Script | Best For | How It Works |
| --- | --- | --- |
| [`steam-launch.sh`](steam-launch.sh) *(Recommended)* | **Bazzite**, **SteamOS (Steam Deck)**, and **Steam on any Linux distro** | Set once in Steam Launch Options. Starts CoDUO FoV Changer in the exact same Proton session as the game and closes it automatically when the game exits. No extra tools required. |
| [`run-linux.sh`](run-linux.sh) | Manual Steam launch via **Protontricks**, **Lutris / Heroic / Bottles / standalone Wine**, or **building from source** on Linux | Launches into an existing Proton prefix (via Protontricks) or Wine prefix (`--wine`), and can compile the `.exe` from source using local Mono, Podman, or Docker. |

---

## 1. Steam on Bazzite, SteamOS & Desktop Linux (`steam-launch.sh` — Recommended)

This is the easiest and most reliable method for **Bazzite** (Desktop and Gaming Mode), **SteamOS / Steam Deck**, Fedora, Ubuntu/Debian, Arch/CachyOS, NixOS, openSUSE, Linux Mint, Pop!_OS, and any other Linux distribution running Steam with Proton (Proton 8, Proton 9, Proton Experimental, or GE-Proton).

### Setup

1. **Launch the game once normally in Steam** so Steam creates its Proton prefix (`compatdata`).
2. **Get CoDUO FoV Changer and `steam-launch.sh`:**
   - **Using a prebuilt release:** Download and extract the latest archive from [Releases](https://github.com/Shady7557/CoDUO-FoV-Changer/releases/latest), and place `steam-launch.sh` in the same folder as `CoDUO FoV Changer.exe`.
   - **Or from a git clone:** Clone this repository and run `./run-linux.sh --build-only` (see [Building from Source on Linux](#building-from-source-on-linux) below).
3. **Make the script executable:**
   ```bash
   chmod +x /path/to/steam-launch.sh
   ```
4. **Add it to Steam Launch Options:**
   - Open Steam → right-click **Call of Duty: United Offensive** (or **Call of Duty**) → **Properties** → **General** → **Launch Options**.
   - Enter (keeping the quotes if your path contains spaces):
     ```bash
     "/path/to/steam-launch.sh" %command%
     ```
   - You can combine this with tools like `gamemoderun` or `mangohud`:
     ```bash
     gamemoderun "/path/to/steam-launch.sh" %command%
     ```
5. **Press Play in Steam.** CoDUO FoV Changer will launch automatically alongside the game inside the same Proton session and close automatically when you exit the game.

> **Using `steam-launch.sh` from a different folder:** If `steam-launch.sh` is not in the same directory as `CoDUO FoV Changer.exe` (and not in a built git checkout), pass `CFC_DIR`:
> ```bash
> CFC_DIR="/path/to/release-folder" "/path/to/steam-launch.sh" %command%
> ```

> **Bazzite Deck / SteamOS Gaming Mode tip:** Press the **Steam** button to switch between the CoDUO FoV Changer window and the game window if the changer opens behind or in front of the game.

> **Flatpak Steam note:** If you use Steam via Flatpak (`com.valvesoftware.Steam`), Steam's sandbox may block access to arbitrary folders in your home directory. Either place `steam-launch.sh` and the release files inside a directory Steam can access (such as the game folder or `~/.var/app/com.valvesoftware.Steam/`), or grant read access via Flatseal or:
> ```bash
> flatpak override --user --filesystem=/path/to/folder com.valvesoftware.Steam
> ```

---

## 2. Manual Steam Launch with Protontricks (`run-linux.sh`)

Use this method if you prefer not to edit Steam Launch Options and want to launch CoDUO FoV Changer manually after starting the game.

### Prerequisites

Install **Protontricks**:
- **Bazzite / SteamOS / Flatpak** *(often preinstalled on Bazzite)*:
  ```bash
  flatpak install flathub com.github.Matoking.protontricks
  ```
- **Native package managers:** Install `protontricks` from your distro's repositories (e.g. `dnf`, `pacman`, `apt`, `zypper`).

### Usage

1. Start Call of Duty or Call of Duty: United Offensive from Steam.
2. Run:
   ```bash
   chmod +x run-linux.sh

   # Call of Duty: United Offensive (Steam AppID 2640, default)
   ./run-linux.sh

   # Call of Duty (2003) (Steam AppID 2620)
   ./run-linux.sh --appid 2620
   ```

`run-linux.sh` automatically searches native Steam, Flatpak Steam, Snap Steam, and all secondary Steam library folders (including SD cards and extra drives) listed in `libraryfolders.vdf`.

If you use a prebuilt release instead of building from source, either place `run-linux.sh` next to `CoDUO FoV Changer.exe` or set `CFC_DIR=/path/to/release-folder`.

---

## 3. Lutris, Heroic Games Launcher, Bottles & Standalone Wine

### Lutris
- **Via the Lutris UI (easiest):**
  1. Launch Call of Duty / United Offensive in Lutris.
  2. Select the game in Lutris → click the up-arrow next to the **Wine glass** button at the bottom → **Run EXE inside Wine prefix** → select `CoDUO FoV Changer.exe`.
- **Via `run-linux.sh`:**
  ```bash
  ./run-linux.sh --wine --prefix "/path/to/lutris/wine-prefix"
  ```
  *(If Lutris uses a custom Wine/Wine-GE runner, set `WINE="/path/to/runner/bin/wine"`.)*

### Heroic Games Launcher
- **Via the Heroic UI:**
  1. Open the game's page in Heroic → **Settings** → **Run EXE on Prefix** → select `CoDUO FoV Changer.exe` while the game is running.
- **Via `run-linux.sh`:**
  ```bash
  ./run-linux.sh --wine --prefix "/path/to/heroic/prefix"
  ```
  *(When using Proton/UMU in Heroic, you can also configure `steam-launch.sh` as a launch wrapper.)*

### Bottles
1. Copy the extracted CoDUO FoV Changer folder into your Bottle's `drive_c` directory.
2. Start the game in your Bottle, then click **Run Executable...** in the **same Bottle** and select `CoDUO FoV Changer.exe` (or add it as a program in the Bottle).

### Standalone Wine
Launch both the game and CoDUO FoV Changer with the exact same `WINEPREFIX`:
```bash
# Using run-linux.sh
./run-linux.sh --wine --prefix "$HOME/.wine"

# Or directly with wine
WINEPREFIX="$HOME/.wine" wine "/path/to/CoDUO FoV Changer.exe"
```

---

## Building from Source on Linux

You don't need Windows or Visual Studio to compile `CoDUO FoV Changer.exe` from this repository:

```bash
./run-linux.sh --build-only
```

`run-linux.sh` automatically uses whichever build tool is available on your system, in this order:
1. **Local Mono** (`msbuild` + `nuget`)
2. **Podman** (default on Bazzite, Fedora, Silverblue, openSUSE) via `docker.io/library/mono:latest`
3. **Docker** (common on Ubuntu, Debian, Arch, Linux Mint, Pop!_OS) via `docker.io/library/mono:latest`

The compiled binary is written to `CoDUO FoV Changer/bin/Release/CoDUO FoV Changer.exe`, which both `steam-launch.sh` and `run-linux.sh` detect automatically.

---

## Troubleshooting

- **App opens, but says `Status: Not running.` while the game is open:**
  The game and CoDUO FoV Changer are running in different Wine/Proton sessions or prefixes. On Steam, use `steam-launch.sh` in Launch Options so both run inside the exact same Proton container session.
- **App fails to start or reports missing .NET Framework 4.8:**
  Recent Proton versions (Proton 8/9/Experimental/GE-Proton) include Wine Mono, which runs .NET Framework 4.8 apps out of the box. On bare Wine or older prefixes without Wine Mono, install your distro's `wine-mono` package or install `.NET 4.8` into the prefix (`protontricks 2640 dotnet48` or `winetricks dotnet48`).
- **`prefix is not initialized yet` / `Proton prefix not found`:**
  Launch the game once normally before running the scripts so Steam/Wine creates `drive_c`.
- **`Permission denied` when launching a script:**
  Run `chmod +x steam-launch.sh run-linux.sh`.
- **Flatpak Steam ignores `steam-launch.sh`:**
  Move the script and release folder to a path Steam's Flatpak sandbox can read, or grant permission with Flatseal / `flatpak override --user --filesystem=... com.valvesoftware.Steam`.
