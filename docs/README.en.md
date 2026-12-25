<p align="center">
  <img src="../src/SnipTen/Assets/logo.svg" width="96" height="96" alt="SnipTen Logo"/>
</p>

<h1 align="center">SnipTen</h1>

<p align="center">
  <a href="../README.md">Русский</a> •
  <b>English</b> •
  <a href="README.uk.md">Українська</a> •
  <a href="README.de.md">Deutsch</a> •
  <a href="README.es.md">Español</a> •
  <a href="README.fr.md">Français</a>
</p>

<p align="center">
  Fast native screenshot, annotation, and GPU video recording app for <b>Windows 10</b> (and Windows 11): the clean workflow of <b>Windows 11</b> Snipping Tool, built-in NLE video editor, ~6 MB tray RAM, and open source.
</p>

<p align="center">
  <a href="https://snipten-web.vercel.app"><b>Website (snipten-web.vercel.app)</b></a> •
  <a href="https://github.com/mozrg/SnipTen/releases/latest">Download Latest Release</a> •
  <a href="../CHANGELOG.md">Changelog</a> •
  <a href="../LICENSE">MIT License</a>
</p>

---

## Screenshots

<p align="center">
  <img src="../web/screenshots/real-editor.png" alt="SnipTen editor with markup, canvas transforms, stitch, and OCR redaction" width="820"/>
</p>

<table>
  <tr>
    <td width="50%" align="center">
      <img src="../web/screenshots/real-video-trim.png" alt="Built-in NLE video editor"/><br/>
      <sub><b>NLE Video Editor</b> (split, reorder, 1×–8× zoom, crop, speed)</sub>
    </td>
    <td width="50%" align="center">
      <img src="../web/screenshots/real-beautify.png" alt="Beautify Export"/><br/>
      <sub><b>Beautify Export</b> (gradients, padding, corners, shadow)</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="../web/screenshots/real-ruler.png" alt="Pixel Ruler"/><br/>
      <sub><b>Pixel Ruler</b> &amp; independent loupe (1.2×–26×) + HEX picker</sub>
    </td>
    <td width="50%" align="center">
      <img src="../web/screenshots/real-ocr.png" alt="Offline OCR and translation"/><br/>
      <sub><b>Offline OCR</b> (dark-theme boost) &amp; optional translator</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="../web/screenshots/real-settings.png" alt="Categorized Settings with GPU encoder and audio volume balance"/><br/>
      <sub><b>Categorized Settings</b>: OBS-style display capture, GPU encoder &amp; audio balance</sub>
    </td>
    <td width="50%" align="center">
      <img src="../web/screenshots/real-tray.png" alt="Customizable Fluent tray menu" height="310"/><br/>
      <sub><b>Customizable Tray Menu</b> with quick access to all capture tools</sub>
    </td>
  </tr>
</table>

---

## Features

- **7 Capture Modes**: rectangle, single window (DWM bounds without shadows), full screen, freeform lasso, **scrolling capture for long pages** (`Ctrl+Shift+L`), **pixel ruler** (`R` / `Ctrl+Shift+M`), and **video recording** (`Ctrl+Shift+V`, optional addon).
- **Modular GPU Video Recording + Built-in NLE Video Editor (~32 MB addon)**: installs via checkbox in `SnipTenSetup` or 1-click inside Settings, keeping the base app tiny (~6 MB tray RAM). Supports **MP4 (H.264 + AAC)**, **GIF**, **WebM**, DXGI `ddagrab`, hardware **NVIDIA NVENC / AMD AMF / Intel QuickSync** (auto CPU fallback), independent System & Microphone volume balance (`10–200%`), silent keystroke burn-in, and a full NLE editor (razor split `S`, drag-to-reorder clips, `1×–8×` timeline zoom, spatial crop, `0.5×–2×` speed, PNG frame extraction, and messenger compression).
- **Full Screenshot Editor**: select, resize, and duplicate (`Ctrl+D`) annotations, **rotate 90°, flip, resize & auto-trim solid borders**, **Before/After stitch collage** with custom gap/background/badges, **Spotlight**, **Magnifier callout**, pen, highlighter, shapes, text, blur/pixelate, numbered step badges `1, 2, 3`, watermarks, 1px arrow crop nudging, and Spacebar panning.
- **One-Click Personal Data Auto-Redaction (OCR)**: detects emails, phone numbers, and card numbers locally, blurs them, and automatically overwrites the auto-saved file in `Screenshots` (always double-check by eye before sharing).
- **Beautify Export** (`Ctrl+Shift+B`), **Offline OCR + Optional 12-Language Translator** (`Ctrl+Shift+T`), **Screen QR Code Reader** (`Ctrl+Shift+Q`).
- **Independent Zoom Loupe (`1.2×–26×`) & HEX/RGB/HSL Picker** with separate trigger modes, **customizable tray menu**, **media history**, **3 calm shutter sounds (+ custom `.wav`)**, **granular mode memory**, **Game DND**, **any custom global hotkeys**, pin on top (`Ctrl+P`), drag-out to Telegram/Discord, and simultaneous export to **7 formats** (`PNG`, `JPEG`, `BMP`, `GIF`, `TIFF`, `ICO`, `PDF`).
- **6 UI Languages** (`RU`, `EN`, `UK`, `DE`, `ES`, `FR`) & JSON settings export/import.

## Privacy & Security

- **OCR** and **Personal Data Auto-Redaction** run 100% locally via Windows 10's WinRT engine — screenshots are never uploaded.
- **Text Translation** is optional and sends recognized text online to **Google Translate** (unofficial endpoint) with **MyMemory** fallback. Avoid translating personal data.
- Editing or running Auto-Redact automatically overwrites auto-saved file(s) in `Screenshots` so unredacted originals do not remain on disk.
- **SHA-256 / SHA-512 Verification**: downloaded updates, the FFmpeg video addon, and auto-installed `.NET 8` runtime are hash-verified before launch. When elevated, `%ProgramData%\SnipTen` and `%ProgramData%\SnipTen\Updates` enforce Administrators/SYSTEM-only ACLs, owner verification, and symlink rejection.
- **Game Mode (Manual UAC)**: for Administrator-elevated games, use **Restart as Admin (for games)** manually from the tray menu or Settings.

## Installation

Download from [snipten-web.vercel.app](https://snipten-web.vercel.app) or [GitHub Releases](https://github.com/mozrg/SnipTen/releases). The installer runs on Windows' built-in `.NET Framework 4.8` so it opens on any Windows 10/11 PC without pre-installed `.NET 8`:

- **`SnipTenSetup-Standalone.exe`** (~65 MB) — all-in-one installer, **no .NET installation required**.
- **`SnipTenSetup.exe`** (~7 MB) — compact installer that automatically downloads and installs official [.NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/8.0) (SHA-512 verified) if missing.
- Portable builds (`SnipTen-Standalone.exe`, `SnipTen.exe`) and `SHA256SUMS.txt` are also included.

## License

Licensed under the [MIT License](../LICENSE).
