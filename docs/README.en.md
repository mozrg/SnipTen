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
  Fast native screenshot and annotation app for <b>Windows 10</b> (and Windows 11): the clean workflow of <b>Windows 11</b> Snipping Tool, <b>Lightshot</b>-style on-screen markup, ~6 MB tray RAM, and open source.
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
  <img src="../web/screenshots/real-editor.png" alt="SnipTen editor with one-click OCR personal data redaction" width="820"/>
</p>

<table>
  <tr>
    <td width="50%" align="center">
      <img src="../web/screenshots/real-beautify.png" alt="Beautify Export"/><br/>
      <sub><b>Beautify Export</b> (gradients, padding, corners, shadow)</sub>
    </td>
    <td width="50%" align="center">
      <img src="../web/screenshots/real-ruler.png" alt="Pixel Ruler"/><br/>
      <sub><b>Pixel Ruler</b> &amp; wheel-zoomable loupe with HEX picker</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="../web/screenshots/real-ocr.png" alt="Offline OCR and translation"/><br/>
      <sub><b>Offline OCR</b> (dark-theme boost) &amp; optional translator</sub>
    </td>
    <td width="50%" align="center">
      <img src="../web/screenshots/real-qr.png" alt="QR Code Reader"/><br/>
      <sub><b>QR Code Reader</b> directly from the screen</sub>
    </td>
  </tr>
</table>

---

## Features

- **6 Capture Modes**: rectangle, single window (DWM bounds without shadows), full screen, freeform lasso, **pixel ruler** (`R` / `Ctrl+Shift+M`), and **video recording** (`Ctrl+Shift+V`, optional addon).
- **Modular Video Recording Addon (~32 MB, optional)**: install via checkbox in `SnipTenSetup.exe` or 1-click inside Settings — keeps the base app at ~7 MB and ~6 MB tray RAM. Records **MP4 (H.264 + AAC)**, **GIF**, and **WebM (VP8 + Opus)** at 30/60 FPS with pause/resume, native WASAPI system audio loopback + microphone, and **SHA-256** verification.
- **Any Custom Hotkeys**: record any key and any modifier combo (`Ctrl`, `Shift`, `Alt`, `Win`, `PrintScreen`, `Backspace`, `Delete`, `F1–F24`, media keys).
- **Quick On-Screen Markup & Full Editor**: pen, highlighter, shapes, text, blur/pixelate, numbered step badges `1, 2, 3`, crop, eraser, and Spacebar panning.
- **One-Click Personal Data Auto-Redaction (OCR)**: detects emails, phone numbers, and card numbers, blurs them, and automatically overwrites the auto-saved file in `Screenshots` (always double-check by eye before sharing).
- **Beautify Export** (`Ctrl+Shift+B`): smooth hardware-accelerated preview for gradient backdrops, padding, rounded corners, shadow, and aspect ratios (`Auto`, `16:9`, `4:3`, `1:1`).
- **Offline OCR + Optional Online 12-Language Translator** (`Ctrl+Shift+T`): upscales small fonts and enhances dark themes before recognition.
- **Screen QR Code Reader** (`Ctrl+Shift+Q`), **wheel-zoomable loupe & HEX picker**, **pin on top** (`Ctrl+P`), **drag directly into Telegram / Discord**, **repeat last region**, and simultaneous export to **7 formats** (`PNG`, `JPEG`, `BMP`, `GIF`, `TIFF`, `ICO`, `PDF`).
- **6 UI Languages** (`RU`, `EN`, `UK`, `DE`, `ES`, `FR`), localized in-app update changelogs, Step-0 language picker in `SnipTenSetup.exe`, and ~6 MB RAM while idle in the tray.

## Privacy & Security

- **OCR** and **Personal Data Auto-Redaction** run 100% locally via Windows 10's WinRT engine — screenshots are never uploaded.
- **Text Translation** is optional and sends recognized text online to **Google Translate** (unofficial endpoint, may change) with **MyMemory** fallback. Avoid translating personal or sensitive data.
- Editing or running Auto-Redact automatically overwrites the auto-saved file(s) in `Screenshots` so unredacted originals do not remain on disk.
- **SHA-256 Verification (Updates & Video Addon)**: downloaded updates and the FFmpeg video addon are verified against `SHA256SUMS.txt` / GitHub release digests before launch. When elevated, both `%ProgramData%\SnipTen` and `%ProgramData%\SnipTen\Updates` are protected with Administrators/SYSTEM-only ACLs, owner verification, and symlink rejection.
- **Game Mode (Manual UAC)**: for Administrator-elevated games, use **Restart as Admin (for games)** manually from the tray menu or Settings (elevated autostart from `%LOCALAPPDATA%` is intentionally avoided for security).

## Installation

Download from [snipten-web.vercel.app](https://snipten-web.vercel.app) or [GitHub Releases](https://github.com/mozrg/SnipTen/releases):

- **`SnipTenSetup.exe`** (~7 MB) — lightweight installer (requires [.NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/8.0)).
- **`SnipTenSetup-Standalone.exe`** — self-contained installer, **no .NET installation required**.
- Portable builds (`SnipTen.exe`, `SnipTen-Standalone.exe`) and `SHA256SUMS.txt` are also attached.

## License

Licensed under the [MIT License](../LICENSE).
