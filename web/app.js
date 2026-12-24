(function () {
  "use strict";

  const REPO = "mozrg/SnipTen";
  const FALLBACK_VERSION = "1.0.0";
  const FALLBACK_INSTALLER = `https://github.com/${REPO}/releases/latest/download/SnipTenSetup.exe`;
  const FALLBACK_PORTABLE = `https://github.com/${REPO}/releases/latest/download/SnipTen.exe`;

  const I18N = {
    ru: {
      skipToContent: "Перейти к содержимому",
      navFeatures: "Возможности",
      navCompare: "Сравнение",
      navDownload: "Скачать",
      headerDownload: "Скачать",
      heroTitle: "Скриншоты на Windows 10 без лишнего груза",
      heroLead: "SnipTen запускается по PrintScreen, занимает около 5,9 МБ в трее и объединяет быструю разметку на экране, лупу с HEX-пипеткой, размытие паролей и распознавание текста с переводом.",
      ctaInstaller: "Скачать SnipTenSetup.exe",
      ctaPortable: "Портативный .exe",
      heroMetaReq: "Бесплатно, открытый код на GitHub, установка без прав администратора. Настройка прямо в установщике.",
      demoTabLoupe: "Лупа и HEX",
      demoTabMarkup: "Быстрая разметка",
      demoTabOcr: "OCR и перевод",
      demoHintLoupe: "Наведите на экран и нажмите C для копирования HEX",
      demoHintMarkup: "Включайте и выключайте слои разметки прямо на снимке",
      demoHintOcr: "Контрастная обработка тёмных интерфейсов и мгновенный перевод",
      layerBlur: "Скрыть пароль",
      layerArrow: "Стрелка",
      layerSteps: "Метки 1, 2",
      ocrDemoDetected: "Распознано (тёмная тема усилена)",
      ocrSourceHead: "Текст со снимка",
      ocrTargetHead: "Перевод",
      metricRam: "ОЗУ в фоне в системном трее",
      metricFormats: "форматов: PNG, JPEG, PDF, ICO, TIFF, BMP, GIF",
      metricTranslate: "языков мгновенного перевода после OCR",
      metricPrivacy: "облачных загрузок и навязчивой рекламы",
      featHeading: "Всё, что нужно от скриншотера каждый день",
      featSub: "Создан специально для Windows 10: привычная логика «Ножниц» из Windows 11, скорость разметки как в Lightshot и инструменты для работы с текстом и макетами.",
      f1Title: "Быстрая разметка прямо на экране и полный редактор",
      f1Body: "Выделите область, подправьте границы за 8 маркеров и сразу поставьте стрелку, текст, размытие паролей или нумерованные кружки 1, 2, 3 — без открытия отдельного окна. А если нужно приблизить холст, обрезать кадр или перемещаться с зажатым пробелом, перейдите в редактор одной кнопкой.",
      hkCapture: "Новый снимок",
      hkRepeat: "Повтор области",
      hkPan: "Панорамирование",
      f2Title: "Улучшенный офлайн-OCR и встроенный переводчик",
      f2Body: "SnipTen использует встроенный OCR Windows 10, но перед распознаванием автоматически увеличивает мелкие шрифты, добавляет отступы по краям и инвертирует тёмные темы в высококонтрастный вид. Текст можно сразу перевести прямо в окне результата.",
      hkOcr: "Распознать текст",
      hkTranslate: "Перевести результат",
      f3Title: "Лупа 11×11, пипетка HEX, закрепление окон и Drag-and-Drop",
      f3Body: "Во время выделения рядом с курсором видна пиксельная лупа и HEX-код цвета — нажмите C, чтобы скопировать его в буфер. Готовый снимок можно закрепить поверх всех окон с регулировкой прозрачности или перетащить мышкой прямо в Telegram, Discord и почту.",
      hkHex: "Копировать #HEX",
      hkLoupe: "Скрыть/показать лупу",
      hkPin: "Закрепить поверх окон",
      f4Title: "Настройка сразу в установщике и сохранение в несколько форматов",
      f4Body: "Установщик SnipTenSetup.exe позволяет ещё до первого запуска выбрать тему, язык, режим после выделения, горячие клавиши и нужные форматы сохранения — включая одновременный экспорт сразу в PNG и JPEG или PDF. Обновления приходят автоматически через GitHub Releases.",
      cmpHeading: "Почему SnipTen, а не Lightshot или стандартные Ножницы",
      cmpSub: "Честное сравнение базовых сценариев на Windows 10.",
      cmpColFeature: "Функция",
      cmpColWin10: "Ножницы Win 10",
      cmpRowMarkup: "Быстрая разметка сразу на экране",
      cmpRowBlur: "Размытие и пикселизация паролей",
      cmpRowOcr: "Офлайн-OCR + встроенный переводчик",
      cmpRowLoupe: "Лупа 11×11 и копирование HEX по клавише",
      cmpRowSteps: "Нумерованные метки 1, 2, 3 и закрепление окон",
      cmpRowMultiFmt: "Сохранение сразу в нескольких форматах (7 видов)",
      cmpRowDrag: "Перетаскивание в Telegram / Discord мышкой",
      cmpRowOpen: "Открытый исходный код и автообновления",
      yes: "Да",
      no: "Нет",
      noOnly3: "Только 3 формата",
      noClosed: "Закрытый код",
      noStore: "Microsoft Store",
      dlHeading: "Скачать SnipTen для Windows",
      dlSub: "Рекомендуем установщик: в нём можно сразу настроить тему, клавиши, режим работы и форматы сохранения. Права администратора не требуются.",
      dlInstallerLabel: "Скачать установщик SnipTenSetup.exe",
      dlPortableLabel: "Портативный SnipTen.exe",
      dlReqLabel: "Требования:",
      dlReqText: "Windows 10 (1903+) или Windows 11 (x64),",
      stepsTitle: "Запуск за 30 секунд",
      step1Title: "Откройте SnipTenSetup.exe",
      step1Desc: "Устанавливается в локальный профиль пользователя без окна UAC.",
      step2Title: "Настройте под себя на шаге 2",
      step2Desc: "Выберите режим после выделения (редактор или быстрая разметка), тему и форматы файлов.",
      step3Title: "Нажмите PrintScreen",
      step3Desc: "Сделайте первый снимок — дальше SnipTen тихо дежурит в трее и обновляется сам.",
      allReleases: "Все файлы и заметки о релизе на GitHub",
      footRepo: "Репозиторий GitHub",
      footReleases: "Релизы",
      footIssues: "Сообщить об ошибке",
      versionPrefix: "Версия",
      versionSuffix: "для Windows 10 и 11 (x64)",
      releasedOn: "Последний релиз:",
      hexCopied: "HEX скопирован:",
      unitMb: "МБ"
    },
    en: {
      skipToContent: "Skip to content",
      navFeatures: "Features",
      navCompare: "Compare",
      navDownload: "Download",
      headerDownload: "Download",
      heroTitle: "Windows 10 screenshots without the bloat",
      heroLead: "SnipTen triggers on PrintScreen, sits at ~5.9 MB in the system tray, and combines Lightshot-speed on-screen markup, an 11x11 HEX loupe, password pixelation, and offline OCR with translation.",
      ctaInstaller: "Download SnipTenSetup.exe",
      ctaPortable: "Portable .exe",
      heroMetaReq: "Free, open source on GitHub, no admin rights needed. Pre-configure settings right inside the installer.",
      demoTabLoupe: "Loupe & HEX",
      demoTabMarkup: "Quick Markup",
      demoTabOcr: "OCR & Translate",
      demoHintLoupe: "Move across the screen and press C to copy HEX",
      demoHintMarkup: "Toggle annotation layers directly on the captured region",
      demoHintOcr: "Dark-theme contrast boost for OCR plus instant translation",
      layerBlur: "Blur password",
      layerArrow: "Arrow",
      layerSteps: "Badges 1, 2",
      ocrDemoDetected: "Recognized (dark UI enhanced)",
      ocrSourceHead: "Captured text",
      ocrTargetHead: "Translation",
      metricRam: "RAM while idle in the system tray",
      metricFormats: "export formats: PNG, JPEG, PDF, ICO, TIFF, BMP, GIF",
      metricTranslate: "built-in translation languages after OCR",
      metricPrivacy: "forced cloud uploads or adware",
      featHeading: "Everything you want from a daily screenshot tool",
      featSub: "Built natively for Windows 10: the clean workflow of Windows 11 Snipping Tool, Lightshot-style inline markup, and utilities for text, colors, and guides.",
      f1Title: "On-screen quick markup and a full annotation editor",
      f1Body: "Select an area, fine-tune its 8 handles, and drop arrows, text, blurred passwords, or numbered step markers 1, 2, 3 right on screen. Need zoom, cropping, or Spacebar panning? Open the full editor in one click.",
      hkCapture: "New capture",
      hkRepeat: "Repeat last area",
      hkPan: "Pan canvas",
      f2Title: "Enhanced offline OCR and built-in translator",
      f2Body: "SnipTen runs Windows 10's local OCR engine, automatically upscaling small UI text, adding quiet margins, and inverting dark themes for clean recognition. Translate the extracted text right inside the same window.",
      hkOcr: "Recognize text",
      hkTranslate: "Translate result",
      f3Title: "11x11 pixel loupe, HEX picker, floating pins, and drag-out",
      f3Body: "Inspect zoomed pixels right next to the cursor and press C to copy the exact HEX color. Pin any capture on top of other windows with wheel opacity control, or drag screenshots straight into Telegram, Discord, or email.",
      hkHex: "Copy #HEX",
      hkLoupe: "Toggle loupe",
      hkPin: "Pin on top",
      f4Title: "Configure during setup and export to multiple formats at once",
      f4Body: "SnipTenSetup.exe lets you pick your theme, post-capture mode, hotkeys, and export formats before first launch—including simultaneous saving to PNG + JPEG or PDF. Updates arrive silently through GitHub Releases.",
      cmpHeading: "How SnipTen compares to Lightshot and Windows 10 Snipping Tool",
      cmpSub: "A straightforward breakdown of everyday screenshot workflows.",
      cmpColFeature: "Feature",
      cmpColWin10: "Win 10 Snipping",
      cmpRowMarkup: "Quick on-screen markup before copying",
      cmpRowBlur: "Blur and pixelate passwords or chats",
      cmpRowOcr: "Offline OCR + built-in translator",
      cmpRowLoupe: "11x11 pixel loupe & one-key HEX copy",
      cmpRowSteps: "Numbered step badges (1, 2, 3) & floating pins",
      cmpRowMultiFmt: "Save in multiple formats simultaneously (7 types)",
      cmpRowDrag: "Drag screenshot straight into Telegram / Discord",
      cmpRowOpen: "Open source & automatic updates",
      yes: "Yes",
      no: "No",
      noOnly3: "Only 3 formats",
      noClosed: "Closed source",
      noStore: "Microsoft Store",
      dlHeading: "Download SnipTen for Windows",
      dlSub: "The installer is recommended: configure theme, hotkeys, capture mode, and formats upfront. Installs per-user with no UAC prompt.",
      dlInstallerLabel: "Download SnipTenSetup.exe",
      dlPortableLabel: "Portable SnipTen.exe",
      dlReqLabel: "Requirements:",
      dlReqText: "Windows 10 (1903+) or Windows 11 (x64),",
      stepsTitle: "Up and running in 30 seconds",
      step1Title: "Run SnipTenSetup.exe",
      step1Desc: "Installs cleanly into your user profile with no administrator prompt.",
      step2Title: "Pre-configure on step 2",
      step2Desc: "Choose editor vs. quick markup mode, theme, shortcuts, and file formats.",
      step3Title: "Press PrintScreen",
      step3Desc: "Take your first capture—SnipTen stays quietly in the tray and keeps itself updated.",
      allReleases: "All release files & changelog on GitHub",
      footRepo: "GitHub Repository",
      footReleases: "Releases",
      footIssues: "Report an Issue",
      versionPrefix: "Version",
      versionSuffix: "for Windows 10 & 11 (x64)",
      releasedOn: "Latest release:",
      hexCopied: "HEX copied:",
      unitMb: "MB"
    }
  };

  let currentLang = localStorage.getItem("snipten_lang") || (navigator.language.toLowerCase().startsWith("ru") ? "ru" : "en");
  if (!I18N[currentLang]) currentLang = "ru";

  let currentTheme = localStorage.getItem("snipten_theme") ||
    (window.matchMedia && window.matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light");

  let releaseMeta = {
    version: FALLBACK_VERSION,
    publishedAt: null,
    installerUrl: FALLBACK_INSTALLER,
    installerBytes: null,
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
    const mb = (bytes / (1024 * 1024)).toFixed(1).replace(".", currentLang === "ru" ? "," : ".");
    return `${mb} ${I18N[currentLang].unitMb}`;
  }

  function renderReleaseMeta() {
    const dict = I18N[currentLang];
    const ver = releaseMeta.version.replace(/^v/i, "");

    const heroLabel = document.getElementById("heroReleaseLabel");
    if (heroLabel) heroLabel.textContent = `${dict.versionPrefix} ${ver} ${dict.versionSuffix}`;

    const dlBadge = document.getElementById("dlReleaseVersion");
    if (dlBadge) dlBadge.textContent = `SnipTen v${ver}`;

    const instSize = formatMb(releaseMeta.installerBytes) || (currentLang === "ru" ? "~7 МБ" : "~7 MB");
    const portSize = formatMb(releaseMeta.portableBytes) || (currentLang === "ru" ? "~26 МБ" : "~26 MB");

    const elHeroSize = document.getElementById("installerSizeBadge");
    const elDlSize = document.getElementById("dlInstallerSize");
    const elPortSize = document.getElementById("dlPortableSize");
    if (elHeroSize) elHeroSize.textContent = instSize;
    if (elDlSize) elDlSize.textContent = instSize;
    if (elPortSize) elPortSize.textContent = portSize;

    const btn1 = document.getElementById("primaryDownloadBtn");
    const btn2 = document.getElementById("dlInstallerBtn");
    const p1 = document.getElementById("portableQuickLink");
    const p2 = document.getElementById("dlPortableBtn");
    const relLink = document.getElementById("githubReleaseLink");

    if (btn1) btn1.href = releaseMeta.installerUrl;
    if (btn2) btn2.href = releaseMeta.installerUrl;
    if (p1) p1.href = releaseMeta.portableUrl;
    if (p2) p2.href = releaseMeta.portableUrl;
    if (relLink) relLink.href = releaseMeta.htmlUrl;

    const dateLine = document.getElementById("dlReleaseDateLine");
    if (dateLine && releaseMeta.publishedAt) {
      const d = new Date(releaseMeta.publishedAt);
      if (!isNaN(d.getTime())) {
        const formatted = d.toLocaleDateString(currentLang === "ru" ? "ru-RU" : "en-US", {
          year: "numeric", month: "long", day: "numeric"
        });
        dateLine.textContent = `${dict.releasedOn} v${ver} — ${formatted}`;
      }
    }
  }

  function applyLanguage(lang) {
    currentLang = I18N[lang] ? lang : "ru";
    document.documentElement.lang = currentLang;
    localStorage.setItem("snipten_lang", currentLang);

    const dict = I18N[currentLang];
    document.querySelectorAll("[data-i18n]").forEach((el) => {
      const key = el.getAttribute("data-i18n");
      if (dict[key]) el.textContent = dict[key];
    });

    const langBtn = document.getElementById("langToggle");
    if (langBtn) langBtn.textContent = currentLang === "ru" ? "EN" : "RU";

    updateStageHint();
    renderReleaseMeta();
  }

  // Fetch latest GitHub Release info cleanly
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
        const setupAsset = data.assets.find((a) => /SnipTenSetup\.exe$/i.test(a.name));
        const portableAsset = data.assets.find((a) => /^SnipTen\.exe$/i.test(a.name));
        if (setupAsset) {
          releaseMeta.installerUrl = setupAsset.browser_download_url;
          releaseMeta.installerBytes = setupAsset.size;
        }
        if (portableAsset) {
          releaseMeta.portableUrl = portableAsset.browser_download_url;
          releaseMeta.portableBytes = portableAsset.size;
        }
      }
      renderReleaseMeta();
    } catch {
      // Silently keep resilient fallback URLs
    }
  }

  /* ================= Interactive SnipTen Canvas Workbench ================= */
  const canvas = document.getElementById("demoCanvas");
  const ctx = canvas ? canvas.getContext("2d", { willReadFrequently: true }) : null;
  const loupeCanvas = document.getElementById("loupeCanvas");
  const loupeCtx = loupeCanvas ? loupeCanvas.getContext("2d") : null;
  const liveLoupe = document.getElementById("liveLoupe");
  const loupeSwatch = document.getElementById("loupeSwatch");
  const loupeHex = document.getElementById("loupeHex");
  const loupeCoords = document.getElementById("loupeCoords");
  const markupControls = document.getElementById("markupControls");
  const ocrDemoCard = document.getElementById("ocrDemoCard");
  const hexToast = document.getElementById("hexToast");
  const stageHint = document.getElementById("stageHint");

  let demoMode = "loupe"; // "loupe" | "markup" | "ocr"
  let activeHex = "#2F4BE0";
  let pointerX = 320;
  let pointerY = 192;
  let layers = { blur: true, arrow: true, steps: true };
  let toastTimer = null;

  // Offscreen clean desktop scene so loupe always reads real un-occluded desktop pixels
  const sceneCanvas = document.createElement("canvas");
  sceneCanvas.width = 640;
  sceneCanvas.height = 400;
  const sctx = sceneCanvas.getContext("2d", { willReadFrequently: true });

  function drawRoundedRect(c, x, y, w, h, r) {
    c.beginPath();
    c.moveTo(x + r, y);
    c.arcTo(x + w, y, x + w, y + h, r);
    c.arcTo(x + w, y + h, x, y + h, r);
    c.arcTo(x, y + h, x, y, r);
    c.arcTo(x, y, x + w, y, r);
    c.closePath();
  }

  function renderMockDesktopScene() {
    // Architectural dark desktop backdrop
    const grad = sctx.createLinearGradient(0, 0, 640, 400);
    grad.addColorStop(0, "#121725");
    grad.addColorStop(1, "#1C2438");
    sctx.fillStyle = grad;
    sctx.fillRect(0, 0, 640, 400);

    // Subtle geometric desktop accents
    sctx.fillStyle = "#2F4BE0";
    sctx.globalAlpha = 0.22;
    sctx.beginPath();
    sctx.arc(540, 74, 110, 0, Math.PI * 2);
    sctx.fill();
    sctx.fillStyle = "#FFC83D";
    sctx.globalAlpha = 0.14;
    sctx.beginPath();
    sctx.arc(96, 330, 96, 0, Math.PI * 2);
    sctx.fill();
    sctx.globalAlpha = 1;

    // Realistic app window (Deploy dashboard / code terminal)
    drawRoundedRect(sctx, 48, 36, 544, 314, 10);
    sctx.fillStyle = "#1B202C";
    sctx.fill();
    sctx.strokeStyle = "#313B52";
    sctx.lineWidth = 1;
    sctx.stroke();

    // Window Titlebar
    drawRoundedRect(sctx, 48, 36, 544, 34, 10);
    sctx.fillStyle = "#222836";
    sctx.fill();
    sctx.fillRect(48, 56, 544, 14);

    // Mini SnipTen icon & title
    drawRoundedRect(sctx, 64, 44, 18, 18, 4);
    sctx.fillStyle = "#2F4BE0";
    sctx.fill();
    sctx.strokeStyle = "#FFC83D";
    sctx.lineWidth = 2;
    sctx.beginPath();
    sctx.moveTo(69, 57);
    sctx.lineTo(77, 49);
    sctx.stroke();

    sctx.fillStyle = "#DCE3F5";
    sctx.font = "600 12px 'Golos Text', sans-serif";
    sctx.fillText("Release Console — SnipTen v1.0.0", 90, 57);

    // Window dots
    ["#47526B", "#47526B", "#E04C4C"].forEach((col, i) => {
      sctx.fillStyle = col;
      sctx.beginPath();
      sctx.arc(542 + i * 16, 53, 4.5, 0, Math.PI * 2);
      sctx.fill();
    });

    // Left sidebar inside window
    sctx.fillStyle = "#161A24";
    sctx.fillRect(49, 70, 128, 279);
    const navItems = ["Overview", "Deployments", "API Keys", "Build Log"];
    navItems.forEach((label, idx) => {
      const y = 90 + idx * 32;
      if (idx === 3) {
        drawRoundedRect(sctx, 59, y - 16, 108, 26, 6);
        sctx.fillStyle = "#2F4BE0";
        sctx.fill();
        sctx.fillStyle = "#FFFFFF";
      } else {
        sctx.fillStyle = "#8C98B3";
      }
      sctx.font = "500 12px 'Golos Text', sans-serif";
      sctx.fillText(label, 71, y + 1);
    });

    // Status pills on top of content pane
    const pills = [
      { x: 196, w: 112, bg: "#17332A", stroke: "#26A169", fg: "#6CE2A6", text: "RAM: 5.9 MB" },
      { x: 318, w: 122, bg: "#2B2717", stroke: "#FFC83D", fg: "#FFC83D", text: "7 Export Formats" },
      { x: 450, w: 122, bg: "#1B284A", stroke: "#568AFF", fg: "#8BB0FF", text: "Win10 / Win11" }
    ];
    pills.forEach((p) => {
      drawRoundedRect(sctx, p.x, 86, p.w, 28, 6);
      sctx.fillStyle = p.bg;
      sctx.fill();
      sctx.strokeStyle = p.stroke;
      sctx.lineWidth = 1;
      sctx.stroke();
      sctx.fillStyle = p.fg;
      sctx.font = "600 11.5px 'JetBrains Mono', monospace";
      sctx.fillText(p.text, p.x + 10, 104);
    });

    // Build output block (used by OCR demo too)
    drawRoundedRect(sctx, 196, 128, 376, 106, 8);
    sctx.fillStyle = "#121620";
    sctx.fill();
    sctx.strokeStyle = "#2A3348";
    sctx.stroke();

    sctx.font = "500 12.5px 'JetBrains Mono', monospace";
    sctx.fillStyle = "#6CE2A6";
    sctx.fillText("> Build succeeded in 1.84s.", 212, 155);
    sctx.fillStyle = "#DCE4F7";
    sctx.fillText("  0 warnings, 0 errors.", 212, 179);
    sctx.fillStyle = "#FFC83D";
    sctx.fillText("  Ready to publish v1.0.0.", 212, 203);

    // Sensitive API token row (for Blur/Pixelate demonstration!)
    drawRoundedRect(sctx, 196, 248, 376, 44, 8);
    sctx.fillStyle = "#222837";
    sctx.fill();
    sctx.strokeStyle = "#333D55";
    sctx.stroke();

    sctx.fillStyle = "#8D9AB5";
    sctx.font = "500 11.5px 'Golos Text', sans-serif";
    sctx.fillText("Secret Token:", 210, 274);

    sctx.fillStyle = "#FF8B8B";
    sctx.font = "600 12.5px 'JetBrains Mono', monospace";
    sctx.fillText("st_live_94kX82mQp19zR7", 300, 274);

    // Action button inside app
    drawRoundedRect(sctx, 476, 304, 96, 30, 6);
    sctx.fillStyle = "#2F4BE0";
    sctx.fill();
    sctx.fillStyle = "#FFFFFF";
    sctx.font = "600 12px 'Golos Text', sans-serif";
    sctx.fillText("Publish", 502, 323);

    // Windows 10 Taskbar strip
    sctx.fillStyle = "#0F131D";
    sctx.fillRect(0, 368, 640, 32);
    drawRoundedRect(sctx, 14, 375, 18, 18, 3);
    sctx.fillStyle = "#2F4BE0";
    sctx.fill();
    sctx.fillStyle = "#8A96B2";
    sctx.font = "500 11px 'JetBrains Mono', monospace";
    sctx.fillText("23:45", 588, 388);
  }

  function renderPixelatedRegion(x, y, w, h, block) {
    const img = sctx.getImageData(x, y, w, h);
    for (let by = 0; by < h; by += block) {
      for (let bx = 0; bx < w; bx += block) {
        const sx = Math.min(w - 1, bx + Math.floor(block / 2));
        const sy = Math.min(h - 1, by + Math.floor(block / 2));
        const idx = (sy * w + sx) * 4;
        ctx.fillStyle = `rgb(${img.data[idx]}, ${img.data[idx + 1]}, ${img.data[idx + 2]})`;
        ctx.fillRect(x + bx, y + by, Math.min(block, w - bx), Math.min(block, h - by));
      }
    }
  }

  function drawStepBadge(x, y, num) {
    ctx.beginPath();
    ctx.arc(x, y, 13, 0, Math.PI * 2);
    ctx.fillStyle = "#EF4444";
    ctx.fill();
    ctx.lineWidth = 2;
    ctx.strokeStyle = "#FFFFFF";
    ctx.stroke();

    ctx.fillStyle = "#FFFFFF";
    ctx.font = "700 13px 'Space Grotesk', sans-serif";
    ctx.textAlign = "center";
    ctx.textBaseline = "middle";
    ctx.fillText(String(num), x, y + 0.5);
    ctx.textAlign = "left";
    ctx.textBaseline = "alphabetic";
  }

  function drawArrow(x1, y1, x2, y2) {
    const angle = Math.atan2(y2 - y1, x2 - x1);
    const head = 13;
    ctx.strokeStyle = "#FFC83D";
    ctx.fillStyle = "#FFC83D";
    ctx.lineWidth = 3.5;
    ctx.lineCap = "round";

    ctx.beginPath();
    ctx.moveTo(x1, y1);
    ctx.lineTo(x2 - Math.cos(angle) * 6, y2 - Math.sin(angle) * 6);
    ctx.stroke();

    ctx.beginPath();
    ctx.moveTo(x2, y2);
    ctx.lineTo(x2 - head * Math.cos(angle - Math.PI / 6), y2 - head * Math.sin(angle - Math.PI / 6));
    ctx.lineTo(x2 - head * Math.cos(angle + Math.PI / 6), y2 - head * Math.sin(angle + Math.PI / 6));
    ctx.closePath();
    ctx.fill();
  }

  function renderDemoFrame() {
    if (!ctx) return;

    // 1. Draw base mock desktop
    ctx.drawImage(sceneCanvas, 0, 0);

    // Selection rectangle for visual authenticity
    const sel = demoMode === "ocr"
      ? { x: 190, y: 122, w: 388, h: 118 }
      : { x: 184, y: 78, w: 400, h: 266 };

    // 2. Dim outside selection (SnipTen capture overlay veil)
    ctx.fillStyle = "rgba(8, 11, 18, 0.56)";
    ctx.fillRect(0, 0, 640, sel.y);
    ctx.fillRect(0, sel.y + sel.h, 640, 400 - (sel.y + sel.h));
    ctx.fillRect(0, sel.y, sel.x, sel.h);
    ctx.fillRect(sel.x + sel.w, sel.y, 640 - (sel.x + sel.w), sel.h);

    // 3. Mode-specific annotations inside capture frame
    if (demoMode === "markup") {
      if (layers.blur) {
        renderPixelatedRegion(294, 256, 200, 28, 7);
      }
      if (layers.arrow) {
        drawArrow(402, 319, 469, 319);
      }
      if (layers.steps) {
        drawStepBadge(204, 136, 1);
        drawStepBadge(484, 304, 2);
      }
    }

    // 4. Crisp selection border + 8 resize handles
    ctx.strokeStyle = demoMode === "ocr" ? "#60CDFF" : "#FFFFFF";
    ctx.lineWidth = 1.5;
    ctx.strokeRect(sel.x + 0.5, sel.y + 0.5, sel.w - 1, sel.h - 1);

    const handles = [
      [sel.x, sel.y], [sel.x + sel.w / 2, sel.y], [sel.x + sel.w, sel.y],
      [sel.x, sel.y + sel.h / 2], [sel.x + sel.w, sel.y + sel.h / 2],
      [sel.x, sel.y + sel.h], [sel.x + sel.w / 2, sel.y + sel.h], [sel.x + sel.w, sel.y + sel.h]
    ];
    handles.forEach(([hx, hy]) => {
      ctx.fillStyle = "#FFFFFF";
      ctx.strokeStyle = "#2F4BE0";
      ctx.lineWidth = 1.5;
      ctx.fillRect(hx - 3.5, hy - 3.5, 7, 7);
      ctx.strokeRect(hx - 3.5, hy - 3.5, 7, 7);
    });

    // Size pill badge cleanly below bottom-left corner of selection (never colliding with titlebar)
    drawRoundedRect(ctx, sel.x, sel.y + sel.h + 6, 78, 20, 5);
    ctx.fillStyle = "rgba(18, 22, 33, 0.92)";
    ctx.fill();
    ctx.fillStyle = "#E8EEF9";
    ctx.font = "500 11px 'JetBrains Mono', monospace";
    ctx.fillText(`${sel.w}×${sel.h}`, sel.x + 11, sel.y + sel.h + 20);

    // 5. Crosshair & live 11x11 Pixel Loupe sampling in loupe mode
    if (demoMode === "loupe") {
      ctx.strokeStyle = "rgba(255, 200, 61, 0.55)";
      ctx.lineWidth = 1;
      ctx.setLineDash([4, 4]);
      ctx.beginPath();
      ctx.moveTo(pointerX + 0.5, 0);
      ctx.lineTo(pointerX + 0.5, 400);
      ctx.moveTo(0, pointerY + 0.5);
      ctx.lineTo(640, pointerY + 0.5);
      ctx.stroke();
      ctx.setLineDash([]);

      updateLoupeAt(pointerX, pointerY);
    }
  }

  function toHex(r, g, b) {
    return "#" + [r, g, b].map((v) => v.toString(16).padStart(2, "0")).join("").toUpperCase();
  }

  function updateLoupeAt(cx, cy) {
    if (!loupeCtx) return;
    const grid = 11;
    const half = 5;
    const cell = 10;

    loupeCtx.fillStyle = "#0D1018";
    loupeCtx.fillRect(0, 0, 110, 110);

    const sx = Math.max(0, Math.min(639, Math.round(cx)));
    const sy = Math.max(0, Math.min(399, Math.round(cy)));

    for (let dy = -half; dy <= half; dy++) {
      for (let dx = -half; dx <= half; dx++) {
        const px = Math.max(0, Math.min(639, sx + dx));
        const py = Math.max(0, Math.min(399, sy + dy));
        const data = sctx.getImageData(px, py, 1, 1).data;
        loupeCtx.fillStyle = `rgb(${data[0]},${data[1]},${data[2]})`;
        loupeCtx.fillRect((dx + half) * cell, (dy + half) * cell, cell, cell);

        if (dx === 0 && dy === 0) {
          activeHex = toHex(data[0], data[1], data[2]);
        }
      }
    }

    // Subtle pixel grid lines
    loupeCtx.strokeStyle = "rgba(255,255,255,0.12)";
    loupeCtx.lineWidth = 1;
    for (let i = 1; i < grid; i++) {
      loupeCtx.beginPath();
      loupeCtx.moveTo(i * cell + 0.5, 0);
      loupeCtx.lineTo(i * cell + 0.5, 110);
      loupeCtx.moveTo(0, i * cell + 0.5);
      loupeCtx.lineTo(110, i * cell + 0.5);
      loupeCtx.stroke();
    }

    // Highlight center pixel
    loupeCtx.strokeStyle = "#FFC83D";
    loupeCtx.lineWidth = 2;
    loupeCtx.strokeRect(half * cell + 1, half * cell + 1, cell - 2, cell - 2);

    if (loupeSwatch) loupeSwatch.style.background = activeHex;
    if (loupeHex) loupeHex.textContent = activeHex;
    if (loupeCoords) loupeCoords.textContent = `${sx}, ${sy}`;
  }

  function showHexCopiedToast(hex) {
    if (!hexToast) return;
    hexToast.textContent = `${I18N[currentLang].hexCopied} ${hex}`;
    hexToast.classList.add("is-visible");
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => hexToast.classList.remove("is-visible"), 1600);
  }

  function copyActiveHex() {
    if (navigator.clipboard && navigator.clipboard.writeText) {
      navigator.clipboard.writeText(activeHex).catch(() => {});
    }
    showHexCopiedToast(activeHex);
  }

  function updateStageHint() {
    if (!stageHint) return;
    const dict = I18N[currentLang];
    if (demoMode === "loupe") stageHint.textContent = dict.demoHintLoupe;
    else if (demoMode === "markup") stageHint.textContent = dict.demoHintMarkup;
    else stageHint.textContent = dict.demoHintOcr;
  }

  function setDemoMode(mode) {
    demoMode = mode;
    document.querySelectorAll(".mode-tab").forEach((btn) => {
      const active = btn.getAttribute("data-demo-mode") === mode;
      btn.classList.toggle("is-active", active);
      btn.setAttribute("aria-selected", active ? "true" : "false");
    });

    if (liveLoupe) liveLoupe.hidden = mode !== "loupe";
    if (markupControls) markupControls.hidden = mode !== "markup";
    if (ocrDemoCard) ocrDemoCard.hidden = mode !== "ocr";

    updateStageHint();
    renderDemoFrame();
  }

  // Event wiring
  document.getElementById("themeToggle")?.addEventListener("click", () => {
    applyTheme(currentTheme === "dark" ? "light" : "dark");
  });

  document.getElementById("langToggle")?.addEventListener("click", () => {
    applyLanguage(currentLang === "ru" ? "en" : "ru");
  });

  document.querySelectorAll(".mode-tab").forEach((btn) => {
    btn.addEventListener("click", () => setDemoMode(btn.getAttribute("data-demo-mode") || "loupe"));
  });

  document.querySelectorAll(".markup-chip").forEach((btn) => {
    btn.addEventListener("click", () => {
      const key = btn.getAttribute("data-layer");
      if (key && key in layers) {
        layers[key] = !layers[key];
        btn.classList.toggle("is-on", layers[key]);
        renderDemoFrame();
      }
    });
  });

  const OCR_SAMPLES = {
    ru: "Сборка завершена за 1.84&nbsp;с.<br>0 предупреждений, 0 ошибок.<br>Готово к публикации v1.0.0.",
    de: "Build erfolgreich in 1.84&nbsp;s.<br>0 Warnungen, 0 Fehler.<br>Bereit zur Veröffentlichung v1.0.0."
  };

  document.querySelectorAll(".ocr-lang-btn").forEach((btn) => {
    btn.addEventListener("click", () => {
      const target = btn.getAttribute("data-ocr-target") || "ru";
      document.querySelectorAll(".ocr-lang-btn").forEach((b) => b.classList.toggle("is-active", b === btn));
      const out = document.getElementById("ocrTranslatedText");
      if (out && OCR_SAMPLES[target]) out.innerHTML = OCR_SAMPLES[target];
    });
  });

  if (canvas) {
    const updateFromEvent = (e) => {
      if (demoMode !== "loupe") return;
      const rect = canvas.getBoundingClientRect();
      pointerX = ((e.clientX - rect.left) / rect.width) * 640;
      pointerY = ((e.clientY - rect.top) / rect.height) * 400;
      renderDemoFrame();
    };

    canvas.addEventListener("mousemove", updateFromEvent);
    canvas.addEventListener("touchmove", (e) => {
      if (e.touches[0]) updateFromEvent(e.touches[0]);
    }, { passive: true });

    canvas.addEventListener("click", () => {
      if (demoMode === "loupe") copyActiveHex();
    });
  }

  document.addEventListener("keydown", (e) => {
    if (demoMode === "loupe" && (e.key === "c" || e.key === "C" || e.key === "с" || e.key === "С") && !e.ctrlKey && !e.metaKey) {
      const activeTag = document.activeElement?.tagName;
      if (activeTag !== "INPUT" && activeTag !== "TEXTAREA") {
        copyActiveHex();
      }
    }
  });

  // Boot
  applyTheme(currentTheme);
  renderMockDesktopScene();
  applyLanguage(currentLang);
  setDemoMode("loupe");
  loadLatestRelease();
})();
