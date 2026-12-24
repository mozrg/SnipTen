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
  Native screenshot and annotation app for <b>Windows 10</b>, combining the clean workflow of the <b>Windows 11</b> Snipping Tool with fast <b>Lightshot</b>-style on-screen markup.
</p>

<p align="center">
  <a href="https://github.com/mozrg/SnipTen/releases/latest">Download Latest Release</a> •
  <a href="../CHANGELOG.md">Changelog</a>
</p>

---

## Features

- **5 Capture Modes**: rectangle, single window (DWM bounds without shadows), full screen, freeform lasso, and **pixel ruler** (`R` / `Ctrl+Shift+M`).
- **Any Custom Hotkeys**: record any key and any modifier combo (`Ctrl`, `Shift`, `Alt`, `Win`, `PrintScreen`, `Backspace`, `Delete`, `F1–F24`, media keys).
- **Quick On-Screen Markup & Full Editor**: pen, highlighter, shapes, text, blur/pixelate, numbered step badges `1, 2, 3`, crop, eraser, and Spacebar panning.
- **One-Click Personal Data Auto-Redaction (OCR)**: detects emails, phone numbers, and card numbers, blurs them, and automatically overwrites the auto-saved file in `Screenshots` (always double-check by eye before sharing).
- **Beautify Export** (`Ctrl+Shift+B`): smooth hardware-accelerated preview for gradient backdrops, padding, rounded corners, shadow, and aspect ratios (`Auto`, `16:9`, `4:3`, `1:1`).
- **Offline OCR + Optional Online 12-Language Translator** (`Ctrl+Shift+T`): upscales small fonts and enhances dark themes before recognition.
- **Screen QR Code Reader** (`Ctrl+Shift+Q`): extracts links and Wi-Fi credentials.
- **Wheel-Zoomable Loupe & HEX Picker** (`C` copies `#HEX`, `M` toggles for the current capture).
- **Pin on Top** (`Ctrl+P`), **drag directly into Telegram / Discord**, **repeat last region**, and simultaneous export to **7 formats** (`PNG`, `JPEG`, `BMP`, `GIF`, `TIFF`, `ICO`, `PDF`).
- **6 UI Languages** (`RU`, `EN`, `UK`, `DE`, `ES`, `FR`), Step-0 language picker in `SnipTenSetup.exe`, periodic GitHub Releases update checks, and ~6 MB RAM while idle in the tray.

## Privacy

- **OCR** and **Personal Data Auto-Redaction** run 100% locally via Windows 10's built-in WinRT engine — screenshots are never uploaded.
- **Text Translation** is optional and sends recognized text over the internet to **Google Translate** (unofficial endpoint, may change) with **MyMemory** fallback. Avoid translating personal or sensitive data.
- Editing or running Auto-Redact automatically overwrites the auto-saved file(s) in `Screenshots` so unredacted originals do not remain on disk.

## Installation

1. Download from [Releases](https://github.com/mozrg/SnipTen/releases):
   - **`SnipTenSetup.exe`** (~7 MB) — lightweight installer (requires [.NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/8.0)).
   - **`SnipTenSetup-Standalone.exe`** — self-contained installer, **no .NET installation required**.
   - Portable builds (`SnipTen.exe` and `SnipTen-Standalone.exe`) are also attached.
2. Choose your language on step 0, optionally pre-configure settings on step 2, and click **Install SnipTen** (no admin rights required).
3. Press **`PrintScreen`** anytime.

## License

Licensed under the [MIT License](../LICENSE).
