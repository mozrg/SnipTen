(function () {
  "use strict";

  const REPO = "mozrg/SnipTen";
  const FALLBACK_VERSION = "1.0.15";
  const FALLBACK_INSTALLER = `https://github.com/${REPO}/releases/latest/download/SnipTenSetup-Standalone.exe`;
  const FALLBACK_COMPACT = `https://github.com/${REPO}/releases/latest/download/SnipTenSetup.exe`;
  const FALLBACK_PORTABLE = `https://github.com/${REPO}/releases/latest/download/SnipTen-Standalone.exe`;

  const LANG_META = {
    ru: { code: "RU", locale: "ru-RU", commaDecimal: true },
    en: { code: "EN", locale: "en-US", commaDecimal: false },
    uk: { code: "UK", locale: "uk-UA", commaDecimal: true },
    de: { code: "DE", locale: "de-DE", commaDecimal: true },
    es: { code: "ES", locale: "es-ES", commaDecimal: true },
    fr: { code: "FR", locale: "fr-FR", commaDecimal: true }
  };

  const HERO_SHOTS = {
    editor: { src: "/screenshots/real-editor.png", captionKey: "capEditor" },
    beautify: { src: "/screenshots/real-beautify.png", captionKey: "capBeautify" },
    ruler: { src: "/screenshots/real-ruler.png", captionKey: "capRuler" },
    ocr: { src: "/screenshots/real-ocr.png", captionKey: "capOcr" },
    qr: { src: "/screenshots/real-qr.png", captionKey: "capQr" }
  };

  const I18N = {
    ru: {
      pageTitle: "SnipTen — Быстрые скриншоты, разметка, OCR и QR-сканер для Windows 10",
      skipToContent: "Перейти к содержимому",
      navFeatures: "Возможности",
      navCompare: "Сравнение",
      navDownload: "Скачать",
      headerDownload: "Скачать",
      heroTitle: "Скриншоты на Windows 10 без лишнего груза",
      heroLead: "SnipTen запускается по PrintScreen, занимает около 6 МБ в системном трее и объединяет быструю разметку на экране, автоскрытие личных данных, красивый экспорт, линейку в пикселях, зум-лупу, OCR с переводом, чтение QR-кодов и опциональный аддон записи видео (MP4, GIF, WebM + звук).",
      ctaInstaller: "Скачать SnipTen (без .NET)",
      ctaPortable: "Портативный .exe (без .NET)",
      heroMetaReq: "Бесплатно, открытый код на GitHub, 6 языков интерфейса, установка без прав администратора.",
      tabEditor: "Редактор и PII",
      tabBeautify: "Красивый экспорт",
      tabRuler: "Линейка",
      tabOcr: "OCR и перевод",
      tabQr: "QR-код",
      capEditor: "Реальный скриншот редактора SnipTen: одна кнопка нашла через OCR и скрыла почту, телефон и номер карты.",
      capBeautify: "Реальное окно «Красивый экспорт»: градиентный фон, отступы, скругление углов и мягкая тень.",
      capRuler: "Реальная линейка SnipTen: измеряет ширину, высоту и диагональ в точных пикселях.",
      capOcr: "Реальное окно OCR: распознавание текста на тёмной теме и перевод на 12 языков.",
      capQr: "Реальное окно QR-сканера: считывает QR-код со снимка и сразу открывает ссылку.",
      clickToZoom: "Нажмите на снимок для увеличения",
      metricRam: "ОЗУ в фоне при сворачивании в системный трей",
      metricModes: "режимов захвата: область, окно, экран, лассо, линейка, видео",
      metricFormats: "форматов экспорта: PNG, JPEG, PDF, ICO, TIFF, BMP, GIF",
      metricLangs: "языков интерфейса и 12 языков перевода в окне OCR",
      showHeading: "Как SnipTen выглядит и работает на самом деле",
      showSub: "Все изображения ниже — настоящие снимки окон SnipTen на Windows 10, без рисованных макетов и приукрашивания.",
      s1Title: "Автоскрытие личных данных в один клик и полный редактор",
      s1Body: "Нажмите кнопку со щитом — SnipTen прогонит снимок через локальный OCR Windows 10, найдёт адреса почты, номера телефонов и банковских карт, закроет их пикселизацией или размытием и автоматически перезапишет автосохранённый файл в папке Screenshots, чтобы оригинал не оставался на диске. Каждый скрытый блок отменяется по Ctrl+Z. Перед отправкой всё равно стоит проверить снимок глазами.",
      hkBlur: "Размытие вручную",
      hkSteps: "Метки 1, 2, 3",
      hkPan: "Панорамирование",
      s2Title: "Красивый экспорт для постов, GitHub и презентаций",
      s2Body: "Кнопка оформления оборачивает готовый снимок в аккуратную рамку: выберите градиент или прозрачный фон, настройте отступы, скругление углов, мягкую тень и пропорции (Авто, 16:9, 4:3 или 1:1) с мгновенным плавным предпросмотром без задержек. Само содержимое скриншота остаётся чётким.",
      hkBeautify: "Открыть оформление",
      s3Title: "Линейка в пикселях, зум-лупа и быстрая разметка на экране",
      s3Body: "Измеряйте расстояния в пикселях (ширина, высота, диагональ и привязка по Shift) прямо поверх экрана или внутри редактора. При выделении области рядом с курсором сразу появляется пиксельная лупа с приближением на колёсико мыши и копированием HEX-цвета по клавише C. Режим быстрой разметки позволяет рисовать стрелки, текст и размытие сразу на экране до копирования.",
      hkRuler: "Линейка в редакторе",
      hkHex: "Копировать HEX или размер",
      hkLoupe: "Вкл/выкл лупу",
      s4Title: "Улучшенный офлайн-OCR, онлайн-перевод и чтение QR-кодов",
      s4Body: "Распознавание текста работает полностью офлайн через встроенный движок Windows 10: SnipTen увеличивает мелкие шрифты и инвертирует тёмные темы для чистого результата. Опциональный переводчик на 12 языков отправляет выбранный текст в интернет (Google Translate / MyMemory) — об этом прямо предупреждает окно OCR. QR-сканер считывает ссылки и Wi-Fi прямо с экрана.",
      hkOcr: "Распознать текст",
      hkTranslate: "Перевести",
      hkQr: "Считать QR-код",
      s5Title: "Любые горячие клавиши и преднастройка в установщике",
      s5Body: "Низкоуровневый перехват позволяет назначить любую клавишу и любую комбинацию — включая PrintScreen, Win+*, Alt+*, Backspace, Delete, F1–F24 и медиа-клавиши. Установщик SnipTenSetup.exe начинается с выбора языка (6 языков), позволяет сразу настроить тему, режим работы, клавиши, форматы и по желанию доустановить модуль записи видео (~32 МБ).",
      cmpHeading: "Честное сравнение с Ножницами Windows 11, Lightshot и Windows 10",
      cmpSub: "Без приукрашивания: показываем сильные стороны SnipTen и честные нюансы — например, запись видео в SnipTen вынесена в опциональный аддон (~32 МБ), чтобы базовое приложение оставалось ~7 МБ.",
      cmpColFeature: "Функция",
      cmpColWin11: "Ножницы Win 11",
      cmpColWin10: "Ножницы Win 10",
      cmpRowWin10: "Работает на Windows 10",
      cmpWin10Both: "Да (Win 10 и 11)",
      cmpOnlyWin11: "Нет (только Win 11)",
      cmpRowMarkup: "Быстрая разметка на экране + полный редактор",
      cmpBothModes: "Оба режима",
      cmpWin11Markup: "Редактор + базовая на экране",
      cmpLightshotOnlyInline: "Только на экране",
      cmpWinOnlyEditor: "Только редактор",
      cmpRowVideo: "Запись видео с экрана (MP4 / звук)",
      cmpSniptenVideo: "Да — аддон (MP4, GIF, WebM + звук)",
      cmpYesVideo: "Да (видео + звук)",
      cmpRowOcr: "Офлайн-OCR и встроенный переводчик",
      cmpOcrTranslate: "OCR + перевод (12 яз.)",
      cmpOnlyOcr: "Только OCR",
      cmpRowPii: "Размытие и автоскрытие личных данных",
      cmpSniptenPii: "Размытие + авто (почта, тел., карты)",
      cmpWin11Pii: "Авто (почта и тел., чёрный блок)",
      cmpRowQr: "Чтение QR-кодов с экрана",
      cmpSniptenQr: "Да (ссылки, текст, Wi-Fi)",
      cmpRowBeautify: "Красивый экспорт (градиент, отступы, тень)",
      cmpRowLoupeRuler: "Зум-лупа, HEX-пипетка и линейка в пикселях",
      cmpSniptenRuler: "Лупа + HEX + замер в px",
      cmpWin11Ruler: "Пипетка + линейка для линий",
      cmpWin10Ruler: "Линейка для линий",
      cmpRowPinSteps: "Метки 1-2-3, закрепление поверх окон и Drag & Drop",
      cmpRowHotkeys: "Любые горячие клавиши и повтор прошлой области",
      cmpSniptenHotkeys: "Любые клавиши + повтор",
      cmpWinFixedHotkeys: "Фиксированные (Win+Shift+S)",
      cmpLimited: "Ограниченно",
      cmpRowMultiFmt: "Форматы сохранения и мультиэкспорт",
      cmpSniptenFmt: "7 форматов, несколько сразу",
      cmpWinFmt: "PNG, JPEG, GIF (по одному)",
      cmpLightshotFmt: "PNG, JPEG, BMP",
      cmpRowRamOpen: "Память в фоне и открытый код",
      cmpSniptenRam: "~6 МБ • Открытый код",
      cmpWin11Ram: "~40–90 МБ • Закрытый",
      cmpLightshotRam: "~15–30 МБ • Закрытый",
      cmpWin10Ram: "По запросу • Закрытый",
      cmpSummary: "Коротко: Ножницы Windows 11 уже встроены в Win 11 вместе с видео, но недоступны на Windows 10 и тяжелее в фоне. SnipTen работает на Windows 10 и 11, весит ~7 МБ (~6 МБ в трее), даёт разметку как в Lightshot, автоскрытие, красивый экспорт и свои клавиши — а запись видео (MP4, GIF, WebM + звук) подключается в 1 клик опциональным аддоном (~32 МБ).",
      yes: "Да",
      no: "Нет",
      dlHeading: "Скачать SnipTen для Windows",
      dlSub: "Установщик открывается с выбора языка (6 языков) и позволяет сразу задать тему, клавиши, режим работы и форматы сохранения ещё до первого запуска. Есть версия без установки .NET (Standalone). Права администратора не требуются.",
      dlInstallerLabel: "Установщик (всё включено, без .NET)",
      dlStandaloneLabel: "Компактный установщик",
      dlPortableLabel: "Портативный .exe (без .NET)",
      dlReqLabel: "Требования:",
      dlReqText: "Windows 10 (1903+) или Windows 11 (x64). Полная и портативная версии не требуют",
      dlReqStandalone: "а компактный установщик (~7 МБ) сам установит его при необходимости.",
      stepsTitle: "Установка и первый снимок",
      step1Title: "Откройте SnipTenSetup.exe и выберите язык",
      step1Desc: "6 языков интерфейса сразу на первом шаге. Установка в папку пользователя без прав администратора.",
      step2Title: "Настройте параметры перед запуском",
      step2Desc: "Выберите режим после выделения, любые горячие клавиши, тему и форматы сохранения.",
      step3Title: "Нажмите PrintScreen",
      step3Desc: "Сделайте снимок — дальше SnipTen тихо работает в трее и проверяет обновления через GitHub Releases.",
      allReleases: "Все файлы и список изменений на GitHub",
      footRepo: "Репозиторий GitHub",
      footReleases: "Релизы и изменения",
      footIssues: "Сообщить об ошибке",
      versionPrefix: "Версия",
      versionSuffix: "для Windows 10 и 11 (x64)",
      releasedOn: "Последний релиз:",
      unitMb: "МБ"
    },
    en: {
      pageTitle: "SnipTen — Fast screenshots, markup, OCR & QR reader for Windows 10",
      skipToContent: "Skip to content",
      navFeatures: "Features",
      navCompare: "Compare",
      navDownload: "Download",
      headerDownload: "Download",
      heroTitle: "Windows 10 screenshots without the bloat",
      heroLead: "SnipTen triggers on PrintScreen, sits around 6 MB in the system tray, and combines on-screen markup, one-click OCR privacy redaction, beautify export, a pixel ruler, wheel-zoomable loupe, OCR translation, a QR reader, and an optional video recording addon (MP4, GIF, WebM + audio).",
      ctaInstaller: "Download SnipTen (no .NET)",
      ctaPortable: "Portable .exe (no .NET)",
      heroMetaReq: "Free, open source on GitHub, 6 UI languages, no admin rights required.",
      tabEditor: "Editor & PII",
      tabBeautify: "Beautify",
      tabRuler: "Ruler",
      tabOcr: "OCR & Translate",
      tabQr: "QR Code",
      capEditor: "Real SnipTen editor screenshot: one click detected and pixelated email, phone number, and card number via OCR.",
      capBeautify: "Real Beautify Export window: gradient backdrop, adjustable padding, rounded corners, and soft shadow.",
      capRuler: "Real SnipTen pixel ruler measuring exact width, height, and diagonal distance in pixels.",
      capOcr: "Real OCR window recognizing dark-theme text with built-in 12-language translation.",
      capQr: "Real QR Code Reader decoding a link directly from a captured screen region.",
      clickToZoom: "Click image to inspect full size",
      metricRam: "RAM while minimized to the system tray",
      metricModes: "capture modes: region, window, full screen, freeform, ruler, video",
      metricFormats: "export formats: PNG, JPEG, PDF, ICO, TIFF, BMP, GIF",
      metricLangs: "UI languages and 12 built-in translation languages in OCR",
      showHeading: "How SnipTen actually looks and works",
      showSub: "Every image below is a real capture of SnipTen running on Windows 10—no fake mockups.",
      s1Title: "One-click personal data redaction and a full editor",
      s1Body: "Click the shield button to run local Windows 10 OCR and automatically blur or pixelate emails, phone numbers, and card numbers—SnipTen also overwrites the auto-saved file in Screenshots so unredacted originals don't remain on disk. Every box is undoable with Ctrl+Z. Always review by eye before sharing.",
      hkBlur: "Manual blur",
      hkSteps: "Step badges 1, 2, 3",
      hkPan: "Pan canvas",
      s2Title: "Beautify export for posts, GitHub, and slides",
      s2Body: "Wrap any screenshot in a clean presentation frame: choose a gradient or transparent background, dial in padding, corner radius, shadow, and aspect ratio (Auto, 16:9, 4:3, 1:1) with instant, lag-free live preview. Your screenshot stays razor-sharp inside the frame.",
      hkBeautify: "Open beautify export",
      s3Title: "Pixel ruler, wheel-zoomable loupe, and on-screen markup",
      s3Body: "Measure distances in exact pixels (width, height, diagonal, Shift-snap) right over your screen or inside the editor. During region selection, the pixel loupe appears immediately at the cursor with scroll-wheel zoom and C to copy the HEX color.",
      hkRuler: "Editor ruler",
      hkHex: "Copy HEX or size",
      hkLoupe: "Toggle loupe",
      s4Title: "Enhanced offline OCR, optional online translation & QR reader",
      s4Body: "Text recognition runs 100% offline via Windows 10's local OCR engine with dark-theme enhancement. The optional 12-language translator sends recognized text online (Google Translate / MyMemory), disclosed right inside the OCR window. The built-in QR reader decodes screen links and Wi-Fi credentials.",
      hkOcr: "Recognize text",
      hkTranslate: "Translate",
      hkQr: "Read QR code",
      s5Title: "Any custom hotkey and installer pre-configuration",
      s5Body: "Low-level key capture lets you bind any key or combination—including PrintScreen, Win+*, Alt+*, Backspace, Delete, F1–F24, and media keys. SnipTenSetup.exe starts with language selection (6 languages) and lets you configure theme, behavior, hotkeys, formats, and optionally install the ~32 MB video addon upfront.",
      cmpHeading: "Honest comparison with Windows 11 Snipping Tool, Lightshot & Win 10",
      cmpSub: "No spin: showing both SnipTen's strengths and practical trade-offs—like keeping video recording as an optional ~32 MB addon so the base app stays ~7 MB.",
      cmpColFeature: "Feature",
      cmpColWin11: "Win 11 Snipping",
      cmpColWin10: "Win 10 Snipping",
      cmpRowWin10: "Runs on Windows 10",
      cmpWin10Both: "Yes (Win 10 & 11)",
      cmpOnlyWin11: "No (Win 11 only)",
      cmpRowMarkup: "On-screen quick markup + full editor",
      cmpBothModes: "Both modes",
      cmpWin11Markup: "Editor + basic on-screen",
      cmpLightshotOnlyInline: "On-screen only",
      cmpWinOnlyEditor: "Editor only",
      cmpRowVideo: "Screen video recording (MP4 / audio)",
      cmpSniptenVideo: "Yes — addon (MP4, GIF, WebM + audio)",
      cmpYesVideo: "Yes (video + audio)",
      cmpRowOcr: "Offline OCR & built-in translator",
      cmpOcrTranslate: "OCR + translate (12 langs)",
      cmpOnlyOcr: "OCR only",
      cmpRowPii: "Blur & auto-redaction of sensitive data",
      cmpSniptenPii: "Blur + auto (email, phone, cards)",
      cmpWin11Pii: "Auto (email & phone, black bar)",
      cmpRowQr: "Screen QR code reader",
      cmpSniptenQr: "Yes (links, text, Wi-Fi)",
      cmpRowBeautify: "Beautify export (gradient, padding, shadow)",
      cmpRowLoupeRuler: "Zoom loupe, HEX picker & pixel ruler",
      cmpSniptenRuler: "Loupe + HEX + px ruler",
      cmpWin11Ruler: "Eyedropper + drawing ruler",
      cmpWin10Ruler: "Drawing ruler",
      cmpRowPinSteps: "Step badges 1-2-3, pin on top & Drag & Drop",
      cmpRowHotkeys: "Any custom hotkeys & repeat last region",
      cmpSniptenHotkeys: "Any keys + repeat",
      cmpWinFixedHotkeys: "Fixed (Win+Shift+S)",
      cmpLimited: "Limited",
      cmpRowMultiFmt: "Save formats & multi-format export",
      cmpSniptenFmt: "7 formats, multiple at once",
      cmpWinFmt: "PNG, JPEG, GIF (one at a time)",
      cmpLightshotFmt: "PNG, JPEG, BMP",
      cmpRowRamOpen: "Background RAM & source code",
      cmpSniptenRam: "~6 MB • Open source",
      cmpWin11Ram: "~40–90 MB • Closed",
      cmpLightshotRam: "~15–30 MB • Closed",
      cmpWin10Ram: "On demand • Closed",
      cmpSummary: "Bottom line: Windows 11 Snipping Tool ships built-in with video on Windows 11, but isn't available on Windows 10 and uses more RAM. SnipTen runs on Windows 10 and 11 at ~7 MB (~6 MB in tray) with Lightshot-style markup, privacy blur, beautify export, any custom hotkeys—plus optional 1-click MP4/GIF/WebM + audio recording via a ~32 MB addon.",
      yes: "Yes",
      no: "No",
      dlHeading: "Download SnipTen for Windows",
      dlSub: "The installer starts with a 6-language picker and lets you pre-configure theme, custom hotkeys, capture behavior, and export formats upfront. A Standalone build requiring no .NET runtime is also available. Installs per-user with no UAC prompt.",
      dlInstallerLabel: "Installer (all-in-one, no .NET)",
      dlStandaloneLabel: "Compact installer",
      dlPortableLabel: "Portable .exe (no .NET)",
      dlReqLabel: "Requirements:",
      dlReqText: "Windows 10 (1903+) or Windows 11 (x64). Standalone & portable builds don't need",
      dlReqStandalone: "and the compact ~7 MB installer installs it automatically if missing.",
      stepsTitle: "Install and capture",
      step1Title: "Open SnipTenSetup.exe and choose language",
      step1Desc: "6 UI languages right on the first screen. Installs cleanly per-user without admin rights.",
      step2Title: "Pre-configure settings before launch",
      step2Desc: "Pick post-capture behavior, any custom hotkeys, theme, and file formats.",
      step3Title: "Press PrintScreen",
      step3Desc: "Take your first capture—SnipTen stays quietly in the tray and checks GitHub Releases for updates.",
      allReleases: "All release files & changelog on GitHub",
      footRepo: "GitHub Repository",
      footReleases: "Releases & Changelog",
      footIssues: "Report an Issue",
      versionPrefix: "Version",
      versionSuffix: "for Windows 10 & 11 (x64)",
      releasedOn: "Latest release:",
      unitMb: "MB"
    },
    uk: {
      pageTitle: "SnipTen — Швидкі скриншоти, розмітка, OCR та QR-сканер для Windows 10",
      skipToContent: "Перейти до вмісту",
      navFeatures: "Можливості",
      navCompare: "Порівняння",
      navDownload: "Завантажити",
      headerDownload: "Завантажити",
      heroTitle: "Скриншоти на Windows 10 без зайвого навантаження",
      heroLead: "SnipTen запускається по PrintScreen, займає близько 6 МБ у системному треї та поєднує швидку розмітку на екрані, автоприховування особистих даних, гарний експорт, лінійку в пікселях, зум-лупу, OCR з перекладом, читання QR-кодів та опціональний аддон запису відео (MP4, GIF, WebM + звук).",
      ctaInstaller: "Завантажити SnipTen (без .NET)",
      ctaPortable: "Портативний .exe (без .NET)",
      heroMetaReq: "Безкоштовно, відкритий код на GitHub, 6 мов інтерфейсу, встановлення без прав адміністратора.",
      tabEditor: "Редактор і PII",
      tabBeautify: "Гарний експорт",
      tabRuler: "Лінійка",
      tabOcr: "OCR і переклад",
      tabQr: "QR-код",
      capEditor: "Реальний скриншот редактора SnipTen: одна кнопка знайшла через OCR і приховала пошту, телефон і номер картки.",
      capBeautify: "Реальне вікно «Гарний експорт»: градієнтний фон, відступи, заокруглення кутів і м'яка тінь.",
      capRuler: "Реальна лінійка SnipTen: вимірює ширину, висоту й діагональ у точних пікселях.",
      capOcr: "Реальне вікно OCR: розпізнавання тексту на темній темі та переклад 12 мовами.",
      capQr: "Реальне вікно QR-сканера: зчитує QR-код зі знімка та одразу відкриває посилання.",
      clickToZoom: "Натисніть на знімок для збільшення",
      metricRam: "ОЗП у фоні під час згортання в системний трей",
      metricModes: "режимів захоплення: область, вікно, екран, ласо, лінійка, відео",
      metricFormats: "форматів експорту: PNG, JPEG, PDF, ICO, TIFF, BMP, GIF",
      metricLangs: "мов інтерфейсу та 12 мов перекладу у вікні OCR",
      showHeading: "Як SnipTen виглядає і працює насправді",
      showSub: "Усі зображення нижче — справжні знімки вікон SnipTen на Windows 10, без намальованих макетів.",
      s1Title: "Автоприховування особистих даних в один клік і повний редактор",
      s1Body: "Натисніть кнопку зі щитом — SnipTen перевірить знімок через локальний OCR Windows 10, знайде пошту, телефони та номери карток і приховає їх пікселізацією або розмиттям. Кожен блок можна скасувати через Ctrl+Z. Перед надсиланням варто перевірити знімок очима.",
      hkBlur: "Розмиття вручну",
      hkSteps: "Мітки 1, 2, 3",
      hkPan: "Переміщення",
      s2Title: "Гарний експорт для постів, GitHub і презентацій",
      s2Body: "Оформлення додає до скриншота градієнтний або прозорий фон, відступи, заокруглення кутів, м'яку тінь і пропорції (Авто, 16:9, 4:3, 1:1) з миттєвим плавним передпереглядом без затримок.",
      hkBeautify: "Відкрити оформлення",
      s3Title: "Лінійка в пікселях, зум-лупа і швидка розмітка на екрані",
      s3Body: "Вимірюйте відстані в пікселях (ширина, висота, діагональ і прив'язка по Shift) просто поверх екрана або в редакторі. Під час виділення біля курсора одразу з'являється піксельна лупа із зумом на коліщатко та копіюванням HEX по C.",
      hkRuler: "Лінійка в редакторі",
      hkHex: "Копіювати HEX або розмір",
      hkLoupe: "Увімк/вимк лупу",
      s4Title: "Покращений OCR з перекладом і читання QR-кодів",
      s4Body: "Розпізнавання тексту працює повністю офлайн через вбудований рушій Windows 10 із покращенням темних тем. Опціональний переклад на 12 мов надсилає текст в інтернет (Google Translate / MyMemory) — про це попереджає вікно OCR. Окремий QR-сканер зчитує посилання та Wi-Fi.",
      hkOcr: "Розпізнати текст",
      hkTranslate: "Перекласти",
      hkQr: "Зчитати QR-код",
      s5Title: "Будь-які гарячі клавіші та налаштування в інсталяторі",
      s5Body: "Низькорівневий перехоплювач дозволяє призначити будь-яку клавішу та комбінацію — PrintScreen, Win+*, Alt+*, Backspace, Delete, F1–F24 та медіа-клавіші. Інсталятор відкривається вибором мови (6 мов), налаштовує програму ще до запуску й дозволяє за бажанням додати модуль запису відео (~32 МБ).",
      cmpHeading: "Чесне порівняння з Ножицями Windows 11, Lightshot і Windows 10",
      cmpSub: "Без прикрас: показуємо переваги SnipTen та чесні нюанси — запис відео винесено в опціональний аддон (~32 МБ), щоб базовий додаток залишався ~7 МБ.",
      cmpColFeature: "Функція",
      cmpColWin11: "Ножиці Win 11",
      cmpColWin10: "Ножиці Win 10",
      cmpRowWin10: "Працює на Windows 10",
      cmpWin10Both: "Так (Win 10 і 11)",
      cmpOnlyWin11: "Ні (лише Win 11)",
      cmpRowMarkup: "Швидка розмітка на екрані + повний редактор",
      cmpBothModes: "Обидва режими",
      cmpWin11Markup: "Редактор + базова на екрані",
      cmpLightshotOnlyInline: "Лише на екрані",
      cmpWinOnlyEditor: "Лише редактор",
      cmpRowVideo: "Запис відео з екрана (MP4 / звук)",
      cmpSniptenVideo: "Так — аддон (MP4, GIF, WebM + звук)",
      cmpYesVideo: "Так (відео + звук)",
      cmpRowOcr: "Офлайн-OCR і вбудований перекладач",
      cmpOcrTranslate: "OCR + переклад (12 мов)",
      cmpOnlyOcr: "Лише OCR",
      cmpRowPii: "Розмиття й автоприховування особистих даних",
      cmpSniptenPii: "Розмиття + авто (пошта, тел., картки)",
      cmpWin11Pii: "Авто (пошта й тел., чорний блок)",
      cmpRowQr: "Читання QR-кодів з екрана",
      cmpSniptenQr: "Так (посилання, текст, Wi-Fi)",
      cmpRowBeautify: "Гарний експорт (градієнт, відступи, тінь)",
      cmpRowLoupeRuler: "Зум-лупа, HEX-піпетка й лінійка в пікселях",
      cmpSniptenRuler: "Лупа + HEX + вимір у px",
      cmpWin11Ruler: "Піпетка + лінійка для ліній",
      cmpWin10Ruler: "Лінійка для ліній",
      cmpRowPinSteps: "Мітки 1-2-3, закріплення поверх вікон і Drag & Drop",
      cmpRowHotkeys: "Будь-які гарячі клавіші й повтор області",
      cmpSniptenHotkeys: "Будь-які клавіші + повтор",
      cmpWinFixedHotkeys: "Фіксовані (Win+Shift+S)",
      cmpLimited: "Обмежено",
      cmpRowMultiFmt: "Формати збереження та мультиекспорт",
      cmpSniptenFmt: "7 форматів, кілька одразу",
      cmpWinFmt: "PNG, JPEG, GIF (по одному)",
      cmpLightshotFmt: "PNG, JPEG, BMP",
      cmpRowRamOpen: "Пам'ять у фоні та відкритий код",
      cmpSniptenRam: "~6 МБ • Відкритий код",
      cmpWin11Ram: "~40–90 МБ • Закритий",
      cmpLightshotRam: "~15–30 МБ • Закритий",
      cmpWin10Ram: "За запитом • Закритий",
      cmpSummary: "Коротко: Ножиці Windows 11 вбудовані в Win 11, але недоступні на Windows 10. SnipTen працює на Windows 10 і 11, важить ~7 МБ (~6 МБ у треї), дає розмітку як у Lightshot, розмиття, гарний експорт, власні клавіші й опціональний аддон запису відео (MP4, GIF, WebM + звук, ~32 МБ).",
      yes: "Так",
      no: "Ні",
      dlHeading: "Завантажити SnipTen для Windows",
      dlSub: "Інсталятор починається з вибору мови (6 мов) і дозволяє одразу задати тему, клавіші, режим роботи та формати збереження. Права адміністратора не потрібні.",
      dlInstallerLabel: "Інсталятор (все включено, без .NET)",
      dlStandaloneLabel: "Компактний інсталятор",
      dlPortableLabel: "Портативний .exe (без .NET)",
      dlReqLabel: "Вимоги:",
      dlReqText: "Windows 10 (1903+) або Windows 11 (x64). Повна й портативна версії не потребують",
      dlReqStandalone: "а компактний інсталятор (~7 МБ) сам встановить його за потреби.",
      stepsTitle: "Встановлення та перший знімок",
      step1Title: "Відкрийте SnipTenSetup.exe і виберіть мову",
      step1Desc: "6 мов інтерфейсу одразу на першому кроці. Встановлення у папку користувача без прав адміністратора.",
      step2Title: "Налаштуйте параметри перед запуском",
      step2Desc: "Виберіть режим після виділення, будь-які гарячі клавіші, тему та формати файлів.",
      step3Title: "Натисніть PrintScreen",
      step3Desc: "Зробіть знімок — далі SnipTen тихо працює в треї та перевіряє оновлення через GitHub Releases.",
      allReleases: "Усі файли та список змін на GitHub",
      footRepo: "Репозиторій GitHub",
      footReleases: "Релізи та зміни",
      footIssues: "Повідомити про помилку",
      versionPrefix: "Версія",
      versionSuffix: "для Windows 10 і 11 (x64)",
      releasedOn: "Останній реліз:",
      unitMb: "МБ"
    },
    de: {
      pageTitle: "SnipTen — Schnelle Screenshots, Markup, OCR & QR-Scanner für Windows 10",
      skipToContent: "Zum Inhalt springen",
      navFeatures: "Funktionen",
      navCompare: "Vergleich",
      navDownload: "Download",
      headerDownload: "Download",
      heroTitle: "Windows 10 Screenshots ohne Ballast",
      heroLead: "SnipTen startet per PrintScreen, braucht ca. 6 MB im Infobereich und vereint Direkt-Markup, automatische OCR-Schwärzung, Beautify-Export, Pixellineal, Zoom-Lupe, OCR-Übersetzung, QR-Scanner und ein optionales Video-Add-on (MP4, GIF, WebM + Ton).",
      ctaInstaller: "SnipTen laden (ohne .NET)",
      ctaPortable: "Portable .exe (ohne .NET)",
      heroMetaReq: "Kostenlos, Open Source auf GitHub, 6 Sprachen, Installation ohne Admin-Rechte.",
      tabEditor: "Editor & PII",
      tabBeautify: "Beautify-Export",
      tabRuler: "Lineal",
      tabOcr: "OCR & Übersetzen",
      tabQr: "QR-Code",
      capEditor: "Echter SnipTen-Screenshot: Ein Klick erkennt und verpixelt E-Mail, Telefonnummer und Kartennummer per OCR.",
      capBeautify: "Echtes Beautify-Fenster: Verlaufshintergrund, Innenabstand, abgerundete Ecken und weicher Schatten.",
      capRuler: "Echtes SnipTen-Pixellineal: misst Breite, Höhe und Diagonale pixelgenau.",
      capOcr: "Echtes OCR-Fenster: erkennt Text auf dunklen Oberflächen und übersetzt in 12 Sprachen.",
      capQr: "Echter QR-Scanner: liest QR-Codes direkt vom Bildschirm und öffnet Links sofort.",
      clickToZoom: "Zum Vergrößern klicken",
      metricRam: "RAM im Hintergrund im Infobereich",
      metricModes: "Aufnahmemodi: Bereich, Fenster, Vollbild, Freihand, Lineal, Video",
      metricFormats: "Exportformate: PNG, JPEG, PDF, ICO, TIFF, BMP, GIF",
      metricLangs: "UI-Sprachen und 12 Übersetzungssprachen im OCR-Fenster",
      showHeading: "Wie SnipTen wirklich aussieht und arbeitet",
      showSub: "Alle Bilder unten sind echte Aufnahmen von SnipTen unter Windows 10 – keine Mockups.",
      s1Title: "Ein-Klick-Datenschutz und vollständiger Editor",
      s1Body: "Ein Klick auf das Schild startet die lokale Windows-10-OCR und verpixelt oder verwischt automatisch E-Mail-Adressen, Telefon- und Kartennummern. Jeder Bereich bleibt mit Strg+Z rückgängig machbar. Vor dem Teilen dennoch kurz prüfen.",
      hkBlur: "Manuell verwischen",
      hkSteps: "Schritte 1, 2, 3",
      hkPan: "Ansicht verschieben",
      s2Title: "Beautify-Export für Beiträge, GitHub und Folien",
      s2Body: "Rahme jeden Screenshot mit Verlauf oder Transparenz, Abstand, Eckenradius, Schatten und Seitenverhältnis (Auto, 16:9, 4:3, 1:1) – mit flüssiger Echtzeit-Vorschau ohne Ruckeln.",
      hkBeautify: "Beautify öffnen",
      s3Title: "Pixellineal, Zoom-Lupe und Direkt-Markup am Bildschirm",
      s3Body: "Miss Abstände pixelgenau über dem Bildschirm oder im Editor. Bei der Auswahl erscheint sofort die Pixellupe mit Mausrad-Zoom und HEX-Farbkopie per Taste C.",
      hkRuler: "Lineal im Editor",
      hkHex: "HEX / Maß kopieren",
      hkLoupe: "Lupe umschalten",
      s4Title: "Verbesserte Offline-OCR mit Übersetzer & QR-Scanner",
      s4Body: "OCR läuft komplett offline über Windows 10 (mit Dunkelmodus-Optimierung). Die optionale Übersetzung in 12 Sprachen sendet Text ins Internet (Google Translate / MyMemory) – ein Hinweis erscheint direkt im OCR-Fenster. Der QR-Scanner liest Links und WLAN-Daten.",
      hkOcr: "Text erkennen",
      hkTranslate: "Übersetzen",
      hkQr: "QR-Code lesen",
      s5Title: "Freie Tastenkürzel und Einrichtung im Installer",
      s5Body: "Dank Low-Level-Hook lässt sich jede Taste und Kombination belegen – inkl. PrintScreen, Win+*, Alt+*, Backspace, Entf, F1–F24. SnipTenSetup.exe startet mit der Sprachauswahl (6 Sprachen), richtet alles vorab ein und bietet optional das ~32-MB-Video-Add-on.",
      cmpHeading: "Ehrlicher Vergleich: Windows 11 Snipping Tool, Lightshot & Win 10",
      cmpSub: "Ohne Schönfärberei: alle Stärken von SnipTen und ehrliche Details – Videoaufnahme ist ein optionales ~32-MB-Add-on, damit die Basis-App bei ~7 MB bleibt.",
      cmpColFeature: "Funktion",
      cmpColWin11: "Snipping Win 11",
      cmpColWin10: "Snipping Win 10",
      cmpRowWin10: "Läuft unter Windows 10",
      cmpWin10Both: "Ja (Win 10 & 11)",
      cmpOnlyWin11: "Nein (nur Win 11)",
      cmpRowMarkup: "Direkt-Markup am Bildschirm + voller Editor",
      cmpBothModes: "Beide Modi",
      cmpWin11Markup: "Editor + Basis-Markup",
      cmpLightshotOnlyInline: "Nur am Bildschirm",
      cmpWinOnlyEditor: "Nur Editor",
      cmpRowVideo: "Bildschirm-Videoaufnahme (MP4 / Ton)",
      cmpSniptenVideo: "Ja — Add-on (MP4, GIF, WebM + Ton)",
      cmpYesVideo: "Ja (Video + Ton)",
      cmpRowOcr: "Offline-OCR & integrierter Übersetzer",
      cmpOcrTranslate: "OCR + Übersetzer (12 Spr.)",
      cmpOnlyOcr: "Nur OCR",
      cmpRowPii: "Weichzeichner & Auto-Schwärzung sensibler Daten",
      cmpSniptenPii: "Blur + Auto (Mail, Tel., Karten)",
      cmpWin11Pii: "Auto (Mail & Tel., schwarzer Balken)",
      cmpRowQr: "QR-Codes vom Bildschirm lesen",
      cmpSniptenQr: "Ja (Links, Text, WLAN)",
      cmpRowBeautify: "Beautify-Export (Verlauf, Abstand, Schatten)",
      cmpRowLoupeRuler: "Zoom-Lupe, HEX-Pipette & Pixellineal",
      cmpSniptenRuler: "Lupe + HEX + px-Messung",
      cmpWin11Ruler: "Pipette + Zeichenlineal",
      cmpWin10Ruler: "Zeichenlineal",
      cmpRowPinSteps: "Nummern 1-2-3, Anpinnen & Drag & Drop",
      cmpRowHotkeys: "Beliebige Tastenkürzel & letzten Bereich wiederholen",
      cmpSniptenHotkeys: "Alle Tasten + Wiederholen",
      cmpWinFixedHotkeys: "Fest (Win+Shift+S)",
      cmpLimited: "Eingeschränkt",
      cmpRowMultiFmt: "Speicherformate & Multi-Export",
      cmpSniptenFmt: "7 Formate, mehrere zugleich",
      cmpWinFmt: "PNG, JPEG, GIF (einzeln)",
      cmpLightshotFmt: "PNG, JPEG, BMP",
      cmpRowRamOpen: "Hintergrund-RAM & Quellcode",
      cmpSniptenRam: "~6 MB • Open Source",
      cmpWin11Ram: "~40–90 MB • Geschlossen",
      cmpLightshotRam: "~15–30 MB • Geschlossen",
      cmpWin10Ram: "Bei Bedarf • Geschlossen",
      cmpSummary: "Kurz gesagt: Das Windows 11 Snipping Tool ist unter Win 11 vorinstalliert, fehlt aber unter Windows 10. SnipTen läuft auf Windows 10 & 11 mit ~7 MB (~6 MB RAM), Lightshot-Markup, Weichzeichner, Beautify-Export, freien Kürzeln und optionalem Video-Add-on (MP4, GIF, WebM + Ton, ~32 MB).",
      yes: "Ja",
      no: "Nein",
      dlHeading: "SnipTen für Windows herunterladen",
      dlSub: "Der Installer startet mit der Sprachauswahl (6 Sprachen) und konfiguriert Design, Tastenkürzel, Modus und Dateiformate vor dem ersten Start. Keine Admin-Rechte nötig.",
      dlInstallerLabel: "Installer (All-in-One, ohne .NET)",
      dlStandaloneLabel: "Kompakt-Installer",
      dlPortableLabel: "Portable .exe (ohne .NET)",
      dlReqLabel: "Systemanforderungen:",
      dlReqText: "Windows 10 (1903+) oder Windows 11 (x64). Standalone & Portable brauchen kein",
      dlReqStandalone: "und der ~7-MB-Installer lädt es bei Bedarf automatisch.",
      stepsTitle: "Installation & erster Screenshot",
      step1Title: "SnipTenSetup.exe starten & Sprache wählen",
      step1Desc: "6 Sprachen direkt im ersten Schritt. Installation im Benutzerordner ohne Admin-Rechte.",
      step2Title: "Optionen vor dem Start festlegen",
      step2Desc: "Verhalten nach der Auswahl, beliebige Tastenkürzel, Design und Formate wählen.",
      step3Title: "PrintScreen drücken",
      step3Desc: "Ersten Screenshot aufnehmen – SnipTen bleibt leise im Tray und prüft GitHub-Updates.",
      allReleases: "Alle Dateien & Änderungsprotokoll auf GitHub",
      footRepo: "GitHub-Repository",
      footReleases: "Releases & Changelog",
      footIssues: "Fehler melden",
      versionPrefix: "Version",
      versionSuffix: "für Windows 10 & 11 (x64)",
      releasedOn: "Aktuelles Release:",
      unitMb: "MB"
    },
    es: {
      pageTitle: "SnipTen — Capturas rápidas, anotación, OCR y lector QR para Windows 10",
      skipToContent: "Ir al contenido",
      navFeatures: "Funciones",
      navCompare: "Comparativa",
      navDownload: "Descargar",
      headerDownload: "Descargar",
      heroTitle: "Capturas en Windows 10 sin peso extra",
      heroLead: "SnipTen se abre con PrintScreen, ocupa unos 6 MB en la bandeja y reúne anotación en pantalla, ocultación automática por OCR, exportación estilizada, regla en píxeles, lupa con zoom, OCR con traductor, lector QR y complemento opcional de vídeo (MP4, GIF, WebM + audio).",
      ctaInstaller: "Descargar SnipTen (sin .NET)",
      ctaPortable: ".exe portátil (sin .NET)",
      heroMetaReq: "Gratis, código abierto en GitHub, 6 idiomas, instalación sin permisos de administrador.",
      tabEditor: "Editor y PII",
      tabBeautify: "Exportar bonito",
      tabRuler: "Regla",
      tabOcr: "OCR y traductor",
      tabQr: "Código QR",
      capEditor: "Captura real del editor SnipTen: un clic detectó y pixeló correo, teléfono y número de tarjeta mediante OCR.",
      capBeautify: "Ventana real de exportación estilizada: fondo degradado, margen, esquinas redondeadas y sombra suave.",
      capRuler: "Regla real de SnipTen: mide ancho, alto y diagonal en píxeles exactos.",
      capOcr: "Ventana real de OCR: reconocimiento en temas oscuros y traducción a 12 idiomas.",
      capQr: "Lector QR real: decodifica códigos QR desde la pantalla y abre enlaces al instante.",
      clickToZoom: "Haz clic para ampliar",
      metricRam: "RAM en segundo plano en la bandeja del sistema",
      metricModes: "modos de captura: región, ventana, pantalla, libre, regla, vídeo",
      metricFormats: "formatos de exportación: PNG, JPEG, PDF, ICO, TIFF, BMP, GIF",
      metricLangs: "idiomas de interfaz y 12 idiomas de traducción en OCR",
      showHeading: "Cómo se ve y funciona SnipTen en realidad",
      showSub: "Todas las imágenes son capturas reales de SnipTen en Windows 10, sin maquetas falsas.",
      s1Title: "Ocultación de datos personales en un clic y editor completo",
      s1Body: "Pulsa el escudo para ejecutar el OCR local de Windows 10 y difuminar o pixelar correos, teléfonos y tarjetas automáticamente. Cada bloque se puede deshacer con Ctrl+Z. Revisa siempre antes de compartir.",
      hkBlur: "Desenfoque manual",
      hkSteps: "Pasos 1, 2, 3",
      hkPan: "Desplazar lienzo",
      s2Title: "Exportación estilizada para publicaciones, GitHub y presentaciones",
      s2Body: "Envuelve cualquier captura con degradado o fondo transparente, margen, esquinas redondeadas, sombra y proporción (Auto, 16:9, 4:3, 1:1) con vista previa instantánea y fluida sin lag.",
      hkBeautify: "Abrir exportación",
      s3Title: "Regla en píxeles, lupa con zoom y anotación en pantalla",
      s3Body: "Mide distancias exactas en píxeles sobre la pantalla o en el editor. Al seleccionar, aparece al instante la lupa con zoom por rueda del ratón y copia de color HEX con la tecla C.",
      hkRuler: "Regla en editor",
      hkHex: "Copiar HEX o tamaño",
      hkLoupe: "Mostrar/ocultar lupa",
      s4Title: "OCR sin conexión mejorado con traductor y lector QR",
      s4Body: "El OCR funciona 100 % sin conexión mediante Windows 10 con mejora de temas oscuros. La traducción opcional a 12 idiomas envía el texto por internet (Google Translate / MyMemory), con aviso claro en la ventana OCR. El lector QR extrae enlaces y Wi-Fi.",
      hkOcr: "Reconocer texto",
      hkTranslate: "Traducir",
      hkQr: "Leer QR",
      s5Title: "Cualquier atajo de teclado y preconfiguración en el instalador",
      s5Body: "La captura de bajo nivel permite asignar cualquier tecla o combinación — PrintScreen, Win+*, Alt+*, Backspace, Supr, F1–F24. El instalador empieza eligiendo idioma (6 idiomas), configura todo de antemano y ofrece el complemento opcional de vídeo (~32 MB).",
      cmpHeading: "Comparativa honesta: Recortes de Windows 11, Lightshot y Win 10",
      cmpSub: "Sin exageraciones: ventajas de SnipTen y detalles reales — la grabación de vídeo es un complemento opcional de ~32 MB para mantener la app base en ~7 MB.",
      cmpColFeature: "Función",
      cmpColWin11: "Recortes Win 11",
      cmpColWin10: "Recortes Win 10",
      cmpRowWin10: "Funciona en Windows 10",
      cmpWin10Both: "Sí (Win 10 y 11)",
      cmpOnlyWin11: "No (solo Win 11)",
      cmpRowMarkup: "Anotación rápida en pantalla + editor completo",
      cmpBothModes: "Ambos modos",
      cmpWin11Markup: "Editor + anotación básica",
      cmpLightshotOnlyInline: "Solo en pantalla",
      cmpWinOnlyEditor: "Solo editor",
      cmpRowVideo: "Grabación de vídeo de pantalla (MP4 / audio)",
      cmpSniptenVideo: "Sí — complemento (MP4, GIF, WebM + audio)",
      cmpYesVideo: "Sí (vídeo + audio)",
      cmpRowOcr: "OCR sin conexión y traductor integrado",
      cmpOcrTranslate: "OCR + traductor (12 id.)",
      cmpOnlyOcr: "Solo OCR",
      cmpRowPii: "Desenfoque y ocultación automática de datos",
      cmpSniptenPii: "Desenfoque + auto (correo, tel., tarjetas)",
      cmpWin11Pii: "Auto (correo y tel., barra negra)",
      cmpRowQr: "Lector de códigos QR en pantalla",
      cmpSniptenQr: "Sí (enlaces, texto, Wi-Fi)",
      cmpRowBeautify: "Exportación estilizada (degradado, margen, sombra)",
      cmpRowLoupeRuler: "Lupa con zoom, cuentagotas HEX y regla en px",
      cmpSniptenRuler: "Lupa + HEX + medida en px",
      cmpWin11Ruler: "Cuentagotas + regla de dibujo",
      cmpWin10Ruler: "Regla de dibujo",
      cmpRowPinSteps: "Pasos 1-2-3, fijar encima y arrastrar a apps",
      cmpRowHotkeys: "Cualquier atajo y repetir última región",
      cmpSniptenHotkeys: "Cualquier tecla + repetir",
      cmpWinFixedHotkeys: "Fijos (Win+Shift+S)",
      cmpLimited: "Limitado",
      cmpRowMultiFmt: "Formatos de guardado y multiexportación",
      cmpSniptenFmt: "7 formatos, varios a la vez",
      cmpWinFmt: "PNG, JPEG, GIF (uno a la vez)",
      cmpLightshotFmt: "PNG, JPEG, BMP",
      cmpRowRamOpen: "RAM en segundo plano y código abierto",
      cmpSniptenRam: "~6 MB • Código abierto",
      cmpWin11Ram: "~40–90 MB • Cerrado",
      cmpLightshotRam: "~15–30 MB • Cerrado",
      cmpWin10Ram: "Bajo demanda • Cerrado",
      cmpSummary: "En resumen: Recortes de Windows 11 viene preinstalado en Win 11, pero no existe en Windows 10. SnipTen funciona en Windows 10 y 11 con ~7 MB (~6 MB RAM), anotación estilo Lightshot, desenfoque, exportación estilizada, atajos libres y complemento opcional de vídeo (MP4, GIF, WebM + audio, ~32 MB).",
      yes: "Sí",
      no: "No",
      dlHeading: "Descargar SnipTen para Windows",
      dlSub: "El instalador empieza eligiendo idioma (6 idiomas) y permite configurar tema, atajos, modo de captura y formatos antes de abrir la app. Sin permisos de administrador.",
      dlInstallerLabel: "Instalador completo (sin .NET)",
      dlStandaloneLabel: "Instalador compacto",
      dlPortableLabel: ".exe portátil (sin .NET)",
      dlReqLabel: "Requisitos:",
      dlReqText: "Windows 10 (1903+) o Windows 11 (x64). Las versiones completas no requieren",
      dlReqStandalone: "y el instalador compacto (~7 MB) lo instala automáticamente si falta.",
      stepsTitle: "Instalación y primera captura",
      step1Title: "Abre SnipTenSetup.exe y elige idioma",
      step1Desc: "6 idiomas desde el primer paso. Se instala en tu carpeta de usuario sin UAC.",
      step2Title: "Preconfigura las opciones",
      step2Desc: "Elige el comportamiento tras capturar, cualquier atajo, tema y formatos.",
      step3Title: "Pulsa PrintScreen",
      step3Desc: "Haz tu primera captura — SnipTen queda en la bandeja y comprueba actualizaciones en GitHub.",
      allReleases: "Todos los archivos e historial en GitHub",
      footRepo: "Repositorio GitHub",
      footReleases: "Versiones y cambios",
      footIssues: "Informar de un error",
      versionPrefix: "Versión",
      versionSuffix: "para Windows 10 y 11 (x64)",
      releasedOn: "Última versión:",
      unitMb: "MB"
    },
    fr: {
      pageTitle: "SnipTen — Captures rapides, annotation, OCR et lecteur QR pour Windows 10",
      skipToContent: "Aller au contenu",
      navFeatures: "Fonctions",
      navCompare: "Comparatif",
      navDownload: "Télécharger",
      headerDownload: "Télécharger",
      heroTitle: "Captures sur Windows 10 sans surcharge",
      heroLead: "SnipTen se lance avec PrintScreen, n'occupe qu'environ 6 Mo en zone de notification et réunit annotation à l'écran, masquage auto par OCR, export soigné, règle en pixels, loupe zoomable, OCR avec traduction, lecteur QR et module vidéo optionnel (MP4, GIF, WebM + audio).",
      ctaInstaller: "Télécharger SnipTen (sans .NET)",
      ctaPortable: ".exe portable (sans .NET)",
      heroMetaReq: "Gratuit, open source sur GitHub, 6 langues d'interface, installation sans droits administrateur.",
      tabEditor: "Éditeur & PII",
      tabBeautify: "Export soigné",
      tabRuler: "Règle",
      tabOcr: "OCR & Traduction",
      tabQr: "Code QR",
      capEditor: "Vraie capture de SnipTen : un clic a détecté et pixelisé l'e-mail, le téléphone et la carte via OCR.",
      capBeautify: "Vraie fenêtre Export soigné : fond dégradé, marges, coins arrondis et ombre douce.",
      capRuler: "Vraie règle SnipTen : mesure largeur, hauteur et diagonale au pixel près.",
      capOcr: "Vraie fenêtre OCR : reconnaissance sur thème sombre et traduction en 12 langues.",
      capQr: "Vrai lecteur QR : décode un QR à l'écran et ouvre le lien en un clic.",
      clickToZoom: "Cliquer pour agrandir",
      metricRam: "de RAM en arrière-plan dans la barre des tâches",
      metricModes: "modes de capture : zone, fenêtre, écran, libre, règle, vidéo",
      metricFormats: "formats d'export : PNG, JPEG, PDF, ICO, TIFF, BMP, GIF",
      metricLangs: "langues d'interface et 12 langues de traduction OCR",
      showHeading: "À quoi ressemble vraiment SnipTen",
      showSub: "Toutes les images ci-dessous sont de vraies captures de SnipTen sur Windows 10 — sans maquettes.",
      s1Title: "Masquage des données personnelles en un clic et éditeur complet",
      s1Body: "Cliquez sur le bouclier pour lancer l'OCR local de Windows 10 et flouter ou pixeliser automatiquement e-mails, téléphones et cartes bancaires. Chaque zone reste annulable avec Ctrl+Z. Vérifiez toujours avant d'envoyer.",
      hkBlur: "Floutage manuel",
      hkSteps: "Étapes 1, 2, 3",
      hkPan: "Déplacer la vue",
      s2Title: "Export soigné pour posts, GitHub et présentations",
      s2Body: "Encadrez vos captures avec un fond dégradé ou transparent, des marges, des coins arrondis, une ombre et un ratio (Auto, 16:9, 4:3, 1:1) avec un aperçu instantané et fluide sans latence.",
      hkBeautify: "Ouvrir l'export soigné",
      s3Title: "Règle en pixels, loupe zoomable et annotation directe",
      s3Body: "Mesurez des distances exactes en pixels sur l'écran ou dans l'éditeur. À la sélection, la loupe apparaît immédiatement au curseur avec zoom à la molette et copie de la couleur HEX via la touche C.",
      hkRuler: "Règle éditeur",
      hkHex: "Copier HEX ou taille",
      hkLoupe: "Activer/masquer loupe",
      s4Title: "OCR hors ligne amélioré avec traduction et lecteur QR",
      s4Body: "L'OCR fonctionne 100 % hors ligne via Windows 10 avec optimisation mode sombre. La traduction optionnelle (12 langues) envoie le texte sur Internet (Google Translate / MyMemory), indiqué dans la fenêtre OCR. Le lecteur QR extrait liens et Wi-Fi.",
      hkOcr: "Reconnaître le texte",
      hkTranslate: "Traduire",
      hkQr: "Lire un QR",
      s5Title: "Tous les raccourcis clavier et préconfiguration dans l'installeur",
      s5Body: "La capture bas niveau accepte n'importe quelle touche ou combinaison — PrintScreen, Win+*, Alt+*, Retour, Suppr, F1–F24. SnipTenSetup.exe démarre par le choix de langue (6 langues), configure tout à l'avance et propose en option le module vidéo (~32 Mo).",
      cmpHeading: "Comparatif honnête : Outil Capture Win 11, Lightshot et Win 10",
      cmpSub: "Sans détour : atouts de SnipTen et détails honnêtes — la vidéo est un module optionnel (~32 Mo) pour garder l'application de base à ~7 Mo.",
      cmpColFeature: "Fonction",
      cmpColWin11: "Capture Win 11",
      cmpColWin10: "Capture Win 10",
      cmpRowWin10: "Fonctionne sur Windows 10",
      cmpWin10Both: "Oui (Win 10 et 11)",
      cmpOnlyWin11: "Non (Win 11 seul)",
      cmpRowMarkup: "Annotation rapide à l'écran + éditeur complet",
      cmpBothModes: "Les deux modes",
      cmpWin11Markup: "Éditeur + annotation simple",
      cmpLightshotOnlyInline: "Écran uniquement",
      cmpWinOnlyEditor: "Éditeur uniquement",
      cmpRowVideo: "Enregistrement vidéo d'écran (MP4 / audio)",
      cmpSniptenVideo: "Oui — module (MP4, GIF, WebM + audio)",
      cmpYesVideo: "Oui (vidéo + audio)",
      cmpRowOcr: "OCR hors ligne et traducteur intégré",
      cmpOcrTranslate: "OCR + traduction (12 lang.)",
      cmpOnlyOcr: "OCR seul",
      cmpRowPii: "Floutage et masquage auto des données sensibles",
      cmpSniptenPii: "Flou + auto (e-mail, tél., cartes)",
      cmpWin11Pii: "Auto (e-mail & tél., barre noire)",
      cmpRowQr: "Lecteur de codes QR à l'écran",
      cmpSniptenQr: "Oui (liens, texte, Wi-Fi)",
      cmpRowBeautify: "Export soigné (dégradé, marges, ombre)",
      cmpRowLoupeRuler: "Loupe zoom, pipette HEX et règle en pixels",
      cmpSniptenRuler: "Loupe + HEX + mesure px",
      cmpWin11Ruler: "Pipette + règle de tracé",
      cmpWin10Ruler: "Règle de tracé",
      cmpRowPinSteps: "Étapes 1-2-3, épinglage au-dessus et glisser-déposer",
      cmpRowHotkeys: "Raccourcis libres et répétition de zone",
      cmpSniptenHotkeys: "Toutes touches + répétition",
      cmpWinFixedHotkeys: "Fixes (Win+Maj+S)",
      cmpLimited: "Limité",
      cmpRowMultiFmt: "Formats d'enregistrement et multi-export",
      cmpSniptenFmt: "7 formats, plusieurs à la fois",
      cmpWinFmt: "PNG, JPEG, GIF (un seul)",
      cmpLightshotFmt: "PNG, JPEG, BMP",
      cmpRowRamOpen: "RAM en veille et code source",
      cmpSniptenRam: "~6 Mo • Open source",
      cmpWin11Ram: "~40–90 Mo • Propriétaire",
      cmpLightshotRam: "~15–30 Mo • Propriétaire",
      cmpWin10Ram: "À la demande • Propriétaire",
      cmpSummary: "En bref : l'Outil Capture est intégré à Windows 11, mais absent de Windows 10. SnipTen tourne sur Windows 10 et 11 (~7 Mo, ~6 Mo en veille) avec annotation façon Lightshot, floutage, export soigné, raccourcis libres et module vidéo optionnel en 1 clic (MP4, GIF, WebM + audio, ~32 Mo).",
      yes: "Oui",
      no: "Non",
      dlHeading: "Télécharger SnipTen pour Windows",
      dlSub: "L'installeur s'ouvre sur le choix de langue (6 langues) et permet de régler thème, raccourcis, mode de capture et formats avant le premier lancement. Aucun droit admin requis.",
      dlInstallerLabel: "Installeur complet (sans .NET)",
      dlStandaloneLabel: "Installeur compact",
      dlPortableLabel: ".exe portable (sans .NET)",
      dlReqLabel: "Prérequis :",
      dlReqText: "Windows 10 (1903+) ou Windows 11 (x64). Les versions autonomes n'ont pas besoin de",
      dlReqStandalone: "et l'installeur compact (~7 Mo) l'installe automatiquement si nécessaire.",
      stepsTitle: "Installation et première capture",
      step1Title: "Ouvrez SnipTenSetup.exe et choisissez la langue",
      step1Desc: "6 langues dès le premier écran. Installation dans votre dossier utilisateur sans UAC.",
      step2Title: "Préconfigurez vos réglages",
      step2Desc: "Choisissez l'action après sélection, vos raccourcis, le thème et les formats.",
      step3Title: "Appuyez sur PrintScreen",
      step3Desc: "Faites votre première capture — SnipTen reste discret dans la barre et vérifie les mises à jour GitHub.",
      allReleases: "Tous les fichiers et notes de version sur GitHub",
      footRepo: "Dépôt GitHub",
      footReleases: "Versions et nouveautés",
      footIssues: "Signaler un bug",
      versionPrefix: "Version",
      versionSuffix: "pour Windows 10 et 11 (x64)",
      releasedOn: "Dernière version :",
      unitMb: "Mo"
    }
  };

  function detectInitialLang() {
    const saved = localStorage.getItem("snipten_lang");
    if (saved && I18N[saved]) return saved;
    const nav = (navigator.language || "ru").toLowerCase();
    for (const code of Object.keys(I18N)) {
      if (nav.startsWith(code)) return code;
    }
    return "en";
  }

  let currentLang = detectInitialLang();
  let currentTheme = localStorage.getItem("snipten_theme") ||
    (window.matchMedia && window.matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light");

  let activeShotKey = "editor";

  let releaseMeta = {
    version: FALLBACK_VERSION,
    publishedAt: null,
    installerUrl: FALLBACK_INSTALLER,
    installerBytes: null,
    standaloneUrl: FALLBACK_COMPACT,
    standaloneBytes: null,
    portableUrl: FALLBACK_PORTABLE,
    portableBytes: null,
    htmlUrl: `https://github.com/${REPO}/releases/latest`
  };

  function applyTheme(theme) {
    currentTheme = theme === "dark" ? "dark" : "light";
    document.documentElement.setAttribute("data-theme", currentTheme);
    localStorage.setItem("snipten_theme", currentTheme);
  }

  function formatMb(bytes) {
    if (!bytes || bytes <= 0) return null;
    const meta = LANG_META[currentLang] || LANG_META.en;
    const raw = (bytes / (1024 * 1024)).toFixed(1);
    const num = meta.commaDecimal ? raw.replace(".", ",") : raw;
    return `${num} ${I18N[currentLang].unitMb}`;
  }

  function renderReleaseMeta() {
    const dict = I18N[currentLang];
    const meta = LANG_META[currentLang] || LANG_META.en;
    const ver = releaseMeta.version.replace(/^v/i, "");

    const heroLabel = document.getElementById("heroReleaseLabel");
    if (heroLabel) heroLabel.textContent = `${dict.versionPrefix} ${ver} ${dict.versionSuffix}`;

    const dlBadge = document.getElementById("dlReleaseVersion");
    if (dlBadge) dlBadge.textContent = `SnipTen v${ver}`;

    const instSize = formatMb(releaseMeta.installerBytes) || `~68 ${dict.unitMb}`;
    const standaloneSize = formatMb(releaseMeta.standaloneBytes) || `~7 ${dict.unitMb}`;
    const portSize = formatMb(releaseMeta.portableBytes) || `~70 ${dict.unitMb}`;

    const elHeroSize = document.getElementById("installerSizeBadge");
    const elDlSize = document.getElementById("dlInstallerSize");
    const elStandaloneSize = document.getElementById("dlStandaloneSize");
    const elPortSize = document.getElementById("dlPortableSize");
    if (elHeroSize) elHeroSize.textContent = instSize;
    if (elDlSize) elDlSize.textContent = instSize;
    if (elStandaloneSize) elStandaloneSize.textContent = standaloneSize;
    if (elPortSize) elPortSize.textContent = portSize;

    ["primaryDownloadBtn", "dlInstallerBtn"].forEach((id) => {
      const el = document.getElementById(id);
      if (el) el.href = releaseMeta.installerUrl;
    });
    const standaloneBtn = document.getElementById("dlStandaloneBtn");
    if (standaloneBtn) standaloneBtn.href = releaseMeta.standaloneUrl;
    ["portableQuickLink", "dlPortableBtn"].forEach((id) => {
      const el = document.getElementById(id);
      if (el) el.href = releaseMeta.portableUrl;
    });

    const relLink = document.getElementById("githubReleaseLink");
    if (relLink) relLink.href = releaseMeta.htmlUrl;

    const dateLine = document.getElementById("dlReleaseDateLine");
    if (dateLine && releaseMeta.publishedAt) {
      const d = new Date(releaseMeta.publishedAt);
      if (!isNaN(d.getTime())) {
        const formatted = d.toLocaleDateString(meta.locale, {
          year: "numeric", month: "long", day: "numeric"
        });
        dateLine.textContent = `${dict.releasedOn} v${ver} — ${formatted}`;
      }
    }
  }

  function renderHeroShot() {
    const shot = HERO_SHOTS[activeShotKey] || HERO_SHOTS.editor;
    const dict = I18N[currentLang];
    const caption = dict[shot.captionKey] || "";
    const img = document.getElementById("heroShotImg");
    const cap = document.getElementById("heroShotCaption");
    if (img) {
      img.src = shot.src;
      img.alt = caption;
    }
    if (cap) {
      cap.textContent = caption;
    }
    document.querySelectorAll(".mode-tab").forEach((btn) => {
      const active = btn.getAttribute("data-shot") === activeShotKey;
      btn.classList.toggle("is-active", active);
      btn.setAttribute("aria-selected", active ? "true" : "false");
    });
  }

  function closeLangMenu() {
    const menu = document.getElementById("langMenu");
    const trigger = document.getElementById("langToggle");
    if (menu) menu.hidden = true;
    if (trigger) trigger.setAttribute("aria-expanded", "false");
  }

  function applyLanguage(lang) {
    currentLang = I18N[lang] ? lang : "ru";
    document.documentElement.lang = currentLang;
    localStorage.setItem("snipten_lang", currentLang);

    const dict = I18N[currentLang];
    if (dict.pageTitle) document.title = dict.pageTitle;

    document.querySelectorAll("[data-i18n]").forEach((el) => {
      const key = el.getAttribute("data-i18n");
      if (dict[key]) el.textContent = dict[key];
    });

    const langCodeEl = document.getElementById("langCurrentCode");
    if (langCodeEl) langCodeEl.textContent = (LANG_META[currentLang] || LANG_META.ru).code;

    document.querySelectorAll("#langMenu [data-lang]").forEach((btn) => {
      btn.setAttribute("aria-selected", btn.getAttribute("data-lang") === currentLang ? "true" : "false");
    });

    renderHeroShot();
    renderReleaseMeta();
  }

  async function loadLatestRelease() {
    try {
      const resp = await fetch(`https://api.github.com/repos/${REPO}/releases/latest`, {
        headers: { Accept: "application/vnd.github+json" }
      });
      if (!resp.ok) return;
      const data = await resp.json();
      if (data.tag_name) releaseMeta.version = data.tag_name.replace(/^v/i, "");
      if (data.published_at) releaseMeta.publishedAt = data.published_at;
      if (data.html_url) releaseMeta.htmlUrl = data.html_url;

      if (Array.isArray(data.assets)) {
        const standaloneSetup = data.assets.find((a) => /^SnipTenSetup-Standalone\.exe$/i.test(a.name));
        const compactSetup = data.assets.find((a) => /^SnipTenSetup\.exe$/i.test(a.name));
        const portableStandalone = data.assets.find((a) => /^SnipTen-Standalone\.exe$/i.test(a.name));
        const portableFallback = data.assets.find((a) => /^SnipTen\.exe$/i.test(a.name));
        if (standaloneSetup) {
          releaseMeta.installerUrl = standaloneSetup.browser_download_url;
          releaseMeta.installerBytes = standaloneSetup.size;
        } else if (compactSetup) {
          releaseMeta.installerUrl = compactSetup.browser_download_url;
          releaseMeta.installerBytes = compactSetup.size;
        }
        if (compactSetup) {
          releaseMeta.standaloneUrl = compactSetup.browser_download_url;
          releaseMeta.standaloneBytes = compactSetup.size;
        }
        const chosenPortable = portableStandalone || portableFallback;
        if (chosenPortable) {
          releaseMeta.portableUrl = chosenPortable.browser_download_url;
          releaseMeta.portableBytes = chosenPortable.size;
        }
      }
      renderReleaseMeta();
    } catch {
      // Keep resilient fallback links
    }
  }

  // Lightbox for inspecting real 1:1 screenshots
  const lightbox = document.getElementById("lightbox");
  const lightboxImg = document.getElementById("lightboxImg");
  const lightboxCaption = document.getElementById("lightboxCaption");

  function openLightbox(src, caption) {
    if (!lightbox || !lightboxImg) return;
    lightboxImg.src = src;
    lightboxImg.alt = caption || "";
    if (lightboxCaption) lightboxCaption.textContent = caption || "";
    lightbox.hidden = false;
  }

  function closeLightbox() {
    if (lightbox) lightbox.hidden = true;
  }

  document.getElementById("heroShotTrigger")?.addEventListener("click", () => {
    const shot = HERO_SHOTS[activeShotKey] || HERO_SHOTS.editor;
    openLightbox(shot.src, I18N[currentLang][shot.captionKey]);
  });

  document.querySelectorAll("[data-lightbox]").forEach((btn) => {
    btn.addEventListener("click", () => {
      const src = btn.getAttribute("data-lightbox");
      const alt = btn.getAttribute("data-lightbox-alt") || "";
      if (src) openLightbox(src, alt);
    });
  });

  document.getElementById("lightboxClose")?.addEventListener("click", closeLightbox);
  lightbox?.addEventListener("click", (e) => {
    if (e.target === lightbox) closeLightbox();
  });

  // Theme & 6-language dropdown & hero tabs
  document.getElementById("themeToggle")?.addEventListener("click", () => {
    applyTheme(currentTheme === "dark" ? "light" : "dark");
  });

  const langToggle = document.getElementById("langToggle");
  const langMenu = document.getElementById("langMenu");
  const langPicker = document.getElementById("langPicker");

  langToggle?.addEventListener("click", (e) => {
    e.stopPropagation();
    if (!langMenu) return;
    const opening = langMenu.hidden;
    langMenu.hidden = !opening;
    langToggle.setAttribute("aria-expanded", opening ? "true" : "false");
  });

  langMenu?.querySelectorAll("[data-lang]").forEach((btn) => {
    btn.addEventListener("click", () => {
      const lang = btn.getAttribute("data-lang");
      if (lang) applyLanguage(lang);
      closeLangMenu();
    });
  });

  document.addEventListener("click", (e) => {
    if (langPicker && !langPicker.contains(e.target)) {
      closeLangMenu();
    }
  });

  document.addEventListener("keydown", (e) => {
    if (e.key === "Escape") {
      if (lightbox && !lightbox.hidden) closeLightbox();
      closeLangMenu();
    }
  });

  document.querySelectorAll(".mode-tab").forEach((btn) => {
    btn.addEventListener("click", () => {
      const key = btn.getAttribute("data-shot");
      if (key && HERO_SHOTS[key]) {
        activeShotKey = key;
        renderHeroShot();
      }
    });
  });

  applyTheme(currentTheme);
  applyLanguage(currentLang);
  loadLatestRelease();
})();
