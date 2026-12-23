# ReplayClip

Leichtgewichtiger Clip-Recorder für Windows 10/11 (wie Medal, nur lokal): nimmt dauerhaft die letzten 30 Minuten auf und speichert per Hotkey einen Clip. Kein Account, kein Upload, kein Internet.

![Fenster von ReplayClip](docs/window.png)

## Installation

Voraussetzungen: [Git](https://git-scm.com/downloads/win), [.NET 10 SDK](https://dotnet.microsoft.com/download) und ein aktueller NVIDIA-Treiber.

```powershell
git clone https://github.com/xypep/www.git ReplayClip
cd ReplayClip
powershell -ExecutionPolicy Bypass -File build.ps1
.\dist\ReplayClip.exe
```

Aktualisieren: ReplayClip über `Exit` im Tray-Menü beenden, dann im selben Ordner:

```powershell
git checkout main
git pull
powershell -ExecutionPolicy Bypass -File build.ps1
.\dist\ReplayClip.exe
```

- **`build.ps1` ist nicht vorhanden:** Der Ordner ist veraltet oder du bist im falschen. `git pull` holt den aktuellen Stand, `dir` muss danach `build.ps1` zeigen.
- **Verschieben:** immer den ganzen Ordner `dist`, nicht nur die `.exe`.
- Internet braucht nur dieser Build (NuGet, FFmpeg), nicht die App.
- `-SelfContained` packt die .NET Runtime mit ein, dann muss auf dem Ziel-PC nichts installiert sein.

## Bedienung

`ReplayClip.exe` startet die Aufnahme und öffnet das Fenster:

| Tab | Inhalt |
|---|---|
| **Record** | Status, Puffer-Füllstand, Pause, Clip per Klick speichern |
| **Clips** | alle Clips mit Vorschau: schneiden, abspielen, löschen |
| **Stats** | gespeicherte Clips, Aufnahmezeit, geschriebene Datenmenge, SSD-Abnutzung |
| **Settings** | Pufferlänge, Video, Audio, Hotkeys, Ordner, Autostart |

- Fenster schließen beendet die Aufnahme nicht. Sie läuft im Tray weiter (grün = Aufnahme läuft, grau = pausiert oder Fehler).
- Doppelklick auf das Tray-Icon öffnet das Fenster wieder, `Exit` im Tray-Menü beendet alles.
- `Pause recording` im Tray-Menü hält die Aufnahme an, zum Beispiel wenn du nicht spielst. Dann wird nichts auf die SSD geschrieben, und der bisherige Puffer lässt sich noch speichern.
- Das Fenster ist ein eigener Prozess. Beim Zocken schließen, dann belegt es keinen RAM.

| Hotkey (Standard) | Speichert |
|---|---|
| `Ctrl+Shift+F8` | letzte 30 Sekunden |
| `Ctrl+Shift+F9` | letzte 5 Minuten |
| `Ctrl+Shift+F10` | letzte 30 Minuten |

- Clips landen in `Videos\ReplayClip`.
- Der Ton beim Drücken bestätigt den Hotkey; die Benachrichtigung kommt, wenn die Datei fertig ist.

## Clips kürzen

`Edit` im Tab **Clips** oder ein Klick auf die Meldung `Clip saved` öffnet den Editor.

1. Auf die Zeitleiste klicken, um eine Stelle anzusehen (`←`/`→` springt 5 Sekunden, mit `Shift` 1 Minute).
2. Die grünen Griffe ziehen oder `I` (Start) und `O` (Ende) drücken.
3. `Save as new clip` behält das Original, `Replace original` löscht den Rest endgültig.

- Geschnitten wird ohne Neukodierung, also schnell und verlustfrei. Der Clip beginnt dadurch bis zu 2 Sekunden früher.
- Mehrere gute Stellen: nacheinander jeweils mit `Save as new clip` speichern.

## Gut zu wissen

- **Speicherplatz:** Der Puffer liegt auf der Festplatte, nicht im RAM. Bei 20 Mbit/s sind das bis zu ca. 5,2 GB. Er wird beim Beenden gelöscht.
- **SSD-Abnutzung:** Bei 20 Mbit/s schreibt die App ca. 10 GB pro Stunde, unabhängig von der Pufferlänge. Weniger wird es nur über die Bitrate: Für 720p reichen meist 8 Mbit/s, das halbiert die Menge. Der Tab **Stats** zeigt, wie viel es bisher war; den TBW-Wert der eigenen SSD trägt man unter **Settings** ein.
- **Stats:** Gezählt wird ab Version 2.1 und nur, was ReplayClip selbst schreibt. Die Daten liegen lokal in `%APPDATA%\ReplayClip\stats.json` (unter 50 KB pro Jahr).
- **Zwei Tonspuren:** System und Mikrofon sind getrennt. Viele Player und Discord spielen nur die erste Spur ab. Wer Clips direkt teilt, stellt **Tracks** auf `Mixed`.
- **Clip-Länge:** Ein Clip beginnt am letzten Keyframe und kann daher bis zu 2 Sekunden länger sein. Dafür wird das Video ohne Neukodierung kopiert.
- **Auflösung:** Der gewählte Wert ist die maximale Bildhöhe. Kleinere Monitore werden nie hochskaliert.
- **Mikrofon:** `Windows default` folgt dem Standardgerät. Ein fest gewähltes Mikrofon wird nie durch ein anderes ersetzt; ist es abgesteckt, bleibt die Spur stumm.
- **Encoder prüfen:** Der Tab **Record** zeigt den aktiven Encoder. Steht dort `CPU`, läuft NVENC nicht, meist wegen eines veralteten Treibers.
- **Fehler melden:** Unerwartete Fehler stehen in `%APPDATA%\ReplayClip\crash.log`.
- **Nicht aufnehmbar:** Kopiergeschützte Inhalte (Netflix usw.), der Sperrbildschirm und UAC-Dialoge.

## Anti-Cheat

ReplayClip nimmt den Bildschirm auf, nicht das Spiel. Es gibt keine DLL-Injection, keine Hooks, kein Overlay, keinen Zugriff auf Spielprozesse oder deren Speicher, keinen Treiber und keine Admin-Rechte. Hotkeys laufen über das normale `RegisterHotKey`.

| Anti-Cheat | Stand (Dezember 2026) |
|---|---|
| BattlEye | FAQ: kein Bann für Nicht-Cheat-Programme wie Fraps oder Overlays |
| VAC / CS2 Trusted Mode | Blockiert fremde Dateien im Spiel; ReplayClip lädt dort keine |
| Vanguard | Geht gegen Speicherzugriffe vor; eine Allowlist gibt es laut Riot nicht |
| FACEIT | Unterstützt offizielles OBS; zu Desktop-Aufnahme keine Aussage gefunden |
| EAC, RICOCHET | Keine offizielle Aussage gefunden |

Eine Garantie ist das nicht: Kein Hersteller hat ReplayClip freigegeben, und mit laufenden Anti-Cheats wurde es nicht getestet. Regeln einzelner Turniere können Aufnahmesoftware zusätzlich einschränken.

## Aufbau

```
src/ReplayClip.Core    Puffer, FFmpeg-Steuerung, Export, Schnitt (plattformneutral, getestet)
src/ReplayClip         Recorder: Tray, Hotkeys, WASAPI-Audio
src/ReplayClip.UI      Fenster (WPF): Record, Clips, Editor, Settings
tests/                 Unit- und End-to-End-Tests (brauchen ffmpeg und ffprobe im PATH)
```

- Recorder und Fenster sprechen über eine lokale Named Pipe, die nur der eigene Benutzer öffnen kann.
- FFmpeg greift den Bildschirm per Desktop Duplication ab und kodiert mit NVENC. Die Frames verlassen die GPU dabei nicht.
- Das Video landet in 2-Sekunden-Segmenten, der Ton separat als PCM. Beide teilen sich eine monotone Uhr.
- Beim Hotkey werden die passenden Segmente zusammengefügt; nur der Ton wird kodiert.

FFmpeg steht in der hier verwendeten Variante unter der GPL, NAudio unter MIT.
