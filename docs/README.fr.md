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
  Application native de capture et d'annotation pour <b>Windows 10</b>, combinant l'ergonomie de l'Outil Capture de <b>Windows 11</b> et la rapidité d'annotation à l'écran façon <b>Lightshot</b>.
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

- **6 modes de capture** : rectangle, fenêtre, plein écran, forme libre, **règle en pixels** (`R` / `Ctrl+Maj+M`) et **enregistrement vidéo** (`Ctrl+Maj+V`, module optionnel).
- **Enregistrement vidéo modulaire (module ~32 Mo, optionnel)** : installable dans l'installeur ou en 1 clic dans les Paramètres ; **MP4**, **GIF**, **WebM**, 30/60 FPS, pause, audio système WASAPI et micro vérifiés par **SHA-256**.
- **Raccourcis clavier libres** : assignez n'importe quelle touche et combinaison (`Ctrl`, `Maj`, `Alt`, `Win`, `Impr. écran`, `Suppr`, `F1–F24`, touches multimédias).
- **Annotation rapide à l'écran et éditeur complet** : stylo, surligneur, formes, texte, flou/pixellisation, pastilles `1, 2, 3`, rognage et gomme.
- **Masquage des données personnelles par OCR en 1 clic** : détecte e-mails, téléphones et cartes (vérifiez toujours avant l'envoi).
- **Export soigné** (`Ctrl+Maj+B`) : fond dégradé, marges, coins arrondis, ombre et ratios (`Auto`, `16:9`, `4:3`, `1:1`).
- **OCR hors ligne optimisé pour le mode sombre + traducteur 12 langues** (`Ctrl+Maj+T`).
- **Lecteur de QR codes** (`Ctrl+Maj+Q`), **loupe à zoom molette et pipette HEX**, épinglage au premier plan (`Ctrl+P`), glisser-déposer vers Telegram/Discord et export en **7 formats** (`PNG`, `JPEG`, `BMP`, `GIF`, `TIFF`, `ICO`, `PDF`).
- **6 langues**, choix de la langue dès l'étape 0 de `SnipTenSetup.exe`, mises à jour automatiques et ~6 Mo de RAM en arrière-plan.

## Confidentialité et sécurité

- L'**OCR** et le **masquage automatique** fonctionnent entièrement hors ligne ; après modification ou masquage, le fichier dans `Screenshots` est automatiquement écrasé.
- La **traduction** est optionnelle et envoie le texte sur Internet (**Google Translate** / **MyMemory**). Évitez de traduire des données sensibles.
- **Vérification SHA-256** obligatoire pour les mises à jour et le module vidéo ; en mode administrateur, `%ProgramData%\SnipTen` et `%ProgramData%\SnipTen\Updates` sont protégés par ACL Administrateurs/SYSTEM uniquement, vérification du propriétaire et rejet des liens symboliques.

## Installation

1. Téléchargez depuis [Releases](https://github.com/mozrg/SnipTen/releases) :
   - **`SnipTenSetup.exe`** (~7 Mo, nécessite [.NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/8.0)) ;
   - **`SnipTenSetup-Standalone.exe`** (version autonome **sans installation de .NET**) ;
   - ou les versions portables `SnipTen.exe` / `SnipTen-Standalone.exe`.
2. Choisissez la langue à l'étape 0, pré-configurez à l'étape 2 et installez sans droits administrateur.

## Licence

[MIT License](../LICENSE).
