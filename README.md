<p align="center">
  <img src="src/SnipTen/Assets/logo.svg" width="96" height="96" alt="SnipTen Logo"/>
</p>

<h1 align="center">SnipTen</h1>

<p align="center">
  <b>Русский</b> •
  <a href="docs/README.en.md">English</a> •
  <a href="docs/README.uk.md">Українська</a> •
  <a href="docs/README.de.md">Deutsch</a> •
  <a href="docs/README.es.md">Español</a> •
  <a href="docs/README.fr.md">Français</a>
</p>

<p align="center">
  Нативное приложение для создания и редактирования скриншотов на <b>Windows 10</b>, повторяющее удобство «Ножниц» из <b>Windows 11</b> и скорость разметки в стиле <b>Lightshot</b>.
</p>

<p align="center">
  <a href="https://github.com/mozrg/SnipTen/releases/latest">Скачать последний релиз</a> •
  <a href="CHANGELOG.md">История обновлений</a> •
  <a href="https://vercel.com/new/clone?repository-url=https://github.com/mozrg/SnipTen">Задеплоить сайт на Vercel</a>
</p>

---

## Возможности

- **5 режимов захвата**: прямоугольник, окно (через DWM без теней), весь экран, произвольная форма (лассо) и **линейка в пикселях** (`R` / `Ctrl+Shift+M`).
- **Любые свои горячие клавиши**: запись любой клавиши и любой комбинации (включая `Win`, `Alt`, `PrintScreen`, `Backspace`, `Delete`, `F1–F24`, медиа-клавиши).
- **Быстрая разметка сразу на экране** и **полный редактор**: ручка, маркер, фигуры, текст, размытие/пикселизация, нумерованные метки `1, 2, 3`, обрезка, ластик, перемещение при зажатом `Пробеле`.
- **Автоскрытие личных данных (OCR)**: одна кнопка находит почты, телефоны и номера карт и размывает их (результат стоит проверять глазами перед отправкой).
- **Красивый экспорт** (`Ctrl+Shift+B`): фон/градиент, отступы, скругление углов, мягкая тень и пропорции (`Авто`, `16:9`, `4:3`, `1:1`) с плавным предпросмотром.
- **Офлайн-OCR с улучшением тёмных тем + переводчик на 12 языков** (`Ctrl+Shift+T`).
- **Чтение QR-кодов с экрана** (`Ctrl+Shift+Q`): ссылки и Wi-Fi.
- **Лупа с зумом на колёсико и пипетка HEX** (`C` — копировать `#HEX`, `M` — скрыть/показать).
- **Закрепление снимка поверх окон** (`Ctrl+P`), **перетаскивание в Telegram / Discord**, **повтор прошлой области** и сохранение сразу в **7 форматах** (`PNG`, `JPEG`, `BMP`, `GIF`, `TIFF`, `ICO`, `PDF`).
- **6 языков интерфейса** (`RU`, `EN`, `UK`, `DE`, `ES`, `FR`), выбор языка на шаге 0 установщика `SnipTenSetup.exe`, автообновления через GitHub Releases и ~6 МБ ОЗУ в трее.

## Установка

1. Скачайте **`SnipTenSetup.exe`** в разделе [Releases](https://github.com/mozrg/SnipTen/releases).
2. Выберите язык на шаге 0, при желании настройте параметры на шаге 2 и нажмите **«Установить SnipTen»** — права администратора не требуются.
3. Нажмите **`PrintScreen`** в любой момент.

> Требуется [.NET 8 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/8.0).

## Сборка из исходников

```powershell
.\build-release.ps1 -Version "1.0.2"
```
