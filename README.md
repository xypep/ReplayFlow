> [!NOTE]
> **Vibe-coded project** – Most of this project was developed with the help of AI. The code works for my use case, but it has not been reviewed professionally. Use it at your own risk.

# Replayflow

Lightweight clip recorder for Windows (like Medal, but local): it always keeps the last 30 minutes and saves a clip when you press a hotkey, without an account, uploads or internet.

![Version](https://img.shields.io/github/v/release/xypep/ReplayFlow?label=version)
![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-lightgrey)

---

## Preview

<p align="center">
  <img src="docs/images/preview-1.png" alt="Record tab with the recording status and the save buttons" width="45%">
  &nbsp;
  <img src="docs/images/preview-2.png" alt="Stats tab with sample data" width="45%">
</p>
<p align="center"><sub>Left: the Record tab. Right: the Stats tab with sample data.</sub></p>

---

## Table of contents

- [Features](#features)
- [Requirements](#requirements)
- [Installation](#installation)
- [Usage](#usage)
- [Important notes](#important-notes)
- [Configuration](#configuration)
- [Known issues](#known-issues)
- [License](#license)
- [Credits](#credits)

---

## Features

- **Replay buffer:** keeps the last 1 to 120 minutes, on the disk or in RAM.
- **Recording with NVENC:** the NVIDIA card captures and encodes. Without NVENC, the CPU takes over.
- **Three hotkeys**, each with its own clip length.
- **System audio and microphone** as separate tracks or mixed.
- **Editor:** cuts the good part out of a clip without encoding it again.
- **Stats:** saved clips, recording time, amount of data written and wear per SSD.
- **Tray app:** the window is a process of its own. Once closed it takes up no RAM, and recording continues.
- **Updates on request:** Replayflow only looks for a new version when you click the button.

---

## Requirements

- Windows 10 or 11
- NVIDIA graphics card with a current driver (recommended)
- For building: [Git](https://git-scm.com/downloads/win) and the [.NET 10 SDK](https://dotnet.microsoft.com/download)
- FFmpeg is optional: an installed FFmpeg is used if it can do everything that is needed. Otherwise the build downloads one (about 200 MB, once).

---

## Installation

1. Get the project:

   ```powershell
   git clone https://github.com/xypep/ReplayFlow.git
   ```

2. Double-click **`Start Replayflow.cmd`** in the folder `ReplayFlow`. The first time it builds the app, after that it only starts it.

The finished program is in `dist`. Everything in `src` is source code, there is nothing to start in there.

### Updating

**In the app:** **Settings → Updates → `Check for updates`**. If there is a newer release, Replayflow asks, downloads it and restarts. If the server cannot be reached, you only get a message.

**From source:** quit Replayflow with `Exit` in the tray menu, then run this in the same folder:

```powershell
git checkout main
git pull
powershell -ExecutionPolicy Bypass -File build.ps1
```

- **Coming from ReplayClip:** that was the name up to version 2.1. Quit the old version with `Exit` first. On its first start, Replayflow takes over settings, stats and autostart. Existing clips stay in their folder.
- **No .NET on the target PC:** `build.ps1 -SelfContained` includes the runtime.
- **Moving the app:** always move the whole `dist` folder, not just the `.exe`.
- **`build.ps1` does not exist:** the folder is outdated, or you are in the wrong one. After `git pull`, `dir` has to list the file.

<details>
<summary>Publishing a release</summary>

The version is set in one place only: `Version` in `Directory.Build.props`. The app shows it, and the release is named after it.

**GitHub:** raise `Version` and merge into `main`. The workflow `Release` then tests, builds and publishes on its own.

**Forgejo or by hand:**

1. Raise `Version` and build the package:

   ```powershell
   powershell -ExecutionPolicy Bypass -File build.ps1 -Package
   ```

2. Create a release with the tag `v` + version, e.g. `v2.6.1`. If the tag does not match the version that was built, the app refuses the update.
3. Attach `Replayflow.zip` and `Replayflow.zip.sha256` from the folder `release`. The app shows the description of the release.

The repository has to be readable without signing in. The package does not contain FFmpeg, so it is only meant for updates.

</details>

<details>
<summary>Structure of the source code</summary>

```text
src/Replayflow.Core    buffer, control of FFmpeg, export, cutting, stats (platform-neutral, tested)
src/Replayflow         recorder: tray, hotkeys, WASAPI audio
src/Replayflow.UI      window (WPF): Record, Clips, Editor, Stats, Settings
tests/                 unit and end-to-end tests (need ffmpeg and ffprobe in the PATH)
```

- FFmpeg captures the screen with Desktop Duplication and writes segments of 2 seconds, as files or straight into RAM. Audio is kept separately as PCM, and both share a monotonic clock.
- A hotkey joins the matching segments. Only the audio is encoded in the process.
- Recorder and window talk over a local named pipe that only your own user can open.

</details>

---

## Usage

1. Double-click `Start Replayflow.cmd`. Recording starts right away, and the window opens.
2. Check in the **Record** tab that `Encoder` says NVENC.
3. Close the window while you play. Recording continues in the tray (green = recording, grey = paused or an error).
4. Press the hotkey after a good scene. A short sound confirms it, and the message `Clip saved` appears once the file is ready.
5. Watch, rename, trim or delete the clip in the **Clips** tab. The files are in `Videos\Replayflow`.

| Hotkey / command | What it does |
|------------------|--------------|
| `Ctrl+Shift+F8` | saves the last 30 seconds |
| `Ctrl+Shift+F9` | saves the last 5 minutes |
| `Ctrl+Shift+F10` | saves the last 30 minutes |
| Double-click on the tray icon | opens the window |
| `Pause recording` in the tray menu | pauses recording, nothing is written any more |
| `Exit` in the tray menu | quits everything |

**Trimming clips:** `Edit` in the **Clips** tab or a click on the message `Clip saved` opens the editor.

| Key in the editor | What it does |
|-------------------|--------------|
| `←` / `→` | jump 5 seconds, with `Shift` 1 minute |
| `I` / `O` | set start / end (or drag the green handles) |

---

## Important notes

> [!WARNING]
> - `Replace original` in the editor deletes the part you cut off for good. `Save as new clip` keeps the original.
> - The buffer is deleted when you quit, and when you change the settings for video, buffer length, buffer folder or audio sources. The app warns you before it applies them.

> [!CAUTION]
> Replayflow records the **whole monitor**, not just the game, and by default also system audio and microphone. Private chats, passwords and other people's voices can therefore end up in clips. Watch a clip before you share it.

> [!IMPORTANT]
> - **SSD wear:** at 20 Mbit/s the app writes up to about 10 GB per hour, no matter how long the buffer is. With `Keep it in: RAM` it is next to nothing. Otherwise a lower bitrate helps: 8 Mbit/s is usually enough for 720p and more than halves the amount.
> - **Internet** is only used when you click `Check for updates`. Apart from that, only the build needs it (NuGet and possibly FFmpeg).

### Anti-cheat

Replayflow records the screen, not the game. There is no DLL injection, no overlay, no access to game processes or their memory, no driver, and it needs no admin rights. Hotkeys use the regular `RegisterHotKey`.

| Anti-cheat | As of December 2026 |
|---|---|
| BattlEye | FAQ: no bans for non-cheat programs such as Fraps or overlays |
| VAC / CS2 Trusted Mode | Blocks foreign files inside the game; Replayflow loads none there |
| Vanguard | Acts against memory access; according to Riot there is no allowlist |
| FACEIT | Supports the official OBS; no statement found about desktop capture |
| EAC, RICOCHET | No official statement found |

This is not a guarantee: no vendor has approved Replayflow, and it has not been tested with anti-cheats running. The rules of individual tournaments can restrict recording software further.

---

## Configuration

Everything can be changed in the **Settings** tab. It is saved in `%APPDATA%\Replayflow\settings.json`.

| Setting | Default | Note |
|---|---|---|
| Buffer | 30 min | 1 to 120 min, up to about 5.2 GB at 20 Mbit/s |
| Keep it in | Disk | `RAM` spares the SSD: only saved clips are written. The buffer then takes up that much RAM, and gives up its oldest minutes if memory gets short. |
| SSDs: Endurance (TBW) | 100 | Per SSD, from its data sheet. The default is cautious on purpose. Only used in the **Stats** tab |
| SSDs: Already written (TB) | 0 | Per SSD, e.g. `Total Host Writes` from CrystalDiskInfo. Only with this can **Stats** show how many years are left. |
| Resolution | Native | maximum height of the picture, smaller monitors are never scaled up |
| Frames per second | 60 | 15 to 240 |
| Bitrate limit | 20 Mbit/s | 2 to 150 Mbit/s |
| Save space in calm scenes | ON | Constant quality, calm scenes take less space. `OFF`: the bitrate is the average. |
| Monitor | 1 | |
| System audio / Microphone | ON | |
| Microphone (device) | Windows default | A device you picked is never replaced. If it is unplugged, the track stays silent. |
| Tracks | Separate | `Mixed` for sharing directly, because Discord and many players only play the first track |
| Hotkeys | see [Usage](#usage) | 5 to 7200 seconds per hotkey |
| Sound | Soft | Sound when saving: `Off`, `Soft` (quiet, its own sound) or `Windows sound` |
| Message after saving | ON | The message `Clip saved`. Errors are always shown. |
| Updates: Source | GitHub | Address of the repository on GitHub or a Forgejo server, e.g. `https://server/owner/repository` |
| Start with Windows | OFF | starts in the tray without a window |

Other files in the same folder: `stats.json` (stats, less than 70 KB per year) and `crash.log` (unexpected errors).

---

## Known issues

- **A clip starts up to 2 seconds early:** the video is copied without encoding it again, and can only start at a keyframe. In return it is fast and lossless.
- **`Encoder` says `CPU`:** NVENC does not work, usually because of an outdated driver. Update the driver and restart Replayflow.
- **Black or missing picture:** copy-protected content (Netflix etc.), the lock screen and UAC prompts cannot be recorded.
- **A hotkey does not respond:** it belongs to another program. The status bar tells you; pick another one in the **Settings** tab.
- **`Replayflow is still running` when building:** closing the window is not enough. Choose `Exit` in the tray menu.

---

## License

[LICENSE] – not decided yet.

---

## Credits

- [FFmpeg](https://ffmpeg.org) (GPL, build by [BtbN](https://github.com/BtbN/FFmpeg-Builds)) – capture, encoding and cutting
- [NAudio](https://github.com/naudio/NAudio) (MIT) – audio capture over WASAPI
- [Blur-AutoClicker](https://github.com/Blur009/Blur-AutoClicker) – inspiration for the design, no code used
- Developed with the help of Claude
