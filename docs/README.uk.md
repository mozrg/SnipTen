<p align="center">
  <img src="../src/SnipTen/Assets/logo.svg" width="96" height="96" alt="SnipTen Logo"/>
</p>

<h1 align="center">SnipTen</h1>

<p align="center">
  <a href="../README.md">Русский</a> •
  <a href="README.en.md">English</a> •
  <b>Українська</b> •
  <a href="README.de.md">Deutsch</a> •
  <a href="README.es.md">Español</a> •
  <a href="README.fr.md">Français</a>
</p>

<p align="center">
  Нативний додаток для швидких знімків екрана, редагування та запису відео на GPU для <b>Windows 10</b> (і Windows 11): зручність «Ножиць» із <b>Windows 11</b>, вбудований NLE-відеоредактор і ~6 МБ ОЗП у треї.
</p>

<p align="center">
  <a href="https://snipten-web.vercel.app"><b>Сайт (snipten-web.vercel.app)</b></a> •
  <a href="https://github.com/mozrg/SnipTen/releases/latest">Завантажити останній реліз</a> •
  <a href="../CHANGELOG.md">Історія оновлень</a>
</p>

<p align="center">
  <img src="../web/screenshots/real-editor.png" alt="SnipTen" width="760"/>
</p>

---

## Можливості

- **7 режимів захоплення**: прямокутник, окреме вікно, весь екран, ласо, **прокручуваний скриншот довгих сторінок** (`Ctrl+Shift+L`), **лінійка в пікселях** (`R` / `Ctrl+Shift+M`) та **запис відео** (`Ctrl+Shift+V`, опціональний аддон).
- **Модульний запис відео на GPU + NLE-відеоредактор (аддон ~32 МБ)**: підтримує **MP4**, **GIF**, **WebM**, DXGI `ddagrab`, апаратне кодування **NVENC / AMF / QuickSync** (з авто-переходом на ЦП), окремий баланс гучності системи й мікрофона (`10–200%`), нарізку (`S`), перестановку кліпів, зум таймлайну `1×–8×`, кадрування, швидкість `0.5×–2×` та стиснення для чатів.
- **Повний редактор знімків**: виділення, масштабування та дублювання (`Ctrl+D`), **поворот 90°, віддзеркалення, ресайз та автообрізка полів**, **колаж «До / Після»**, Spotlight, виноска-лупа, мітки `1, 2, 3`, розмиття й водяний знак.
- **Автоприховування особистих даних (OCR)**, **гарний експорт** (`Ctrl+Shift+B`), **офлайн-OCR + переклад на 12 мов** (`Ctrl+Shift+T`) та **читання QR-кодів** (`Ctrl+Shift+Q`).
- **Незалежні лупа (`1.2×–26×`) і HEX-піпетка**, конструктор меню трея, історія файлів, 3 тихих звуки затвора (+ свій `.wav`), запам'ятовування режимів, будь-які гарячі клавіші та мультиекспорт у **7 форматів** (`PNG`, `JPEG`, `BMP`, `GIF`, `TIFF`, `ICO`, `PDF`).

## Встановлення

Універсальний інсталятор працює на вбудованому `.NET Framework 4.8` і відкривається на будь-якому ПК Windows 10/11 без `.NET 8` ([Releases](https://github.com/mozrg/SnipTen/releases)):
- **`SnipTenSetup-Standalone.exe`** (~65 МБ) — автономна збірка **без встановлення .NET**;
- **`SnipTenSetup.exe`** (~7 МБ) — компактний інсталятор з автоматичним встановленням .NET 8 (перевірка SHA-512) за потреби;
- або портативні `SnipTen-Standalone.exe` / `SnipTen.exe`.

## Ліцензія

[MIT License](../LICENSE).
