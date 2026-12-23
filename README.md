> [!NOTE]
> **Vibe-coded Projekt** – Dieses Projekt wurde größtenteils mit KI-Unterstützung entwickelt. Der Code funktioniert für meinen Anwendungsfall, ist aber nicht professionell geprüft. Nutzung auf eigene Verantwortung.

# Replayflow

Leichtgewichtiger Clip-Recorder für Windows (wie Medal, nur lokal): nimmt dauerhaft die letzten 30 Minuten auf und speichert per Hotkey einen Clip, ohne Account, Upload und Internet.

![Version](https://img.shields.io/badge/version-2.6.0-blue)
![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-lightgrey)

---

## Preview

<p align="center">
  <img src="docs/images/preview-1.png" alt="Tab Record mit Aufnahmestatus und Save-Buttons" width="45%">
  &nbsp;
  <img src="docs/images/preview-2.png" alt="Tab Stats mit Beispieldaten" width="45%">
</p>
<p align="center"><sub>Links der Tab Record, rechts der Tab Stats mit Beispieldaten.</sub></p>

---

## Inhaltsverzeichnis

- [Features](#features)
- [Voraussetzungen](#voraussetzungen)
- [Installation](#installation)
- [Nutzung](#nutzung)
- [Wichtige Hinweise](#wichtige-hinweise)
- [Konfiguration](#konfiguration)
- [Bekannte Probleme](#bekannte-probleme)
- [Lizenz](#lizenz)
- [Credits](#credits)

---

## Features

- **Replay-Puffer:** hält die letzten 1 bis 120 Minuten auf der Festplatte bereit, nicht im RAM.
- **Aufnahme über NVENC:** Aufnehmen und Kodieren passieren auf der NVIDIA-Karte. Ohne NVENC springt die CPU ein.
- **Drei Hotkeys** mit frei wählbarer Clip-Länge.
- **System-Audio und Mikrofon** als getrennte Spuren oder gemischt.
- **Editor:** schneidet den guten Teil aus einem Clip, ohne neu zu kodieren.
- **Stats:** gespeicherte Clips, Aufnahmezeit, geschriebene Datenmenge und Abnutzung pro SSD.
- **Tray-App:** Das Fenster ist ein eigener Prozess. Geschlossen belegt es keinen RAM, die Aufnahme läuft weiter.

---

## Voraussetzungen

- Windows 10 oder 11
- NVIDIA-Grafikkarte mit aktuellem Treiber (empfohlen)
- Zum Bauen: [Git](https://git-scm.com/downloads/win) und das [.NET 10 SDK](https://dotnet.microsoft.com/download)
- FFmpeg ist optional: Ein installiertes FFmpeg wird benutzt, wenn es alles Nötige kann. Sonst lädt der Build eines herunter (ca. 200 MB, einmalig).

---

## Installation

1. Projekt holen:

   ```powershell
   git clone https://github.com/xypep/ReplayFlow.git
   ```

2. Im Ordner `ReplayFlow` die Datei **`Start Replayflow.cmd`** doppelklicken. Beim ersten Mal baut sie die App, danach startet sie sie nur noch.

Das fertige Programm liegt in `dist`. Alles unter `src` ist Quellcode, dort gibt es nichts zu starten.

### Aktualisieren

**In der App:** **Settings → Updates → `Check for updates`**. Gibt es ein neueres Release, fragt Replayflow nach, lädt es und startet neu. Ist der Server nicht erreichbar, passiert nichts weiter.

**Aus dem Quellcode:** Replayflow über `Exit` im Tray-Menü beenden, dann im selben Ordner:

```powershell
git checkout main
git pull
powershell -ExecutionPolicy Bypass -File build.ps1
```

- **Umstieg von ReplayClip:** So hieß die App bis Version 2.1. Alte Version vorher über `Exit` beenden. Replayflow übernimmt beim ersten Start Einstellungen, Stats und Autostart. Vorhandene Clips bleiben im bisherigen Ordner.
- **Ohne .NET auf dem Ziel-PC:** `build.ps1 -SelfContained` packt die Runtime mit ein.
- **Verschieben:** immer den ganzen Ordner `dist`, nicht nur die `.exe`.
- **`build.ps1` ist nicht vorhanden:** Der Ordner ist veraltet oder du bist im falschen. Nach `git pull` muss `dir` die Datei zeigen.

<details>
<summary>Ein Release veröffentlichen</summary>

**GitHub:** `Version` in `Directory.Build.props` erhöhen und nach `main` mergen. Der Workflow `Release` testet, baut und veröffentlicht dann von selbst.

**Forgejo oder von Hand:**

1. `Version` erhöhen und das Paket bauen:

   ```powershell
   powershell -ExecutionPolicy Bypass -File build.ps1 -Package
   ```

2. Ein Release mit dem Tag `v` + Version anlegen, z. B. `v2.6.0`.
3. `Replayflow.zip` und `Replayflow.zip.sha256` aus dem Ordner `release` anhängen. Der Beschreibungstext erscheint in der App.

Das Repository muss ohne Anmeldung lesbar sein. Das Paket enthält kein FFmpeg und ist deshalb nur für Updates gedacht.

</details>

<details>
<summary>Aufbau des Quellcodes</summary>

```text
src/Replayflow.Core    Puffer, FFmpeg-Steuerung, Export, Schnitt, Stats (plattformneutral, getestet)
src/Replayflow         Recorder: Tray, Hotkeys, WASAPI-Audio
src/Replayflow.UI      Fenster (WPF): Record, Clips, Editor, Stats, Settings
tests/                 Unit- und End-to-End-Tests (brauchen ffmpeg und ffprobe im PATH)
```

- FFmpeg greift den Bildschirm per Desktop Duplication ab und schreibt 2-Sekunden-Segmente, als Dateien oder direkt in den RAM. Der Ton liegt separat als PCM, beide teilen sich eine monotone Uhr.
- Beim Hotkey werden die passenden Segmente zusammengefügt. Nur der Ton wird dabei kodiert.
- Recorder und Fenster sprechen über eine lokale Named Pipe, die nur der eigene Benutzer öffnen kann.

</details>

---

## Nutzung

1. `Start Replayflow.cmd` doppelklicken. Die Aufnahme beginnt sofort, und das Fenster öffnet sich.
2. Im Tab **Record** prüfen, ob bei `Encoder` NVENC steht.
3. Beim Spielen das Fenster schließen. Die Aufnahme läuft im Tray weiter (grün = nimmt auf, grau = pausiert oder Fehler).
4. Nach einer guten Szene den Hotkey drücken. Ein kurzer Ton bestätigt den Druck, die Meldung `Clip saved` kommt, sobald die Datei fertig ist.
5. Den Clip im Tab **Clips** ansehen, umbenennen, kürzen oder löschen. Die Dateien liegen in `Videos\Replayflow`.

| Hotkey / Befehl | Funktion |
|-----------------|----------|
| `Ctrl+Shift+F8` | speichert die letzten 30 Sekunden |
| `Ctrl+Shift+F9` | speichert die letzten 5 Minuten |
| `Ctrl+Shift+F10` | speichert die letzten 30 Minuten |
| Doppelklick auf das Tray-Icon | öffnet das Fenster |
| `Pause recording` im Tray-Menü | hält die Aufnahme an, es wird nichts mehr geschrieben |
| `Exit` im Tray-Menü | beendet alles |

**Clips kürzen:** `Edit` im Tab **Clips** oder ein Klick auf die Meldung `Clip saved` öffnet den Editor.

| Taste im Editor | Funktion |
|-----------------|----------|
| `←` / `→` | 5 Sekunden springen, mit `Shift` 1 Minute |
| `I` / `O` | Start / Ende setzen (oder die grünen Griffe ziehen) |

---

## Wichtige Hinweise

> [!WARNING]
> - `Replace original` im Editor löscht den weggeschnittenen Teil endgültig. `Save as new clip` behält das Original.
> - Der Puffer wird beim Beenden gelöscht, ebenso beim Ändern der Einstellungen für Video, Pufferlänge, Pufferordner und Audioquellen. Die App warnt vor dem Anwenden.

> [!CAUTION]
> Aufgenommen wird der **ganze Monitor**, nicht nur das Spiel, dazu standardmäßig System-Audio und Mikrofon. Private Chats, Passwörter und die Stimmen anderer können also in Clips landen. Vor dem Teilen ansehen.

> [!IMPORTANT]
> - **SSD-Abnutzung:** Bei 20 Mbit/s schreibt die App bis zu ca. 10 GB pro Stunde, unabhängig von der Pufferlänge. Mit `Keep it in: RAM` ist es fast nichts. Sonst hilft eine niedrigere Bitrate: Für 720p reichen meist 8 Mbit/s, das halbiert die Menge.
> - **Internet** nutzt die App nur, wenn du auf `Check for updates` klickst. Sonst braucht es nur der Build (NuGet und eventuell FFmpeg).

### Anti-Cheat

Replayflow nimmt den Bildschirm auf, nicht das Spiel. Es gibt keine DLL-Injection, kein Overlay, keinen Zugriff auf Spielprozesse oder deren Speicher, keinen Treiber und keine Admin-Rechte. Hotkeys laufen über das normale `RegisterHotKey`.

| Anti-Cheat | Stand (Dezember 2026) |
|---|---|
| BattlEye | FAQ: kein Bann für Nicht-Cheat-Programme wie Fraps oder Overlays |
| VAC / CS2 Trusted Mode | Blockiert fremde Dateien im Spiel; Replayflow lädt dort keine |
| Vanguard | Geht gegen Speicherzugriffe vor; eine Allowlist gibt es laut Riot nicht |
| FACEIT | Unterstützt offizielles OBS; zu Desktop-Aufnahme keine Aussage gefunden |
| EAC, RICOCHET | Keine offizielle Aussage gefunden |

Eine Garantie ist das nicht: Kein Hersteller hat Replayflow freigegeben, und mit laufenden Anti-Cheats wurde es nicht getestet. Regeln einzelner Turniere können Aufnahmesoftware zusätzlich einschränken.

---

## Konfiguration

Alles lässt sich im Tab **Settings** ändern. Gespeichert wird in `%APPDATA%\Replayflow\settings.json`.

| Einstellung | Standard | Hinweis |
|---|---|---|
| Buffer | 30 min | 1 bis 120 min, bei 20 Mbit/s bis zu ca. 5,2 GB |
| Keep it in | Disk | `RAM` schont die SSD: Geschrieben werden nur gespeicherte Clips. Der Buffer belegt dann entsprechend viel RAM und gibt bei Knappheit seine ältesten Minuten ab. |
| SSDs: Endurance (TBW) | 100 | Pro SSD, Wert aus dem Datenblatt. Der Standard ist absichtlich vorsichtig. Nur für den Tab **Stats** |
| SSDs: Already written (TB) | 0 | Pro SSD, z. B. `Total Host Writes` aus CrystalDiskInfo. Erst damit zeigt **Stats**, wie viele Jahre noch bleiben. |
| Resolution | Native | maximale Bildhöhe, kleinere Monitore werden nie hochskaliert |
| Frames per second | 60 | 15 bis 240 |
| Bitrate limit | 20 Mbit/s | 2 bis 150 Mbit/s |
| Save space in calm scenes | ON | Gleichbleibende Qualität, ruhige Szenen brauchen weniger Platz. `OFF`: Die Bitrate ist der Durchschnitt. |
| Monitor | 1 | |
| System audio / Microphone | ON | |
| Microphone (Gerät) | Windows default | Ein fest gewähltes Gerät wird nie ersetzt. Ist es abgesteckt, bleibt die Spur stumm. |
| Tracks | Separate | `Mixed` zum direkten Teilen, denn Discord und viele Player spielen nur die erste Spur |
| Hotkeys | siehe [Nutzung](#nutzung) | Länge je Hotkey 5 bis 7200 Sekunden |
| Sound | Soft | Ton beim Speichern: `Off`, `Soft` (leise, eigener Ton) oder `Windows sound` |
| Message after saving | ON | Meldung `Clip saved`. Fehler werden immer gezeigt. |
| Updates: Source | GitHub | Adresse des Repositorys auf GitHub oder einem Forgejo-Server, z. B. `https://server/owner/repository` |
| Start with Windows | OFF | startet ohne Fenster im Tray |

Weitere Dateien im selben Ordner: `stats.json` (Stats, unter 70 KB pro Jahr) und `crash.log` (unerwartete Fehler).

---

## Bekannte Probleme

- **Clip beginnt bis zu 2 Sekunden früher:** Video wird ohne Neukodierung kopiert und kann nur an einem Keyframe beginnen. Dafür geht es schnell und verlustfrei.
- **`Encoder` zeigt `CPU`:** NVENC läuft nicht, meist wegen eines veralteten Treibers. Treiber aktualisieren und Replayflow neu starten.
- **Schwarzes oder fehlendes Bild:** Kopiergeschützte Inhalte (Netflix usw.), der Sperrbildschirm und UAC-Dialoge lassen sich nicht aufnehmen.
- **Hotkey reagiert nicht:** Er gehört einem anderen Programm. Die Statusleiste zeigt das an; im Tab **Settings** einen anderen wählen.

---

## Lizenz

[LIZENZ] – noch nicht festgelegt.

---

## Credits

- [FFmpeg](https://ffmpeg.org) (GPL, Build von [BtbN](https://github.com/BtbN/FFmpeg-Builds)) – Aufnahme, Kodierung und Schnitt
- [NAudio](https://github.com/naudio/NAudio) (MIT) – Audioaufnahme über WASAPI
- [Blur-AutoClicker](https://github.com/Blur009/Blur-AutoClicker) – Inspiration für das Design, kein Code übernommen
- Entwickelt mit Unterstützung von Claude
