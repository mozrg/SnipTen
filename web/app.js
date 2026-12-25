(function () {
  "use strict";

  const REPO = "mozrg/SnipTen";
  const FALLBACK_VERSION = "1.0.16";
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
    video: { src: "/screenshots/real-video-trim.png", captionKey: "capVideo" },
    beautify: { src: "/screenshots/real-beautify.png", captionKey: "capBeautify" },
    ruler: { src: "/screenshots/real-ruler.png", captionKey: "capRuler" },
    ocr: { src: "/screenshots/real-ocr.png", captionKey: "capOcr" },
    qr: { src: "/screenshots/real-qr.png", captionKey: "capQr" },
    tray: { src: "/screenshots/real-tray.png", captionKey: "capTray" }
  };

  const I18N = {
    ru: {
      pageTitle: "SnipTen — Быстрые скриншоты, видеомонтаж, OCR и QR-сканер для Windows 10",
      skipToContent: "Перейти к содержимому",
      navFeatures: "Возможности",
      navCompare: "Сравнение",
      navDownload: "Скачать",
      headerDownload: "Скачать",
      heroTitle: "Скриншоты и видео на Windows 10 без лишнего груза",
      heroLead: "SnipTen запускается по PrintScreen, занимает около 6 МБ в системном трее и объединяет редактор с поворотом, коллажами «До/После» и автоскрытием личных данных, прокручиваемый скриншот, красивый экспорт, линейку, независимые лупу и HEX-пипетку, офлайн-OCR с переводом, QR-сканер и модульную запись видео на GPU с NLE-монтажом.",
      ctaInstaller: "Скачать SnipTen (без .NET)",
      ctaPortable: "Портативный .exe (без .NET)",
      heroMetaReq: "Бесплатно, открытый код на GitHub, 6 языков интерфейса, универсальный установщик работает на любой Windows 10/11 без прав администратора.",
      tabEditor: "Редактор",
      tabVideo: "Видео (NLE)",
      tabBeautify: "Оформление",
      tabRuler: "Линейка",
      tabOcr: "OCR",
      tabQr: "QR",
      tabTray: "Трей",
      capEditor: "Реальный редактор SnipTen v1.0.16: разметка, выноска-увеличитель, акцент Spotlight, поворот и автообрезка полей, коллаж «До/После» и автоскрытие PII.",
      capVideo: "Реальный NLE-видеоредактор SnipTen: раскадровка, нарезка и перестановка клипов, зум таймлайна до 8×, кадрирование, скорость 0.5×–2× и сохранение кадра.",
      capBeautify: "Реальное окно «Красивый экспорт»: градиентный фон, отступы, скругление углов и мягкая тень.",
      capRuler: "Реальная линейка SnipTen: измеряет ширину, высоту и диагональ в точных пикселях.",
      capOcr: "Реальное окно OCR: распознавание текста на тёмной теме и перевод на 12 языков.",
      capQr: "Реальное окно QR-сканера: считывает QR-код со снимка и сразу открывает ссылку.",
      capTray: "Реальное настраиваемое меню трея SnipTen: быстрый захват, прокрутка, запись видео, история и режим администратора для игр.",
      clickToZoom: "Нажмите на снимок для увеличения",
      metricRam: "ОЗУ в фоне при сворачивании в системный трей",
      metricModes: "режимов захвата: область, окно, экран, лассо, прокрутка, линейка, видео",
      metricFormats: "форматов экспорта: PNG, JPEG, PDF, ICO, TIFF, BMP, GIF",
      metricLangs: "языков интерфейса и 12 языков перевода в окне OCR",
      showHeading: "Как SnipTen выглядит и работает на самом деле",
      showSub: "Все изображения ниже — настоящие снимки окон SnipTen v1.0.16 на Windows 10, без рисованных макетов и приукрашивания.",
      s1Title: "Редактор снимков, поворот, склейка «До/После» и автоскрытие PII",
      s1Body: "Выделяйте, масштабируйте и дублируйте любые объекты (Ctrl+D), поворачивайте и отражайте холст, автоматически обрезайте однотонные поля, склеивайте 2 снимка с настраиваемым отступом и подписями «До / После», ставьте акцент Spotlight, выноску-увеличитель, метки 1-2-3 и водяной знак. Кнопка со щитом через локальный OCR находит почты, телефоны и карты и сразу обновляет автосохранённый файл в Screenshots.",
      hkDup: "Дублировать",
      hkBlur: "Размытие",
      hkSpotlight: "Акцент",
      hkSteps: "Метки 1, 2, 3",
      hkPan: "Панорамирование",
      sVideoTitle: "Запись видео с GPU (NVENC / AMF / QSV) и встроенный NLE-видеоредактор",
      sVideoBody: "Модульный аддон (~32 МБ) скачивается по желанию в установщике или в 1 клик в Параметрах, сохраняя базовое приложение лёгким. Записывайте монитор (как в OBS), отдельное окно или область с DXGI ddagrab, аппаратным кодированием видеокарты (с авто-откатом на ЦП) и отдельным балансом громкости системы и микрофона (10–200%). Встроенный NLE-редактор умеет разрезать ролик (S), перетаскивать фрагменты, масштабировать таймлайн до 8×, кадрировать кадр, менять скорость (0.5×–2×), извлекать кадр в PNG и сжимать под лимит Telegram/Discord.",
      hkVideo: "Запись / Стоп",
      hkSplit: "Разрезать клип",
      hkTimelineZoom: "Зум таймлайна 1×–8×",
      s2Title: "Красивый экспорт для постов, GitHub и презентаций",
      s2Body: "Кнопка оформления оборачивает готовый снимок в аккуратную рамку: выберите градиент или прозрачный фон, настройте отступы, скругление углов, мягкую тень и пропорции (Авто, 16:9, 4:3 или 1:1) с мгновенным плавным предпросмотром без задержек. Само содержимое скриншота остаётся чётким.",
      hkBeautify: "Открыть оформление",
      s3Title: "Прокручиваемый скриншот, линейка в пикселях и раздельные лупа + HEX",
      s3Body: "Снимайте длинные страницы, чаты и документы целиком через автопрокрутку со склейкой и защитой от закреплённых шапок. Измеряйте точные расстояния в пикселях поверх экрана или в редакторе, а рамку выделения подгоняйте стрелками по 1 пикселю. Пиксельная лупа (1.2×–26×) и пипетка HEX/RGB/HSL включаются полностью независимо друг от друга — с настройкой момента появления (сразу, при выделении или по клавише M).",
      hkScroll: "Прокручиваемый снимок",
      hkRuler: "Линейка в редакторе",
      hkHex: "Копировать HEX / RGB",
      hkLoupe: "Лупа и пипетка",
      s4Title: "Улучшенный офлайн-OCR, онлайн-перевод и чтение QR-кодов",
      s4Body: "Распознавание текста работает полностью офлайн через встроенный движок Windows 10: SnipTen увеличивает мелкие шрифты и инвертирует тёмные темы для чистого результата. Опциональный переводчик на 12 языков отправляет выбранный текст в интернет (Google Translate / MyMemory) — об этом прямо предупреждает окно OCR. QR-сканер считывает ссылки и Wi-Fi прямо с экрана.",
      hkOcr: "Распознать текст",
      hkTranslate: "Перевести",
      hkQr: "Считать QR-код",
      s5Title: "Настраиваемый трей, категории параметров и запоминание режимов",
      s5Body: "Параметры разбиты по 7 разделам — включая отдельный конструктор меню трея (уберите лишние пункты и выберите действие по клику ЛКМ), гибкое запоминание режимов захвата и инструментов, 3 тихих звука затвора на выбор (+ свой .wav), режим «Не беспокоить в играх», любые свои горячие клавиши и экспорт/импорт настроек в .json.",
      s6Title: "Универсальный установщик: 1-клик пресеты и запуск без .NET 8",
      s6Body: "Мастер установки написан на встроенном в Windows .NET Framework 4.8 — он запускается на любом ПК с Windows 10/11 даже без установленного .NET 8. На шаге 0 выбирается язык (6 языков), на шаге 2 доступны готовые пресеты («Стандартный», «Быстрый и тихий», «Для игр»), импорт своего settings.json, настройка лупы/HEX, горячих клавиш и установка модуля видео. Автономная сборка весит ~65 МБ, а компактный установщик (~7 МБ) сам установит официальный .NET 8 при необходимости.",
      cmpHeading: "Честное сравнение с Ножницами Windows 11, Lightshot и Windows 10",
      cmpSub: "Без приукрашивания: показываем сильные стороны SnipTen и честные нюансы — например, запись видео и NLE-монтаж вынесены в опциональный аддон (~32 МБ), чтобы базовое приложение оставалось ~7 МБ.",
      cmpColFeature: "Функция",
      cmpColWin11: "Ножницы Win 11",
      cmpColWin10: "Ножницы Win 10",
      cmpRowWin10: "Работает на Windows 10",
      cmpWin10Both: "Да (Win 10 и 11)",
      cmpOnlyWin11: "Нет (только Win 11)",
      cmpRowMarkup: "Редактор: поворот, автообрезка, коллаж «До/После», Spotlight",
      cmpBothModes: "Полный редактор + коллаж и трансформ",
      cmpWin11Markup: "Базовый редактор",
      cmpLightshotOnlyInline: "Только базовая разметка",
      cmpWinOnlyEditor: "Базовый редактор",
      cmpRowVideo: "Запись видео на GPU, микшер звука и NLE-видеоредактор",
      cmpSniptenVideo: "Да — аддон (NVENC/AMF/QSV, NLE, звук)",
      cmpYesVideo: "Базовая запись (без NLE и микшера)",
      cmpRowScrolling: "Прокручиваемый скриншот длинных страниц",
      cmpSniptenScrolling: "Да (автопрокрутка и склейка)",
      cmpRowOcr: "Офлайн-OCR и встроенный переводчик",
      cmpOcrTranslate: "OCR + перевод (12 яз.)",
      cmpOnlyOcr: "Только OCR",
      cmpRowPii: "Размытие и автоскрытие личных данных",
      cmpSniptenPii: "Размытие + авто (почта, тел., карты)",
      cmpWin11Pii: "Авто (почта и тел., чёрный блок)",
      cmpRowQr: "Чтение QR-кодов с экрана",
      cmpSniptenQr: "Да (ссылки, текст, Wi-Fi)",
      cmpRowBeautify: "Красивый экспорт (градиент, отступы, тень)",
      cmpRowLoupeRuler: "Независимые зум-лупа, HEX-пипетка и линейка в пикселях",
      cmpSniptenRuler: "Лупа (1.2×–26×) + HEX + замер в px",
      cmpWin11Ruler: "Пипетка + линейка для линий",
      cmpWin10Ruler: "Линейка для линий",
      cmpRowPinSteps: "Метки 1-2-3, выноска-лупа, закрепление поверх окон и Drag & Drop",
      cmpRowTrayHist: "Конструктор трея, история файлов и сжатие для чатов",
      cmpSniptenTrayHist: "Да (трей + история + сжатие)",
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
      cmpSummary: "Коротко: Ножницы Windows 11 уже встроены в Win 11, но недоступны на Windows 10 и заметно тяжелее в фоне. SnipTen работает на Windows 10 и 11, занимает ~6 МБ в трее, даёт прокручиваемый скриншот, автоскрытие PII, коллажи, красивый экспорт, конструктор трея и любые клавиши — а запись видео на GPU (NVENC/AMF/QSV) с NLE-видеоредактором и микшером звука подключается в 1 клик опциональным аддоном (~32 МБ).",
      yes: "Да",
      no: "Нет",
      dlHeading: "Скачать SnipTen для Windows",
      dlSub: "Универсальный установщик запускается на любой Windows 10/11 без .NET 8: на шаге 0 выбирается язык (6 языков), а на шаге 2 — готовый пресет, тема, клавиши, лупа/HEX, импорт настроек и опциональный видеоаддон.",
      dlInstallerLabel: "Установщик (всё включено, без .NET)",
      dlStandaloneLabel: "Компактный установщик",
      dlPortableLabel: "Портативный .exe (без .NET)",
      dlReqLabel: "Требования:",
      dlReqText: "Windows 10 (1903+) или Windows 11 (x64). Полная (~65 МБ) и портативная версии не требуют",
      dlReqStandalone: "а компактный установщик (~7 МБ) сам загрузит и установит его с проверкой SHA-512 при необходимости.",
      stepsTitle: "Установка и первый снимок",
      step1Title: "Откройте SnipTenSetup и выберите язык",
      step1Desc: "6 языков интерфейса сразу на шаге 0. Установка в папку пользователя без прав администратора.",
      step2Title: "Выберите пресет или настройте детали",
      step2Desc: "Задайте тему, клавиши, лупу/HEX, форматы, импорт .json и при желании модуль видеозаписи.",
      step3Title: "Нажмите PrintScreen",
      step3Desc: "Сделайте снимок — дальше SnipTen тихо работает в трее (~6 МБ ОЗУ) и проверяет обновления на GitHub.",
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
      pageTitle: "SnipTen — Fast screenshots, GPU video editing, OCR & QR reader for Windows 10",
      skipToContent: "Skip to content",
      navFeatures: "Features",
      navCompare: "Compare",
      navDownload: "Download",
      headerDownload: "Download",
      heroTitle: "Windows 10 screenshots & video without the bloat",
      heroLead: "SnipTen triggers on PrintScreen, sits around 6 MB in the system tray, and combines a full editor with canvas transforms, Before/After collages, and OCR privacy blur, scrolling page capture, beautify export, pixel ruler, independent loupe & HEX picker, offline OCR + translator, QR reader, and modular GPU video recording with an NLE editor.",
      ctaInstaller: "Download SnipTen (no .NET)",
      ctaPortable: "Portable .exe (no .NET)",
      heroMetaReq: "Free, open source on GitHub, 6 UI languages, universal installer runs on any Windows 10/11 PC with no admin rights.",
      tabEditor: "Editor",
      tabVideo: "Video (NLE)",
      tabBeautify: "Beautify",
      tabRuler: "Ruler",
      tabOcr: "OCR",
      tabQr: "QR",
      tabTray: "Tray",
      capEditor: "Real SnipTen v1.0.16 editor: markup, magnifier callout, spotlight, rotate/auto-trim/resize, Before/After stitch, and one-click OCR PII blur.",
      capVideo: "Real SnipTen NLE video editor: filmstrip, razor split & drag-to-reorder clips, 1×–8× timeline zoom, spatial crop, 0.5×–2× speed, and PNG frame export.",
      capBeautify: "Real Beautify Export window: gradient backdrop, adjustable padding, rounded corners, and soft shadow.",
      capRuler: "Real SnipTen pixel ruler measuring exact width, height, and diagonal distance in pixels.",
      capOcr: "Real OCR window recognizing dark-theme text with built-in 12-language translation.",
      capQr: "Real QR Code Reader decoding a link directly from a captured screen region.",
      capTray: "Real customizable SnipTen tray menu: instant snip, scrolling capture, video recording, history, and elevated game mode.",
      clickToZoom: "Click image to inspect full size",
      metricRam: "RAM while minimized to the system tray",
      metricModes: "capture modes: region, window, screen, freeform, scrolling, ruler, video",
      metricFormats: "export formats: PNG, JPEG, PDF, ICO, TIFF, BMP, GIF",
      metricLangs: "UI languages and 12 built-in translation languages in OCR",
      showHeading: "How SnipTen actually looks and works",
      showSub: "Every image below is a real capture of SnipTen v1.0.16 running on Windows 10—no fake mockups.",
      s1Title: "Full editor, canvas transforms, Before/After stitch & OCR privacy blur",
      s1Body: "Select, resize, and duplicate any annotation (Ctrl+D), rotate or flip the canvas, auto-trim solid margins, resize to presets or custom dimensions, stitch two shots with configurable gap and Before/After badges, add Spotlight focus, Magnifier callouts, 1-2-3 steps, and watermarks. The shield button detects emails, phone numbers, and cards locally via OCR and overwrites the auto-saved file in Screenshots.",
      hkDup: "Duplicate",
      hkBlur: "Blur",
      hkSpotlight: "Spotlight",
      hkSteps: "Steps 1, 2, 3",
      hkPan: "Pan canvas",
      sVideoTitle: "GPU video recording (NVENC / AMF / QSV) & built-in NLE editor",
      sVideoBody: "The optional ~32 MB addon installs upfront or with 1 click inside Settings, keeping the base app tiny. Capture any display (OBS-style), window, or region via DXGI ddagrab with hardware GPU encoding (auto CPU fallback) and independent System & Microphone volume balance (10–200%). Trim, split (S), drag to reorder clips, zoom the timeline up to 8×, spatially crop, change speed (0.5×–2×), extract frames to PNG, or compress for Telegram/Discord.",
      hkVideo: "Record / Stop",
      hkSplit: "Split clip",
      hkTimelineZoom: "Timeline zoom 1×–8×",
      s2Title: "Beautify export for posts, GitHub, and slides",
      s2Body: "Wrap any screenshot in a clean presentation frame: choose a gradient or transparent background, dial in padding, corner radius, shadow, and aspect ratio (Auto, 16:9, 4:3, 1:1) with instant, lag-free live preview. Your screenshot stays razor-sharp inside the frame.",
      hkBeautify: "Open beautify export",
      s3Title: "Scrolling capture, pixel ruler & independent loupe + HEX picker",
      s3Body: "Capture entire long web pages, chats, and documents via auto-scrolling stitch with sticky-header handling. Measure exact distances in pixels over your screen or inside the editor, and nudge selection edges by 1 pixel with arrow keys. Pixel loupe (1.2×–26×) and HEX/RGB/HSL picker toggle completely independently with configurable display triggers.",
      hkScroll: "Scrolling capture",
      hkRuler: "Editor ruler",
      hkHex: "Copy HEX / RGB",
      hkLoupe: "Loupe & picker",
      s4Title: "Enhanced offline OCR, optional online translation & QR reader",
      s4Body: "Text recognition runs 100% offline via Windows 10's local OCR engine with dark-theme enhancement. The optional 12-language translator sends recognized text online (Google Translate / MyMemory), disclosed right inside the OCR window. The built-in QR reader decodes screen links and Wi-Fi credentials.",
      hkOcr: "Recognize text",
      hkTranslate: "Translate",
      hkQr: "Read QR code",
      s5Title: "Customizable tray menu, categorized settings & mode memory",
      s5Body: "Settings are organized across 7 clean sections—including a full tray menu customizer (hide unneeded rows and pick left-click action), granular mode & tool memory, 3 calm shutter sounds (+ custom .wav), automatic Game Do-Not-Disturb, any custom global hotkeys, and JSON settings export/import.",
      s6Title: "Universal installer: 1-click presets & zero .NET 8 friction",
      s6Body: "Built on Windows' built-in .NET Framework 4.8, SnipTenSetup opens on any fresh Windows 10/11 PC even without .NET 8 installed. Step 0 picks language (6 languages); Step 2 offers 1-click presets (Standard, Fast & Quiet, Gaming), settings.json import, loupe/HEX, hotkeys, and optional video addon. Standalone setup is ~65 MB, while the ~7 MB compact installer auto-installs official Microsoft .NET 8 (SHA-512 verified) if needed.",
      cmpHeading: "Honest comparison with Windows 11 Snipping Tool, Lightshot & Win 10",
      cmpSub: "No spin: showing both SnipTen's strengths and practical trade-offs—like keeping video recording and NLE editing as an optional ~32 MB addon so the base app stays ~7 MB.",
      cmpColFeature: "Feature",
      cmpColWin11: "Win 11 Snipping",
      cmpColWin10: "Win 10 Snipping",
      cmpRowWin10: "Runs on Windows 10",
      cmpWin10Both: "Yes (Win 10 & 11)",
      cmpOnlyWin11: "No (Win 11 only)",
      cmpRowMarkup: "Editor: rotate, auto-trim, Before/After stitch, Spotlight",
      cmpBothModes: "Full editor + stitch & transforms",
      cmpWin11Markup: "Basic editor",
      cmpLightshotOnlyInline: "Basic markup only",
      cmpWinOnlyEditor: "Basic editor",
      cmpRowVideo: "GPU video recording, audio mixer & NLE video editor",
      cmpSniptenVideo: "Yes — addon (NVENC/AMF/QSV, NLE, mixer)",
      cmpYesVideo: "Basic recording (no NLE or mixer)",
      cmpRowScrolling: "Scrolling capture for long pages",
      cmpSniptenScrolling: "Yes (auto-scroll & stitch)",
      cmpRowOcr: "Offline OCR & built-in translator",
      cmpOcrTranslate: "OCR + translate (12 langs)",
      cmpOnlyOcr: "OCR only",
      cmpRowPii: "Blur & auto-redaction of sensitive data",
      cmpSniptenPii: "Blur + auto (email, phone, cards)",
      cmpWin11Pii: "Auto (email & phone, black bar)",
      cmpRowQr: "Screen QR code reader",
      cmpSniptenQr: "Yes (links, text, Wi-Fi)",
      cmpRowBeautify: "Beautify export (gradient, padding, shadow)",
      cmpRowLoupeRuler: "Independent zoom loupe, HEX picker & pixel ruler",
      cmpSniptenRuler: "Loupe (1.2×–26×) + HEX + px ruler",
      cmpWin11Ruler: "Eyedropper + drawing ruler",
      cmpWin10Ruler: "Drawing ruler",
      cmpRowPinSteps: "Step badges 1-2-3, magnifier callout, pin on top & Drag & Drop",
      cmpRowTrayHist: "Custom tray menu, media history & messenger compressor",
      cmpSniptenTrayHist: "Yes (tray + history + compress)",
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
      cmpSummary: "Bottom line: Windows 11 Snipping Tool ships built-in on Win 11, but isn't available on Windows 10 and uses more RAM. SnipTen runs on Windows 10 & 11 at ~6 MB in the tray with scrolling capture, OCR privacy blur, Before/After collages, beautify export, custom tray menu, and any custom hotkeys—plus optional GPU video recording (NVENC/AMF/QSV) with an NLE editor and audio mixer via a ~32 MB addon.",
      yes: "Yes",
      no: "No",
      dlHeading: "Download SnipTen for Windows",
      dlSub: "The universal installer opens on any Windows 10/11 PC without .NET 8: Step 0 picks language (6 languages), and Step 2 offers 1-click presets, theme, hotkeys, loupe/HEX, JSON import, and the optional video addon.",
      dlInstallerLabel: "Installer (all-in-one, no .NET)",
      dlStandaloneLabel: "Compact installer",
      dlPortableLabel: "Portable .exe (no .NET)",
      dlReqLabel: "Requirements:",
      dlReqText: "Windows 10 (1903+) or Windows 11 (x64). Standalone (~65 MB) & portable builds don't need",
      dlReqStandalone: "and the ~7 MB compact installer downloads & installs it automatically (SHA-512 verified) if missing.",
      stepsTitle: "Install and capture",
      step1Title: "Open SnipTenSetup and choose language",
      step1Desc: "6 UI languages right on Step 0. Installs cleanly per-user without admin rights.",
      step2Title: "Pick a preset or fine-tune options",
      step2Desc: "Choose theme, custom hotkeys, loupe/HEX, formats, JSON import, and optional video recording.",
      step3Title: "Press PrintScreen",
      step3Desc: "Take your first capture—SnipTen stays quietly in the tray (~6 MB RAM) and checks GitHub Releases for updates.",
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
      pageTitle: "SnipTen — Швидкі скриншоти, відеомонтаж, OCR та QR-сканер для Windows 10",
      skipToContent: "Перейти до вмісту",
      navFeatures: "Можливості",
      navCompare: "Порівняння",
      navDownload: "Завантажити",
      headerDownload: "Завантажити",
      heroTitle: "Скриншоти та відео на Windows 10 без зайвого навантаження",
      heroLead: "SnipTen запускається по PrintScreen, займає близько 6 МБ у системному треї та поєднує редактор із поворотом, колажами «До/Після» й автоприховуванням даних, прокручуваний скриншот, гарний експорт, лінійку, незалежні лупу й HEX-піпетку, офлайн-OCR з перекладом, QR-сканер і модульний запис відео на GPU з NLE-монтажем.",
      ctaInstaller: "Завантажити SnipTen (без .NET)",
      ctaPortable: "Портативний .exe (без .NET)",
      heroMetaReq: "Безкоштовно, відкритий код на GitHub, 6 мов інтерфейсу, універсальний інсталятор працює на будь-якій Windows 10/11 без прав адміністратора.",
      tabEditor: "Редактор",
      tabVideo: "Відео (NLE)",
      tabBeautify: "Оформлення",
      tabRuler: "Лінійка",
      tabOcr: "OCR",
      tabQr: "QR",
      tabTray: "Трей",
      capEditor: "Реальний редактор SnipTen v1.0.16: розмітка, виноска-лупа, акцент Spotlight, поворот та автообрізка полів, колаж «До/Після» й автоприховування PII.",
      capVideo: "Реальний NLE-відеоредактор SnipTen: розкадровка, нарізка й перестановка кліпів, зум таймлайну до 8×, кадрування, швидкість 0.5×–2× і збереження кадру.",
      capBeautify: "Реальне вікно «Гарний експорт»: градієнтний фон, відступи, заокруглення кутів і м'яка тінь.",
      capRuler: "Реальна лінійка SnipTen: вимірює ширину, висоту й діагональ у точних пікселях.",
      capOcr: "Реальне вікно OCR: розпізнавання тексту на темній темі та переклад 12 мовами.",
      capQr: "Реальне вікно QR-сканера: зчитує QR-код зі знімка та одразу відкриває посилання.",
      capTray: "Реальне налаштовуване меню трея SnipTen: швидкий знімок, прокрутка, запис відео, історія та режим адміністратора для ігор.",
      clickToZoom: "Натисніть на знімок для збільшення",
      metricRam: "ОЗП у фоні під час згортання в системний трей",
      metricModes: "режимів захоплення: область, вікно, екран, ласо, прокрутка, лінійка, відео",
      metricFormats: "форматів експорту: PNG, JPEG, PDF, ICO, TIFF, BMP, GIF",
      metricLangs: "мов інтерфейсу та 12 мов перекладу у вікні OCR",
      showHeading: "Як SnipTen виглядає і працює насправді",
      showSub: "Усі зображення нижче — справжні знімки вікон SnipTen v1.0.16 на Windows 10, без намальованих макетів.",
      s1Title: "Редактор знімків, поворот, склейка «До/Після» й автоприховування PII",
      s1Body: "Виділяйте, масштабуйте й дублюйте об'єкти (Ctrl+D), повертайте й віддзеркалюйте полотно, автоматично обрізайте однотонні поля, склеюйте 2 знімки з відступом і підписами «До / Після», додавайте Spotlight, виноску-лупу, мітки 1-2-3 і водяний знак. Кнопка зі щитом через локальний OCR знаходить пошту, телефони й картки та перезаписує автозбережений файл.",
      hkDup: "Дублювати",
      hkBlur: "Розмиття",
      hkSpotlight: "Акцент",
      hkSteps: "Мітки 1, 2, 3",
      hkPan: "Переміщення",
      sVideoTitle: "Запис відео на GPU (NVENC / AMF / QSV) та вбудований NLE-відеоредактор",
      sVideoBody: "Модульний аддон (~32 МБ) встановлюється за бажанням, зберігаючи базовий додаток легким. Записуйте монітор (як у OBS), вікно чи область через DXGI ddagrab із GPU-кодуванням (авто-перехід на ЦП) та окремим балансом гучності системи й мікрофона (10–200%). NLE-редактор дозволяє різати ролик (S), переставляти фрагменти, масштабувати таймлайн до 8×, кадрувати, змінювати швидкість (0.5×–2×) і стискати під Telegram/Discord.",
      hkVideo: "Запис / Стоп",
      hkSplit: "Розрізати кліп",
      hkTimelineZoom: "Зум таймлайну 1×–8×",
      s2Title: "Гарний експорт для постів, GitHub і презентацій",
      s2Body: "Оформлення додає до скриншота градієнтний або прозорий фон, відступи, заокруглення кутів, м'яку тінь і пропорції (Авто, 16:9, 4:3, 1:1) з миттєвим плавним передпереглядом без затримок.",
      hkBeautify: "Відкрити оформлення",
      s3Title: "Прокручуваний скриншот, лінійка в пікселях і окремі лупа + HEX",
      s3Body: "Знімайте довгі сторінки, чати й документи цілком через автопрокрутку зі склейкою. Вимірюйте відстані в пікселях та підганяйте рамку стрілками по 1 px. Піксельна лупа (1.2×–26×) і піпетка HEX/RGB/HSL працюють незалежно одна від одної з налаштуванням моменту показу.",
      hkScroll: "Прокручуваний знімок",
      hkRuler: "Лінійка в редакторі",
      hkHex: "Копіювати HEX / RGB",
      hkLoupe: "Лупа і піпетка",
      s4Title: "Покращений офлайн-OCR, онлайн-переклад і читання QR-кодів",
      s4Body: "Розпізнавання тексту працює повністю офлайн через вбудований рушій Windows 10 із покращенням темних тем. Опціональний переклад на 12 мов надсилає текст в інтернет (Google Translate / MyMemory) — про це попереджає вікно OCR. Окремий QR-сканер зчитує посилання та Wi-Fi.",
      hkOcr: "Розпізнати текст",
      hkTranslate: "Перекласти",
      hkQr: "Зчитати QR-код",
      s5Title: "Налаштовуваний трей, категорії параметрів і пам'ять режимів",
      s5Body: "Параметри поділено на 7 розділів — включно з конструктором меню трея, запам'ятовуванням режимів та інструментів, 3 тихими звуками затвора (+ свій .wav), режимом «Не турбувати в іграх», будь-якими клавішами й експортом/імпортом у .json.",
      s6Title: "Універсальний інсталятор: пресети в 1 клік і запуск без .NET 8",
      s6Body: "Інсталятор працює на вбудованому .NET Framework 4.8 — відкривається на будь-якому ПК Windows 10/11 без .NET 8. На кроці 0 — вибір мови, на кроці 2 — готові пресети, імпорт settings.json, налаштування лупи/HEX і модуль відео. Повна збірка важить ~65 МБ, а компактний інсталятор (~7 МБ) сам встановить .NET 8 за потреби.",
      cmpHeading: "Чесне порівняння з Ножицями Windows 11, Lightshot і Windows 10",
      cmpSub: "Без прикрас: переваги SnipTen та чесні нюанси — запис відео й NLE-монтаж винесені в опціональний аддон (~32 МБ), щоб базовий додаток залишався ~7 МБ.",
      cmpColFeature: "Функція",
      cmpColWin11: "Ножиці Win 11",
      cmpColWin10: "Ножиці Win 10",
      cmpRowWin10: "Працює на Windows 10",
      cmpWin10Both: "Так (Win 10 і 11)",
      cmpOnlyWin11: "Ні (лише Win 11)",
      cmpRowMarkup: "Редактор: поворот, автообрізка, колаж «До/Після», Spotlight",
      cmpBothModes: "Повний редактор + колаж і трансформ",
      cmpWin11Markup: "Базовий редактор",
      cmpLightshotOnlyInline: "Лише базова розмітка",
      cmpWinOnlyEditor: "Базовий редактор",
      cmpRowVideo: "Запис відео на GPU, мікшер звуку та NLE-відеоредактор",
      cmpSniptenVideo: "Так — аддон (NVENC/AMF/QSV, NLE, звук)",
      cmpYesVideo: "Базовий запис (без NLE й мікшера)",
      cmpRowScrolling: "Прокручуваний скриншот довгих сторінок",
      cmpSniptenScrolling: "Так (автопрокрутка та склейка)",
      cmpRowOcr: "Офлайн-OCR і вбудований перекладач",
      cmpOcrTranslate: "OCR + переклад (12 мов)",
      cmpOnlyOcr: "Лише OCR",
      cmpRowPii: "Розмиття й автоприховування особистих даних",
      cmpSniptenPii: "Розмиття + авто (пошта, тел., картки)",
      cmpWin11Pii: "Авто (пошта й тел., чорний блок)",
      cmpRowQr: "Читання QR-кодів з екрана",
      cmpSniptenQr: "Так (посилання, текст, Wi-Fi)",
      cmpRowBeautify: "Гарний експорт (градієнт, відступи, тінь)",
      cmpRowLoupeRuler: "Незалежні зум-лупа, HEX-піпетка й лінійка в пікселях",
      cmpSniptenRuler: "Лупа (1.2×–26×) + HEX + вимір у px",
      cmpWin11Ruler: "Піпетка + лінійка для ліній",
      cmpWin10Ruler: "Лінійка для ліній",
      cmpRowPinSteps: "Мітки 1-2-3, виноска-лупа, закріплення поверх вікон і Drag & Drop",
      cmpRowTrayHist: "Конструктор трея, історія файлів і стиснення для чатів",
      cmpSniptenTrayHist: "Так (трей + історія + стиснення)",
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
      cmpSummary: "Коротко: Ножиці Windows 11 вбудовані в Win 11, але недоступні на Windows 10. SnipTen працює на Windows 10 і 11 (~6 МБ у треї), дає прокручуваний скриншот, автоприховування PII, колажі, гарний експорт, конструктор трея й опціональний аддон запису відео на GPU з NLE-монтажем (~32 МБ).",
      yes: "Так",
      no: "Ні",
      dlHeading: "Завантажити SnipTen для Windows",
      dlSub: "Універсальний інсталятор відкривається на будь-якій Windows 10/11 без .NET 8: на кроці 0 вибір мови, на кроці 2 — пресети, тема, клавіші, лупа/HEX, імпорт .json та опціональний відеоаддон.",
      dlInstallerLabel: "Інсталятор (все включено, без .NET)",
      dlStandaloneLabel: "Компактний інсталятор",
      dlPortableLabel: "Портативний .exe (без .NET)",
      dlReqLabel: "Вимоги:",
      dlReqText: "Windows 10 (1903+) або Windows 11 (x64). Повна (~65 МБ) й портативна версії не потребують",
      dlReqStandalone: "а компактний інсталятор (~7 МБ) сам встановить його з перевіркою SHA-512 за потреби.",
      stepsTitle: "Встановлення та перший знімок",
      step1Title: "Відкрийте SnipTenSetup і виберіть мову",
      step1Desc: "6 мов інтерфейсу одразу на кроці 0. Встановлення у папку користувача без прав адміністратора.",
      step2Title: "Оберіть пресет або налаштуйте деталі",
      step2Desc: "Задайте тему, клавіші, лупу/HEX, формати, імпорт .json і за бажанням модуль відео.",
      step3Title: "Натисніть PrintScreen",
      step3Desc: "Зробіть знімок — далі SnipTen тихо працює в треї (~6 МБ ОЗП) і перевіряє оновлення на GitHub.",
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
      pageTitle: "SnipTen — Schnelle Screenshots, GPU-Videoeditor, OCR & QR-Scanner für Windows 10",
      skipToContent: "Zum Inhalt springen",
      navFeatures: "Funktionen",
      navCompare: "Vergleich",
      navDownload: "Download",
      headerDownload: "Download",
      heroTitle: "Windows 10 Screenshots & Video ohne Ballast",
      heroLead: "SnipTen startet per PrintScreen, braucht ca. 6 MB im Infobereich und vereint einen vollen Editor mit Drehen, Vorher/Nachher-Collagen und OCR-Schwärzung, Scrolling-Aufnahme, Beautify-Export, Pixellineal, unabhängige Lupe & HEX-Pipette, Offline-OCR mit Übersetzer, QR-Scanner und modulares GPU-Video mit NLE-Editor.",
      ctaInstaller: "SnipTen laden (ohne .NET)",
      ctaPortable: "Portable .exe (ohne .NET)",
      heroMetaReq: "Kostenlos, Open Source auf GitHub, 6 Sprachen, universeller Installer ohne Admin-Rechte.",
      tabEditor: "Editor",
      tabVideo: "Video (NLE)",
      tabBeautify: "Beautify",
      tabRuler: "Lineal",
      tabOcr: "OCR",
      tabQr: "QR",
      tabTray: "Tray",
      capEditor: "Echter SnipTen v1.0.16 Editor: Markierungen, Detail-Lupe, Spotlight, Drehen & Auto-Beschnitt, Vorher/Nachher-Collage und 1-Klick-PII-Schutz.",
      capVideo: "Echter SnipTen NLE-Videoeditor: Filmstreifen, Schneiden & Umsortieren, 1×–8× Timeline-Zoom, Bildausschnitt, 0.5×–2× Tempo und Einzelbild-Export.",
      capBeautify: "Echtes Beautify-Fenster: Verlaufshintergrund, Innenabstand, abgerundete Ecken und weicher Schatten.",
      capRuler: "Echtes SnipTen-Pixellineal: misst Breite, Höhe und Diagonale pixelgenau.",
      capOcr: "Echtes OCR-Fenster: erkennt Text auf dunklen Oberflächen und übersetzt in 12 Sprachen.",
      capQr: "Echter QR-Scanner: liest QR-Codes direkt vom Bildschirm und öffnet Links sofort.",
      capTray: "Echtes anpassbares SnipTen-Tray-Menü: Schnellaufnahme, Scrolling, Video, Verlauf und Spielmodus.",
      clickToZoom: "Zum Vergrößern klicken",
      metricRam: "RAM im Hintergrund im Infobereich",
      metricModes: "Aufnahmemodi: Bereich, Fenster, Bildschirm, Freihand, Scrolling, Lineal, Video",
      metricFormats: "Exportformate: PNG, JPEG, PDF, ICO, TIFF, BMP, GIF",
      metricLangs: "UI-Sprachen und 12 Übersetzungssprachen im OCR-Fenster",
      showHeading: "Wie SnipTen wirklich aussieht und arbeitet",
      showSub: "Alle Bilder unten sind echte Aufnahmen von SnipTen v1.0.16 unter Windows 10 – keine Mockups.",
      s1Title: "Voller Editor, Drehen, Vorher/Nachher-Collage & OCR-Datenschutz",
      s1Body: "Objekte markieren, skalieren und duplizieren (Strg+D), Bild drehen oder spiegeln, einfarbige Ränder automatisch entfernen, zwei Screenshots mit Abstand und „Vorher / Nachher“-Badges kombinieren, Spotlight, Detail-Lupe, Schritte 1-2-3 und Wasserzeichen nutzen. Der Schild-Button schwärzt E-Mails, Telefon- und Kartennummern lokal per OCR.",
      hkDup: "Duplizieren",
      hkBlur: "Verwischen",
      hkSpotlight: "Spotlight",
      hkSteps: "Schritte 1, 2, 3",
      hkPan: "Verschieben",
      sVideoTitle: "GPU-Videoaufnahme (NVENC / AMF / QSV) & integrierter NLE-Editor",
      sVideoBody: "Das optionale ~32-MB-Add-on hält die Basis-App schlank. Nimm Bildschirm (wie OBS), Fenster oder Bereich per DXGI ddagrab mit GPU-Encoding (Auto-CPU-Fallback) und getrennter System-/Mikrofon-Lautstärke (10–200 %) auf. Der NLE-Editor schneidet Clips (S), sortiert per Drag & Drop, zoomt bis 8×, beschneidet das Bild, ändert die Geschwindigkeit (0.5×–2×) und komprimiert für Telegram/Discord.",
      hkVideo: "Aufnahme / Stopp",
      hkSplit: "Clip teilen",
      hkTimelineZoom: "Timeline-Zoom 1×–8×",
      s2Title: "Beautify-Export für Beiträge, GitHub und Folien",
      s2Body: "Rahme jeden Screenshot mit Verlauf oder Transparenz, Abstand, Eckenradius, Schatten und Seitenverhältnis (Auto, 16:9, 4:3, 1:1) – mit flüssiger Echtzeit-Vorschau ohne Ruckeln.",
      hkBeautify: "Beautify öffnen",
      s3Title: "Scrolling-Screenshot, Pixellineal & getrennte Lupe + HEX-Pipette",
      s3Body: "Nimm lange Seiten und Chats automatisch per Scrolling-Capture auf. Miss Abstände pixelgenau und justiere Rahmen per Pfeiltasten um 1 px. Pixellupe (1.2×–26×) und HEX/RGB/HSL-Pipette lassen sich komplett unabhängig schalten.",
      hkScroll: "Scrolling-Aufnahme",
      hkRuler: "Lineal im Editor",
      hkHex: "HEX / RGB kopieren",
      hkLoupe: "Lupe & Pipette",
      s4Title: "Verbesserte Offline-OCR mit Übersetzer & QR-Scanner",
      s4Body: "OCR läuft komplett offline über Windows 10 (mit Dunkelmodus-Optimierung). Die optionale Übersetzung in 12 Sprachen sendet Text ins Internet (Google Translate / MyMemory) – ein Hinweis erscheint direkt im OCR-Fenster. Der QR-Scanner liest Links und WLAN-Daten.",
      hkOcr: "Text erkennen",
      hkTranslate: "Übersetzen",
      hkQr: "QR-Code lesen",
      s5Title: "Anpassbares Tray-Menü, klare Kategorien & Modus-Speicher",
      s5Body: "7 übersichtliche Kategorien inkl. Tray-Baukasten (unnötige Einträge ausblenden, Linksklick wählen), flexiblem Modus- und Werkzeug-Speicher, 3 ruhigen Auslösertönen (+ eigene .wav), Spiel-DND, freien Tastenkürzeln und JSON-Export/Import.",
      s6Title: "Universeller Installer: 1-Klick-Presets & Start ohne .NET 8",
      s6Body: "Läuft auf dem integrierten .NET Framework 4.8 und startet auf jedem Windows-10/11-PC ohne installiertes .NET 8. Schritt 0 wählt die Sprache, Schritt 2 bietet 1-Klick-Presets, JSON-Import, Lupe/HEX und das Video-Add-on. Standalone ist ~65 MB groß; der ~7-MB-Installer lädt .NET 8 bei Bedarf automatisch (SHA-512 geprüft).",
      cmpHeading: "Ehrlicher Vergleich: Windows 11 Snipping Tool, Lightshot & Win 10",
      cmpSub: "Ohne Schönfärberei: Stärken von SnipTen und ehrliche Details – Videoaufnahme & NLE-Editor sind ein optionales ~32-MB-Add-on, damit die Basis-App ~7 MB bleibt.",
      cmpColFeature: "Funktion",
      cmpColWin11: "Snipping Win 11",
      cmpColWin10: "Snipping Win 10",
      cmpRowWin10: "Läuft unter Windows 10",
      cmpWin10Both: "Ja (Win 10 & 11)",
      cmpOnlyWin11: "Nein (nur Win 11)",
      cmpRowMarkup: "Editor: Drehen, Auto-Beschnitt, Vorher/Nachher, Spotlight",
      cmpBothModes: "Voller Editor + Collage & Transform",
      cmpWin11Markup: "Basis-Editor",
      cmpLightshotOnlyInline: "Nur Basis-Markup",
      cmpWinOnlyEditor: "Basis-Editor",
      cmpRowVideo: "GPU-Videoaufnahme, Audiomixer & NLE-Videoeditor",
      cmpSniptenVideo: "Ja — Add-on (NVENC/AMF/QSV, NLE, Mixer)",
      cmpYesVideo: "Basis-Aufnahme (ohne NLE/Mixer)",
      cmpRowScrolling: "Scrolling-Screenshot langer Seiten",
      cmpSniptenScrolling: "Ja (Auto-Scroll & Zusammenfügen)",
      cmpRowOcr: "Offline-OCR & integrierter Übersetzer",
      cmpOcrTranslate: "OCR + Übersetzer (12 Spr.)",
      cmpOnlyOcr: "Nur OCR",
      cmpRowPii: "Weichzeichner & Auto-Schwärzung sensibler Daten",
      cmpSniptenPii: "Blur + Auto (Mail, Tel., Karten)",
      cmpWin11Pii: "Auto (Mail & Tel., schwarzer Balken)",
      cmpRowQr: "QR-Codes vom Bildschirm lesen",
      cmpSniptenQr: "Ja (Links, Text, WLAN)",
      cmpRowBeautify: "Beautify-Export (Verlauf, Abstand, Schatten)",
      cmpRowLoupeRuler: "Unabhängige Zoom-Lupe, HEX-Pipette & Pixellineal",
      cmpSniptenRuler: "Lupe (1.2×–26×) + HEX + px-Messung",
      cmpWin11Ruler: "Pipette + Zeichenlineal",
      cmpWin10Ruler: "Zeichenlineal",
      cmpRowPinSteps: "Nummern 1-2-3, Detail-Lupe, Anpinnen & Drag & Drop",
      cmpRowTrayHist: "Tray-Baukasten, Verlauf & Chat-Komprimierung",
      cmpSniptenTrayHist: "Ja (Tray + Verlauf + Komprimieren)",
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
      cmpSummary: "Kurz gesagt: Das Windows 11 Snipping Tool fehlt unter Windows 10. SnipTen läuft auf Win 10 & 11 mit ~6 MB RAM im Tray, Scrolling-Capture, OCR-Datenschutz, Collagen, Beautify-Export, Tray-Baukasten und optionalem GPU-Video-Add-on mit NLE-Editor (~32 MB).",
      yes: "Ja",
      no: "Nein",
      dlHeading: "SnipTen für Windows herunterladen",
      dlSub: "Der universelle Installer läuft auf jedem Windows-10/11-PC ohne .NET 8: Sprachwahl in Schritt 0, 1-Klick-Presets, JSON-Import und optionales Video-Add-on in Schritt 2.",
      dlInstallerLabel: "Installer (All-in-One, ohne .NET)",
      dlStandaloneLabel: "Kompakt-Installer",
      dlPortableLabel: "Portable .exe (ohne .NET)",
      dlReqLabel: "Systemanforderungen:",
      dlReqText: "Windows 10 (1903+) oder Windows 11 (x64). Standalone (~65 MB) & Portable brauchen kein",
      dlReqStandalone: "und der ~7-MB-Installer lädt es bei Bedarf automatisch (SHA-512 geprüft).",
      stepsTitle: "Installation & erster Screenshot",
      step1Title: "SnipTenSetup starten & Sprache wählen",
      step1Desc: "6 Sprachen direkt in Schritt 0. Installation im Benutzerordner ohne Admin-Rechte.",
      step2Title: "Preset wählen oder Optionen anpassen",
      step2Desc: "Design, Tastenkürzel, Lupe/HEX, Formate, JSON-Import und optional Videoaufnahme wählen.",
      step3Title: "PrintScreen drücken",
      step3Desc: "Ersten Screenshot aufnehmen – SnipTen bleibt leise im Tray (~6 MB RAM) und prüft GitHub-Updates.",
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
      pageTitle: "SnipTen — Capturas rápidas, edición de vídeo GPU, OCR y QR para Windows 10",
      skipToContent: "Ir al contenido",
      navFeatures: "Funciones",
      navCompare: "Comparativa",
      navDownload: "Descargar",
      headerDownload: "Descargar",
      heroTitle: "Capturas y vídeo en Windows 10 sin peso extra",
      heroLead: "SnipTen se abre con PrintScreen, ocupa unos 6 MB en la bandeja y reúne editor completo con giro, collages «Antes/Después» y ocultación por OCR, captura con desplazamiento, exportación estilizada, regla, lupa y cuentagotas HEX independientes, OCR con traductor, lector QR y grabación de vídeo en GPU con editor NLE.",
      ctaInstaller: "Descargar SnipTen (sin .NET)",
      ctaPortable: ".exe portátil (sin .NET)",
      heroMetaReq: "Gratis, código abierto en GitHub, 6 idiomas, instalador universal para cualquier Windows 10/11 sin permisos de administrador.",
      tabEditor: "Editor",
      tabVideo: "Vídeo (NLE)",
      tabBeautify: "Estilo",
      tabRuler: "Regla",
      tabOcr: "OCR",
      tabQr: "QR",
      tabTray: "Bandeja",
      capEditor: "Editor real de SnipTen v1.0.16: anotación, lupa de detalle, foco Spotlight, girar/recortar bordes, collage «Antes/Después» y privacidad OCR.",
      capVideo: "Editor NLE real de SnipTen: tira de fotogramas, dividir y reordenar clips, zoom 1×–8× en línea de tiempo, recorte, velocidad 0.5×–2× y exportar fotograma.",
      capBeautify: "Ventana real de exportación estilizada: fondo degradado, margen, esquinas redondeadas y sombra suave.",
      capRuler: "Regla real de SnipTen: mide ancho, alto y diagonal en píxeles exactos.",
      capOcr: "Ventana real de OCR: reconocimiento en temas oscuros y traducción a 12 idiomas.",
      capQr: "Lector QR real: decodifica códigos QR desde la pantalla y abre enlaces al instante.",
      capTray: "Menú real personalizable de la bandeja de SnipTen: captura rápida, desplazamiento, vídeo, historial y modo juegos.",
      clickToZoom: "Haz clic para ampliar",
      metricRam: "RAM en segundo plano en la bandeja del sistema",
      metricModes: "modos de captura: región, ventana, pantalla, libre, desplazamiento, regla, vídeo",
      metricFormats: "formatos de exportación: PNG, JPEG, PDF, ICO, TIFF, BMP, GIF",
      metricLangs: "idiomas de interfaz y 12 idiomas de traducción en OCR",
      showHeading: "Cómo se ve y funciona SnipTen en realidad",
      showSub: "Todas las imágenes son capturas reales de SnipTen v1.0.16 en Windows 10, sin maquetas falsas.",
      s1Title: "Editor completo, giro, collage «Antes/Después» y ocultación PII",
      s1Body: "Selecciona, redimensiona y duplica anotaciones (Ctrl+D), gira o voltea el lienzo, recorta bordes sólidos automáticamente, une dos capturas con espacio y etiquetas «Antes / Después», usa Spotlight, lupa de detalle, pasos 1-2-3 y marca de agua. El escudo oculta correos, teléfonos y tarjetas por OCR local.",
      hkDup: "Duplicar",
      hkBlur: "Desenfoque",
      hkSpotlight: "Foco",
      hkSteps: "Pasos 1, 2, 3",
      hkPan: "Desplazar",
      sVideoTitle: "Grabación de vídeo en GPU (NVENC / AMF / QSV) y editor NLE",
      sVideoBody: "El complemento modular (~32 MB) se instala en 1 clic manteniendo ligera la app base. Graba monitor (estilo OBS), ventana o región con DXGI ddagrab, codificación GPU (con respaldo CPU) y volumen independiente de sistema y micrófono (10–200%). Divide (S), reordena clips, haz zoom hasta 8×, recorta el cuadro, cambia la velocidad (0.5×–2×) y comprime para Telegram/Discord.",
      hkVideo: "Grabar / Parar",
      hkSplit: "Dividir clip",
      hkTimelineZoom: "Zoom 1×–8×",
      s2Title: "Exportación estilizada para publicaciones, GitHub y presentaciones",
      s2Body: "Envuelve cualquier captura con degradado o fondo transparente, margen, esquinas redondeadas, sombra y proporción (Auto, 16:9, 4:3, 1:1) con vista previa instantánea y fluida sin lag.",
      hkBeautify: "Abrir exportación",
      s3Title: "Captura con desplazamiento, regla en píxeles y lupa + HEX separados",
      s3Body: "Captura páginas largas y chats completos mediante desplazamiento automático. Mide píxeles exactos y ajusta marcos 1 px con las flechas. La lupa (1.2×–26×) y el cuentagotas HEX/RGB/HSL funcionan de forma totalmente independiente.",
      hkScroll: "Captura larga",
      hkRuler: "Regla en editor",
      hkHex: "Copiar HEX / RGB",
      hkLoupe: "Lupa y color",
      s4Title: "OCR sin conexión mejorado con traductor y lector QR",
      s4Body: "El OCR funciona 100 % sin conexión mediante Windows 10 con mejora de temas oscuros. La traducción opcional a 12 idiomas envía el texto por internet (Google Translate / MyMemory), con aviso claro en la ventana OCR. El lector QR extrae enlaces y Wi-Fi.",
      hkOcr: "Reconocer texto",
      hkTranslate: "Traducir",
      hkQr: "Leer QR",
      s5Title: "Bandeja personalizable, ajustes por categorías y memoria de modos",
      s5Body: "Ajustes en 7 secciones: constructor del menú de bandeja, memoria de modos y herramientas, 3 sonidos suaves de obturador (+ .wav propio), modo No molestar en juegos, cualquier atajo de teclado y exportación/importación JSON.",
      s6Title: "Instalador universal: preajustes en 1 clic y sin .NET 8 previo",
      s6Body: "Basado en .NET Framework 4.8 integrado en Windows, funciona en cualquier PC con Windows 10/11 incluso sin .NET 8. Elige idioma en el paso 0, aplica preajustes o importa settings.json en el paso 2. La versión completa pesa ~65 MB y la compacta (~7 MB) instala .NET 8 automáticamente si falta.",
      cmpHeading: "Comparativa honesta: Recortes de Windows 11, Lightshot y Win 10",
      cmpSub: "Sin exageraciones: ventajas de SnipTen y detalles reales — el vídeo y editor NLE son un complemento opcional de ~32 MB para mantener la app base en ~7 MB.",
      cmpColFeature: "Función",
      cmpColWin11: "Recortes Win 11",
      cmpColWin10: "Recortes Win 10",
      cmpRowWin10: "Funciona en Windows 10",
      cmpWin10Both: "Sí (Win 10 y 11)",
      cmpOnlyWin11: "No (solo Win 11)",
      cmpRowMarkup: "Editor: girar, autorrecorte, collage «Antes/Después», Spotlight",
      cmpBothModes: "Editor completo + collage y giro",
      cmpWin11Markup: "Editor básico",
      cmpLightshotOnlyInline: "Solo anotación básica",
      cmpWinOnlyEditor: "Editor básico",
      cmpRowVideo: "Grabación GPU, mezclador de audio y editor de vídeo NLE",
      cmpSniptenVideo: "Sí — complemento (NVENC/AMF/QSV, NLE)",
      cmpYesVideo: "Grabación básica (sin NLE ni mezclador)",
      cmpRowScrolling: "Captura con desplazamiento de páginas largas",
      cmpSniptenScrolling: "Sí (desplazamiento automático)",
      cmpRowOcr: "OCR sin conexión y traductor integrado",
      cmpOcrTranslate: "OCR + traductor (12 id.)",
      cmpOnlyOcr: "Solo OCR",
      cmpRowPii: "Desenfoque y ocultación automática de datos",
      cmpSniptenPii: "Desenfoque + auto (correo, tel., tarjetas)",
      cmpWin11Pii: "Auto (correo y tel., barra negra)",
      cmpRowQr: "Lector de códigos QR en pantalla",
      cmpSniptenQr: "Sí (enlaces, texto, Wi-Fi)",
      cmpRowBeautify: "Exportación estilizada (degradado, margen, sombra)",
      cmpRowLoupeRuler: "Lupa independiente, cuentagotas HEX y regla en px",
      cmpSniptenRuler: "Lupa (1.2×–26×) + HEX + regla px",
      cmpWin11Ruler: "Cuentagotas + regla de dibujo",
      cmpWin10Ruler: "Regla de dibujo",
      cmpRowPinSteps: "Pasos 1-2-3, lupa de detalle, fijar encima y arrastrar",
      cmpRowTrayHist: "Bandeja a medida, historial y compresión para chats",
      cmpSniptenTrayHist: "Sí (bandeja + historial + compresión)",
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
      cmpSummary: "En resumen: Recortes de Win 11 no existe en Windows 10. SnipTen funciona en Windows 10 y 11 (~6 MB en bandeja) con captura larga, ocultación PII, collages, exportación estilizada, bandeja personalizable y complemento opcional de vídeo GPU + editor NLE (~32 MB).",
      yes: "Sí",
      no: "No",
      dlHeading: "Descargar SnipTen para Windows",
      dlSub: "El instalador universal funciona en cualquier Windows 10/11 sin .NET 8: idioma en paso 0, preajustes, importación JSON y módulo de vídeo opcional en paso 2.",
      dlInstallerLabel: "Instalador completo (sin .NET)",
      dlStandaloneLabel: "Instalador compacto",
      dlPortableLabel: ".exe portátil (sin .NET)",
      dlReqLabel: "Requisitos:",
      dlReqText: "Windows 10 (1903+) o Windows 11 (x64). Las versiones completas (~65 MB) no requieren",
      dlReqStandalone: "y el instalador compacto (~7 MB) lo instala automáticamente (verificado SHA-512) si falta.",
      stepsTitle: "Instalación y primera captura",
      step1Title: "Abre SnipTenSetup y elige idioma",
      step1Desc: "6 idiomas desde el paso 0. Se instala en tu carpeta de usuario sin UAC.",
      step2Title: "Elige un preajuste o personaliza",
      step2Desc: "Configura tema, atajos, lupa/HEX, formatos, importación JSON y vídeo opcional.",
      step3Title: "Pulsa PrintScreen",
      step3Desc: "Haz tu primera captura — SnipTen queda en la bandeja (~6 MB RAM) y comprueba actualizaciones.",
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
      pageTitle: "SnipTen — Captures rapides, montage vidéo GPU, OCR et QR pour Windows 10",
      skipToContent: "Aller au contenu",
      navFeatures: "Fonctions",
      navCompare: "Comparatif",
      navDownload: "Télécharger",
      headerDownload: "Télécharger",
      heroTitle: "Captures et vidéo sur Windows 10 sans surcharge",
      heroLead: "SnipTen se lance avec PrintScreen, n'occupe qu'environ 6 Mo en zone de notification et réunit un éditeur complet avec rotation, collages « Avant/Après » et masquage OCR, capture défilante, export soigné, règle, loupe et pipette HEX indépendantes, OCR avec traduction, lecteur QR et enregistrement vidéo GPU avec éditeur NLE.",
      ctaInstaller: "Télécharger SnipTen (sans .NET)",
      ctaPortable: ".exe portable (sans .NET)",
      heroMetaReq: "Gratuit, open source sur GitHub, 6 langues, installeur universel compatible avec tout PC Windows 10/11 sans droits admin.",
      tabEditor: "Éditeur",
      tabVideo: "Vidéo (NLE)",
      tabBeautify: "Export",
      tabRuler: "Règle",
      tabOcr: "OCR",
      tabQr: "QR",
      tabTray: "Zone notif",
      capEditor: "Vrai éditeur SnipTen v1.0.16 : annotation, loupe de détail, Spotlight, rotation/rognage auto, collage « Avant/Après » et masquage PII.",
      capVideo: "Vrai éditeur vidéo NLE SnipTen : pellicule, découpe et réorganisation, zoom timeline 1×–8×, recadrage, vitesse 0.5×–2× et extraction d'image.",
      capBeautify: "Vraie fenêtre Export soigné : fond dégradé, marges, coins arrondis et ombre douce.",
      capRuler: "Vraie règle SnipTen : mesure largeur, hauteur et diagonale au pixel près.",
      capOcr: "Vraie fenêtre OCR : reconnaissance sur thème sombre et traduction en 12 langues.",
      capQr: "Vrai lecteur QR : décode un QR à l'écran et ouvre le lien en un clic.",
      capTray: "Vrai menu personnalisable de SnipTen : capture, défilement, vidéo, historique et mode jeux.",
      clickToZoom: "Cliquer pour agrandir",
      metricRam: "de RAM en arrière-plan dans la barre des tâches",
      metricModes: "modes de capture : zone, fenêtre, écran, libre, défilement, règle, vidéo",
      metricFormats: "formats d'export : PNG, JPEG, PDF, ICO, TIFF, BMP, GIF",
      metricLangs: "langues d'interface et 12 langues de traduction OCR",
      showHeading: "À quoi ressemble vraiment SnipTen",
      showSub: "Toutes les images ci-dessous sont de vraies captures de SnipTen v1.0.16 sur Windows 10 — sans maquettes.",
      s1Title: "Éditeur complet, rotation, collage « Avant/Après » et masquage PII",
      s1Body: "Sélectionnez, redimensionnez et dupliquez les annotations (Ctrl+D), pivotez ou retournez l'image, rognez automatiquement les bordures unies, assemblez 2 captures avec espace et badges « Avant / Après », utilisez Spotlight, la loupe de détail, les pastilles 1-2-3 et les filigranes. Le bouclier masque e-mails, téléphones et cartes par OCR local.",
      hkDup: "Dupliquer",
      hkBlur: "Floutage",
      hkSpotlight: "Projecteur",
      hkSteps: "Étapes 1, 2, 3",
      hkPan: "Déplacer",
      sVideoTitle: "Enregistrement vidéo GPU (NVENC / AMF / QSV) et éditeur NLE",
      sVideoBody: "Le module optionnel (~32 Mo) garde l'application de base légère. Enregistrez un écran (façon OBS), une fenêtre ou une zone via DXGI ddagrab avec encodage GPU (repli CPU auto) et balance volume système / micro (10–200 %). L'éditeur NLE coupe (S), réorganise les clips, zoome la timeline jusqu'à 8×, recadre, ajuste la vitesse (0.5×–2×) et compresse pour Telegram/Discord.",
      hkVideo: "Enregistrer / Stop",
      hkSplit: "Couper le clip",
      hkTimelineZoom: "Zoom timeline 1×–8×",
      s2Title: "Export soigné pour posts, GitHub et présentations",
      s2Body: "Encadrez vos captures avec un fond dégradé ou transparent, des marges, des coins arrondis, une ombre et un ratio (Auto, 16:9, 4:3, 1:1) avec un aperçu instantané et fluide sans latence.",
      hkBeautify: "Ouvrir l'export soigné",
      s3Title: "Capture défilante, règle en pixels et loupe + HEX indépendants",
      s3Body: "Capturez de longues pages et discussions entières par défilement automatique. Mesurez au pixel près et ajustez le cadre à 1 px aux flèches. La loupe (1.2×–26×) et la pipette HEX/RGB/HSL s'activent séparément.",
      hkScroll: "Capture défilante",
      hkRuler: "Règle éditeur",
      hkHex: "Copier HEX / RGB",
      hkLoupe: "Loupe et pipette",
      s4Title: "OCR hors ligne amélioré avec traduction et lecteur QR",
      s4Body: "L'OCR fonctionne 100 % hors ligne via Windows 10 avec optimisation mode sombre. La traduction optionnelle (12 langues) envoie le texte sur Internet (Google Translate / MyMemory), indiqué dans la fenêtre OCR. Le lecteur QR extrait liens et Wi-Fi.",
      hkOcr: "Reconnaître le texte",
      hkTranslate: "Traduire",
      hkQr: "Lire un QR",
      s5Title: "Menu tray personnalisable, réglages clairs et mémoire des modes",
      s5Body: "7 catégories claires dont un constructeur de menu tray, la mémorisation des modes et outils, 3 sons d'obturateur discrets (+ .wav perso), le mode Ne pas déranger en jeu, les raccourcis libres et l'export/import JSON.",
      s6Title: "Installeur universel : préréglages 1 clic et sans .NET 8 requis",
      s6Body: "Propulsé par .NET Framework 4.8 intégré à Windows, il démarre sur tout PC Windows 10/11 même sans .NET 8. Langue dès l'étape 0, préréglages 1 clic, import JSON et module vidéo optionnel à l'étape 2. Version autonome ~65 Mo ; version compacte (~7 Mo) installant .NET 8 automatiquement si besoin.",
      cmpHeading: "Comparatif honnête : Outil Capture Win 11, Lightshot et Win 10",
      cmpSub: "Sans détour : atouts de SnipTen et détails honnêtes — la vidéo GPU et l'éditeur NLE sont un module optionnel (~32 Mo) pour garder l'application de base à ~7 Mo.",
      cmpColFeature: "Fonction",
      cmpColWin11: "Capture Win 11",
      cmpColWin10: "Capture Win 10",
      cmpRowWin10: "Fonctionne sur Windows 10",
      cmpWin10Both: "Oui (Win 10 et 11)",
      cmpOnlyWin11: "Non (Win 11 seul)",
      cmpRowMarkup: "Éditeur : rotation, rognage auto, collage « Avant/Après », Spotlight",
      cmpBothModes: "Éditeur complet + collage & rotation",
      cmpWin11Markup: "Éditeur basique",
      cmpLightshotOnlyInline: "Annotation basique",
      cmpWinOnlyEditor: "Éditeur basique",
      cmpRowVideo: "Vidéo GPU, mixeur audio et éditeur vidéo NLE",
      cmpSniptenVideo: "Oui — module (NVENC/AMF/QSV, NLE)",
      cmpYesVideo: "Enregistrement basique (sans NLE)",
      cmpRowScrolling: "Capture défilante des longues pages",
      cmpSniptenScrolling: "Oui (défilement auto & assemblage)",
      cmpRowOcr: "OCR hors ligne et traducteur intégré",
      cmpOcrTranslate: "OCR + traduction (12 lang.)",
      cmpOnlyOcr: "OCR seul",
      cmpRowPii: "Floutage et masquage auto des données sensibles",
      cmpSniptenPii: "Flou + auto (e-mail, tél., cartes)",
      cmpWin11Pii: "Auto (e-mail & tél., barre noire)",
      cmpRowQr: "Lecteur de codes QR à l'écran",
      cmpSniptenQr: "Oui (liens, texte, Wi-Fi)",
      cmpRowBeautify: "Export soigné (dégradé, marges, ombre)",
      cmpRowLoupeRuler: "Loupe indépendante, pipette HEX et règle en pixels",
      cmpSniptenRuler: "Loupe (1.2×–26×) + HEX + mesure px",
      cmpWin11Ruler: "Pipette + règle de tracé",
      cmpWin10Ruler: "Règle de tracé",
      cmpRowPinSteps: "Étapes 1-2-3, loupe de détail, épinglage et glisser-déposer",
      cmpRowTrayHist: "Menu tray sur mesure, historique et compression chats",
      cmpSniptenTrayHist: "Oui (tray + historique + compression)",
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
      cmpSummary: "En bref : l'Outil Capture Win 11 est absent de Windows 10. SnipTen tourne sur Windows 10 et 11 (~6 Mo en veille) avec capture défilante, masquage PII, collages, export soigné, menu tray personnalisable et module vidéo GPU + éditeur NLE optionnel (~32 Mo).",
      yes: "Oui",
      no: "Non",
      dlHeading: "Télécharger SnipTen pour Windows",
      dlSub: "L'installeur universel fonctionne sur tout Windows 10/11 sans .NET 8 : langue à l'étape 0, préréglages, import JSON et module vidéo optionnel à l'étape 2.",
      dlInstallerLabel: "Installeur complet (sans .NET)",
      dlStandaloneLabel: "Installeur compact",
      dlPortableLabel: ".exe portable (sans .NET)",
      dlReqLabel: "Prérequis :",
      dlReqText: "Windows 10 (1903+) ou Windows 11 (x64). Les versions autonomes (~65 Mo) n'ont pas besoin de",
      dlReqStandalone: "et l'installeur compact (~7 Mo) l'installe automatiquement (vérifié SHA-512) si nécessaire.",
      stepsTitle: "Installation et première capture",
      step1Title: "Ouvrez SnipTenSetup et choisissez la langue",
      step1Desc: "6 langues dès l'étape 0. Installation dans votre dossier utilisateur sans UAC.",
      step2Title: "Choisissez un préréglage ou ajustez",
      step2Desc: "Réglez thème, raccourcis, loupe/HEX, formats, import JSON et module vidéo.",
      step3Title: "Appuyez sur PrintScreen",
      step3Desc: "Faites votre première capture — SnipTen reste discret (~6 Mo RAM) et vérifie les mises à jour GitHub.",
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

    const instSize = formatMb(releaseMeta.installerBytes) || `~65 ${dict.unitMb}`;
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
