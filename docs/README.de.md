<p align="center">
  <img src="../src/SnipTen/Assets/logo.svg" width="96" height="96" alt="SnipTen Logo"/>
</p>

<h1 align="center">SnipTen</h1>

<p align="center">
  <a href="../README.md">Русский</a> •
  <a href="README.en.md">English</a> •
  <a href="README.uk.md">Українська</a> •
  <b>Deutsch</b> •
  <a href="README.es.md">Español</a> •
  <a href="README.fr.md">Français</a>
</p>

<p align="center">
  Natives Screenshot- und Anmerkungs-Tool für <b>Windows 10</b> mit dem Komfort des <b>Windows 11</b> Snipping Tools und schneller Direktbearbeitung wie in <b>Lightshot</b>.
</p>

<p align="center">
  <a href="https://snipten-web.vercel.app"><b>Website (snipten-web.vercel.app)</b></a> •
  <a href="https://github.com/mozrg/SnipTen/releases/latest">Neueste Version herunterladen</a> •
  <a href="../CHANGELOG.md">Changelog</a>
</p>

<p align="center">
  <img src="../web/screenshots/real-editor.png" alt="SnipTen" width="760"/>
</p>

---

## Funktionen

- **6 Aufnahmemodi**: Rechteck, einzelnes Fenster, Vollbild, Freiform (Lasso), **Pixellineal** (`R` / `Strg+Umschalt+M`) und **Videoaufnahme** (`Strg+Umschalt+V`, optionales Add-on).
- **Modulares Videoaufnahme-Add-on (~32 MB, optional)**: per Haken im Installer oder 1-Klick in den Einstellungen nachladbar – unterstützt **MP4**, **GIF**, **WebM**, 30/60 FPS, Pause, WASAPI-Systemton & Mikrofon mit **SHA-256**-Prüfung.
- **Beliebige eigene Tastenkürzel**: Jede Taste und jede Kombination (`Strg`, `Umschalt`, `Alt`, `Win`, `Druck`, `Entf`, `F1–F24`, Medientasten).
- **Direktbearbeitung auf dem Bildschirm & vollständiger Editor**: Stift, Marker, Formen, Text, Verpixeln/Weichzeichnen, Schrittnummern `1, 2, 3`, Zuschnitt, Radierer und Verschieben mit Leertaste.
- **Persönliche Daten per OCR ausblenden**: Erkennt E-Mails, Telefonnummern und Kartennummern mit einem Klick (vor dem Teilen kurz prüfen).
- **Schöner Export** (`Strg+Umschalt+B`): Farbverlauf, Abstände, abgerundete Ecken, Schatten und Seitenverhältnisse (`Auto`, `16:9`, `4:3`, `1:1`).
- **Offline-OCR mit Dunkelmodus-Optimierung + Übersetzer für 12 Sprachen** (`Strg+Umschalt+T`).
- **QR-Code-Leser** (`Strg+Umschalt+Q`): Links und WLAN-Daten direkt vom Bildschirm.
- **Lupe mit Mausrad-Zoom & HEX-Pipette**, Anpinnen im Vordergrund (`Strg+P`), Ziehen in Telegram/Discord und Export in **7 Formate** (`PNG`, `JPEG`, `BMP`, `GIF`, `TIFF`, `ICO`, `PDF`).
- **6 Sprachen**, Sprachauswahl direkt in Schritt 0 des Installers `SnipTenSetup.exe`, Auto-Updates über GitHub Releases und ~6 MB RAM im Tray.

## Datenschutz & Sicherheit

- **OCR** und **Auto-Schwärzung** laufen vollständig lokal unter Windows 10; automatisch gespeicherte Dateien in `Screenshots` werden nach Bearbeitungen direkt überschrieben.
- **Übersetzung** ist optional und sendet Text ins Internet (**Google Translate** – inoffizieller Endpunkt, Fallback **MyMemory**). Keine sensiblen Daten übersetzen.
- **SHA-256-Prüfung** für Updates und Video-Add-on; im Admin-Modus sind sowohl `%ProgramData%\SnipTen` als auch `%ProgramData%\SnipTen\Updates` per Admin/SYSTEM-ACL, Besitzerprüfung und Symlink-Schutz abgesichert.

## Installation

1. Unter [Releases](https://github.com/mozrg/SnipTen/releases) herunterladen:
   - **`SnipTenSetup.exe`** (~7 MB, benötigt [.NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/8.0));
   - **`SnipTenSetup-Standalone.exe`** (**ohne .NET-Installation** lauffähig);
   - oder portabel als `SnipTen.exe` / `SnipTen-Standalone.exe`.
2. Sprache in Schritt 0 wählen, optional in Schritt 2 vorab einrichten und ohne Admin-Rechte installieren.

## Lizenz

[MIT License](../LICENSE).
