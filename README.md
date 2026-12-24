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
  Быстрое нативное приложение для скриншотов и разметки на <b>Windows 10</b> (и Windows 11): удобство «Ножниц» из <b>Windows 11</b>, скорость разметки как в <b>Lightshot</b>, ~6 МБ ОЗУ в трее и открытый код.
</p>

<p align="center">
  <a href="https://snipten-web.vercel.app"><b>Сайт проекта (snipten-web.vercel.app)</b></a> •
  <a href="https://github.com/mozrg/SnipTen/releases/latest">Скачать последний релиз</a> •
  <a href="CHANGELOG.md">История обновлений</a> •
  <a href="LICENSE">MIT License</a>
</p>

---

## Скриншоты

<p align="center">
  <img src="web/screenshots/real-editor.png" alt="Редактор SnipTen и автоскрытие личных данных" width="820"/>
</p>

<table>
  <tr>
    <td width="50%" align="center">
      <img src="web/screenshots/real-beautify.png" alt="Красивый экспорт"/><br/>
      <sub><b>Красивый экспорт</b> (фон, отступы, скругление, тень)</sub>
    </td>
    <td width="50%" align="center">
      <img src="web/screenshots/real-ruler.png" alt="Линейка в пикселях"/><br/>
      <sub><b>Линейка в пикселях</b> и зум-лупа с HEX-пипеткой</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="web/screenshots/real-ocr.png" alt="Офлайн-OCR и перевод"/><br/>
      <sub><b>Офлайн-OCR</b> с улучшением тёмных тем и переводчиком</sub>
    </td>
    <td width="50%" align="center">
      <img src="web/screenshots/real-qr.png" alt="Чтение QR-кодов"/><br/>
      <sub><b>Чтение QR-кодов</b> прямо с экрана</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="web/screenshots/real-settings.png" alt="Параметры и любые горячие клавиши"/><br/>
      <sub><b>Любые свои горячие клавиши</b> и гибкие настройки</sub>
    </td>
    <td width="50%" align="center">
      <img src="web/screenshots/real-installer.png" alt="Установщик SnipTen — выбор языка на шаге 0"/><br/>
      <sub><b>Установщик</b>: 6 языков на шаге 0 и преднастройка</sub>
    </td>
  </tr>
</table>

---

## Возможности

- **5 режимов захвата**: прямоугольник, окно (через DWM без теней), весь экран, произвольная форма (лассо) и **линейка в пикселях** (`R` / `Ctrl+Shift+M`).
- **Любые свои горячие клавиши**: запись любой клавиши и любой комбинации (включая `Win`, `Alt`, `PrintScreen`, `Backspace`, `Delete`, `F1–F24`, медиа-клавиши).
- **Быстрая разметка сразу на экране** и **полный редактор**: ручка, маркер, фигуры, текст, размытие/пикселизация, нумерованные метки `1, 2, 3`, обрезка, ластик, перемещение при зажатом `Пробеле`.
- **Автоскрытие личных данных (OCR)**: одна кнопка находит почты, телефоны и номера карт, размывает их и автоматически перезаписывает автосохранённый файл в папке `Screenshots` (результат всё равно стоит проверять глазами перед отправкой).
- **Красивый экспорт** (`Ctrl+Shift+B`): фон/градиент, отступы, скругление углов, мягкая тень и пропорции (`Авто`, `16:9`, `4:3`, `1:1`) с плавным предпросмотром.
- **Офлайн-OCR с улучшением тёмных тем + опциональный онлайн-перевод на 12 языков** (`Ctrl+Shift+T`).
- **Чтение QR-кодов с экрана** (`Ctrl+Shift+Q`): ссылки и Wi-Fi.
- **Лупа с зумом на колёсико и пипетка HEX** (`C` — копировать `#HEX`, `M` — скрыть/показать).
- **Закрепление снимка поверх окон** (`Ctrl+P`), **перетаскивание в Telegram / Discord**, **повтор прошлой области** и сохранение сразу в **7 форматах** (`PNG`, `JPEG`, `BMP`, `GIF`, `TIFF`, `ICO`, `PDF`).
- **6 языков интерфейса** (`RU`, `EN`, `UK`, `DE`, `ES`, `FR`), мультиязычные логи обновлений в окне апдейтера, выбор языка на шаге 0 установщика и ~6 МБ ОЗУ в трее.

## Конфиденциальность и безопасность

- **Распознавание текста (OCR)** и **автоскрытие личных данных** работают полностью локально через встроенный движок Windows 10 без отправки изображений в сеть.
- **Перевод текста** — опциональная функция: при нажатии «Перевести» распознанный текст отправляется в интернет через неофициальный эндпоинт **Google Translate** (с резервным переключением на **MyMemory**). Не переводите личные данные.
- После «Автоскрытия личных данных» и любых правок в редакторе SnipTen автоматически перезаписывает автосохранённый файл в папке `Screenshots`, чтобы незамазанный оригинал не оставался на диске.
- **Проверка обновлений по SHA-256**: перед запуском скачанного обновления SnipTen сверяет его хэш с `SHA256SUMS.txt` / дайджестом релиза GitHub. В режиме администратора обновления загружаются в `%ProgramData%\SnipTen\Updates` с правами записи только для администраторов и `SYSTEM`.
- **Режим для игр (UAC)**: если игра запущена от имени администратора, используйте ручной пункт **«Перезапустить от админа (для игр)»** в меню трея или в Параметрах (автозапуск от администратора из пользовательской папки намеренно не используется ради безопасности).

## Установка

Скачайте с [сайта snipten-web.vercel.app](https://snipten-web.vercel.app) или в разделе [GitHub Releases](https://github.com/mozrg/SnipTen/releases):

- **`SnipTenSetup.exe`** (~7 МБ) — лёгкий установщик (требуется [.NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/8.0)).
- **`SnipTenSetup-Standalone.exe`** — автономный установщик, которому **не нужен установленный .NET**.
- Также доступны портативные `SnipTen.exe` и `SnipTen-Standalone.exe`, плюс файл контрольных сумм `SHA256SUMS.txt`.

## Сборка и тесты

```powershell
dotnet test tests\SnipTen.Tests\SnipTen.Tests.csproj -c Release
.\build-release.ps1 -Version "1.0.6" -BuildAll
```

## Лицензия

Проект распространяется под лицензией [MIT](LICENSE).
