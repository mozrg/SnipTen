<p align="center">
  <img src="../src/SnipTen/Assets/logo.svg" width="96" height="96" alt="SnipTen Logo"/>
</p>

<h1 align="center">SnipTen</h1>

<p align="center">
  <a href="../README.md">Русский</a> •
  <a href="README.en.md">English</a> •
  <a href="README.uk.md">Українська</a> •
  <a href="README.de.md">Deutsch</a> •
  <a href="README.es.md">Español</a> •
  <b>Français</b>
</p>

<p align="center">
  Application native de capture, d'annotation et de vidéo GPU pour <b>Windows 10</b> (et Windows 11) : l'ergonomie de l'Outil Capture de <b>Windows 11</b>, éditeur vidéo NLE intégré et ~6 Mo de RAM en arrière-plan.
</p>

<p align="center">
  <a href="https://snipten-web.vercel.app"><b>Site web (snipten-web.vercel.app)</b></a> •
  <a href="https://github.com/mozrg/SnipTen/releases/latest">Télécharger la dernière version</a> •
  <a href="../CHANGELOG.md">Journal des modifications</a>
</p>

<p align="center">
  <img src="../web/screenshots/real-editor.png" alt="SnipTen" width="760"/>
</p>

---

## Fonctionnalités

- **7 modes de capture** : rectangle, fenêtre, plein écran, forme libre, **capture défilante** (`Ctrl+Maj+L`), **règle en pixels** (`R` / `Ctrl+Maj+M`) et **enregistrement vidéo** (`Ctrl+Maj+V`, module optionnel).
- **Vidéo GPU modulaire + éditeur NLE (module ~32 Mo)** : **MP4**, **GIF**, **WebM**, DXGI `ddagrab`, **NVIDIA NVENC / AMD AMF / Intel QuickSync** (repli CPU auto), volume indépendant système et micro (`10–200 %`), découpe (`S`), réorganisation, zoom timeline `1×–8×`, recadrage, vitesse `0.5×–2×` et compression pour messageries.
- **Éditeur complet** : sélection, redimensionnement et duplication (`Ctrl+D`), **rotation 90°, symétrie, taille et rognage auto des bordures**, **collage « Avant / Après »**, Spotlight, loupe de détail, pastilles `1, 2, 3`, floutage et filigrane.
- **Masquage auto par OCR**, **export soigné** (`Ctrl+Maj+B`), **OCR hors ligne + traducteur 12 langues** (`Ctrl+Maj+T`) et **lecteur de QR codes** (`Ctrl+Maj+Q`).
- **Loupe (`1.2×–26×`) et pipette HEX indépendantes**, menu tray sur mesure, historique, 3 sons d'obturateur discrets (+ `.wav` perso), mémoire des modes, raccourcis libres et **7 formats** (`PNG`, `JPEG`, `BMP`, `GIF`, `TIFF`, `ICO`, `PDF`).

## Installation

L'installeur universel utilise `.NET Framework 4.8` intégré à Windows et se lance sur tout PC Windows 10/11 sans `.NET 8` ([Releases](https://github.com/mozrg/SnipTen/releases)) :
- **`SnipTenSetup-Standalone.exe`** (~65 Mo) — tout-en-un **sans installation de .NET** ;
- **`SnipTenSetup.exe`** (~7 Mo) — compact, installe .NET 8 automatiquement (vérifié SHA-512) si besoin ;
- ou versions portables `SnipTen-Standalone.exe` / `SnipTen.exe`.

## Licence

[MIT License](../LICENSE).
