(function () {
  "use strict";

  const REPO = "mozrg/SnipTen";
  const FALLBACK_VERSION = "1.0.1";
  const FALLBACK_INSTALLER = `https://github.com/${REPO}/releases/latest/download/SnipTenSetup.exe`;
  const FALLBACK_PORTABLE = `https://github.com/${REPO}/releases/latest/download/SnipTen.exe`;

  const HERO_SHOTS = {
    editor: {
      src: "/screenshots/real-editor.png",
      captionKey: "capEditor",
      altRu: "Реальный интерфейс редактора SnipTen с автоматическим скрытием почты, телефона и номера карты",
      altEn: "Real SnipTen editor with one-click OCR auto-redaction of email, phone, and card number"
    },
    beautify: {
      src: "/screenshots/real-beautify.png",
      captionKey: "capBeautify",
      altRu: "Реальное окно «Красивый экспорт» в SnipTen",
      altEn: "Real Beautify Export window in SnipTen"
    },
    ruler: {
      src: "/screenshots/real-ruler.png",
      captionKey: "capRuler",
      altRu: "Реальное измерение расстояний в пикселях линейкой SnipTen",
      altEn: "Real pixel ruler measuring distances in SnipTen"
    },
    ocr: {
      src: "/screenshots/real-ocr.png",
      captionKey: "capOcr",
      altRu: "Реальное окно OCR и перевода текста в SnipTen",
      altEn: "Real OCR and built-in translator window in SnipTen"
    },
    qr: {
      src: "/screenshots/real-qr.png",
      captionKey: "capQr",
      altRu: "Реальное окно чтения QR-кодов в SnipTen",
      altEn: "Real QR code reader window in SnipTen"
    }
  };

  const I18N = {
    ru: {
      skipToContent: "Перейти к содержимому",
      navFeatures: "Возможности",
      navCompare: "Сравнение",
      navDownload: "Скачать",
      headerDownload: "Скачать",
      heroTitle: "Скриншоты на Windows 10 без лишнего груза",
      heroLead: "SnipTen запускается по PrintScreen, занимает около 6 МБ в системном трее и объединяет быструю разметку на экране, автоскрытие личных данных, красивый экспорт, линейку в пикселях, зум-лупу, OCR с переводом и чтение QR-кодов.",
      ctaInstaller: "Скачать SnipTenSetup.exe",
      ctaPortable: "Портативный .exe",
      heroMetaReq: "Бесплатно, открытый код на GitHub, установка без прав администратора. Настройка прямо в установщике.",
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
      metricModes: "режимов захвата: область, окно, экран, лассо, линейка",
      metricFormats: "форматов экспорта: PNG, JPEG, PDF, ICO, TIFF, BMP, GIF",
      metricTranslate: "языков перевода распознанного текста в окне OCR",
      showHeading: "Как SnipTen выглядит и работает на самом деле",
      showSub: "Все изображения ниже — настоящие снимки окон SnipTen v1.0.1 на Windows 10, без рисованных макетов и приукрашивания.",
      s1Title: "Автоскрытие личных данных в один клик и полный редактор",
      s1Body: "Нажмите кнопку со щитом — SnipTen прогонит снимок через локальный OCR Windows 10, найдёт адреса почты, номера телефонов и банковских карт и закроет их пикселизацией или размытием. Каждый скрытый блок остаётся редактируемым и отменяется по Ctrl+Z. Перед отправкой всё равно стоит проверить снимок глазами, чтобы ничего не пропустить.",
      hkBlur: "Размытие вручную",
      hkSteps: "Метки 1, 2, 3",
      hkPan: "Панорамирование",
      s2Title: "Красивый экспорт для постов, GitHub и презентаций",
      s2Body: "Кнопка оформления оборачивает готовый снимок в аккуратную рамку: выберите градиент или прозрачный фон, настройте отступы, скругление углов, мягкую тень и пропорции (Авто, 16:9, 4:3 или 1:1). Само содержимое скриншота не размывается и остаётся чётким.",
      hkBeautify: "Открыть оформление",
      s3Title: "Линейка в пикселях, зум-лупа и быстрая разметка на экране",
      s3Body: "Измеряйте расстояния в пикселях (ширина, высота, диагональ и привязка по Shift) прямо поверх экрана или внутри редактора. При выделении области рядом с курсором работает пиксельная лупа с приближением и отдалением на колёсико мыши и копированием HEX-цвета по клавише C. А режим быстрой разметки позволяет рисовать стрелки, текст и размытие сразу на экране до копирования.",
      hkRuler: "Линейка в редакторе",
      hkHex: "Копировать HEX или размер",
      hkLoupe: "Вкл/выкл лупу",
      s4Title: "Улучшенный OCR с переводом и чтение QR-кодов",
      s4Body: "Перед распознаванием текста через встроенный движок Windows 10 SnipTen автоматически увеличивает мелкие шрифты и инвертирует тёмные темы для более чистого результата, а затем позволяет перевести текст на 12 языков в этом же окне. Отдельный QR-сканер считывает QR-код прямо с экрана и сразу предлагает открыть ссылку или скопировать пароль Wi-Fi.",
      hkOcr: "Распознать текст",
      hkTranslate: "Перевести",
      hkQr: "Считать QR-код",
      s5Title: "Свои горячие клавиши и преднастройка в установщике",
      s5Body: "Назначайте любые комбинации клавиш для снимка, повтора прошлой области, линейки и QR-сканера — без ограничений готовым списком. Установщик SnipTenSetup.exe с плавной прокруткой позволяет сразу выбрать тему, режим работы, горячие клавиши и мультиформатное сохранение ещё до первого запуска программы.",
      cmpHeading: "Сравнение с Lightshot и стандартными Ножницами Windows 10",
      cmpSub: "Функции, доступные «из коробки» без плагинов и регистрации.",
      cmpColFeature: "Функция",
      cmpColWin10: "Ножницы Win 10",
      cmpRowMarkup: "Быстрая разметка сразу на экране + полный редактор",
      cmpLightshotOnlyInline: "Только на экране",
      cmpWinOnlyEditor: "Только редактор",
      cmpRowPii: "Размытие и автоскрытие почт, телефонов и карт (OCR)",
      cmpRowBeautify: "Красивый экспорт (фон, отступы, скругление, тень)",
      cmpRowOcr: "Офлайн-OCR с улучшением тёмных тем + переводчик",
      cmpRowQr: "Чтение QR-кодов с экрана",
      cmpRowLoupeRuler: "Лупа с зумом на колесо, HEX-пипетка и линейка в пикселях",
      cmpRowHotkeys: "Любые свои горячие клавиши и повтор прошлой области",
      cmpLimited: "Ограниченно",
      cmpRowMultiFmt: "Сохранение сразу в нескольких форматах (7 видов)",
      cmpRowDrag: "Закрепление поверх окон и перетаскивание в Telegram / Discord",
      yes: "Да",
      no: "Нет",
      noOnly3: "Только 3 формата",
      dlHeading: "Скачать SnipTen для Windows",
      dlSub: "Установщик позволяет сразу задать тему, клавиши, режим работы и форматы сохранения ещё до первого запуска. Права администратора не требуются.",
      dlInstallerLabel: "Скачать установщик SnipTenSetup.exe",
      dlPortableLabel: "Портативный SnipTen.exe",
      dlReqLabel: "Требования:",
      dlReqText: "Windows 10 (1903+) или Windows 11 (x64),",
      stepsTitle: "Установка и первый снимок",
      step1Title: "Откройте SnipTenSetup.exe",
      step1Desc: "Устанавливается в папку пользователя без запроса прав администратора.",
      step2Title: "Настройте на шаге 2",
      step2Desc: "Выберите режим после выделения, горячие клавиши, тему и форматы файлов.",
      step3Title: "Нажмите PrintScreen",
      step3Desc: "Сделайте снимок — дальше SnipTen тихо работает в трее и проверяет обновления через GitHub Releases.",
      allReleases: "Все файлы и история версий на GitHub",
      footRepo: "Репозиторий GitHub",
      footReleases: "Релизы",
      footIssues: "Сообщить об ошибке",
      versionPrefix: "Версия",
      versionSuffix: "для Windows 10 и 11 (x64)",
      releasedOn: "Последний релиз:",
      unitMb: "МБ"
    },
    en: {
      skipToContent: "Skip to content",
      navFeatures: "Features",
      navCompare: "Compare",
      navDownload: "Download",
      headerDownload: "Download",
      heroTitle: "Windows 10 screenshots without the bloat",
      heroLead: "SnipTen triggers on PrintScreen, sits around 6 MB in the system tray, and combines on-screen markup, one-click OCR privacy redaction, beautify export, a pixel ruler, wheel-zoomable loupe, OCR translation, and a QR reader.",
      ctaInstaller: "Download SnipTenSetup.exe",
      ctaPortable: "Portable .exe",
      heroMetaReq: "Free, open source on GitHub, no admin rights required. Configure settings directly inside the installer.",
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
      metricModes: "capture modes: region, window, full screen, freeform, ruler",
      metricFormats: "export formats: PNG, JPEG, PDF, ICO, TIFF, BMP, GIF",
      metricTranslate: "built-in translation languages inside the OCR window",
      showHeading: "How SnipTen actually looks and works",
      showSub: "Every image below is a real capture of SnipTen v1.0.1 running on Windows 10—no fake mockups.",
      s1Title: "One-click personal data redaction and a full editor",
      s1Body: "Click the shield button to run local Windows 10 OCR and automatically blur or pixelate emails, phone numbers, and card numbers. Every redacted box remains editable and undoable with Ctrl+Z. Always review by eye before sharing to make sure OCR didn't miss anything.",
      hkBlur: "Manual blur",
      hkSteps: "Step badges 1, 2, 3",
      hkPan: "Pan canvas",
      s2Title: "Beautify export for posts, GitHub, and slides",
      s2Body: "Wrap any screenshot in a clean presentation frame: choose a gradient or transparent background, dial in padding, corner radius, shadow, and aspect ratio (Auto, 16:9, 4:3, 1:1). Your screenshot stays razor-sharp inside the frame.",
      hkBeautify: "Open beautify export",
      s3Title: "Pixel ruler, wheel-zoomable loupe, and on-screen markup",
      s3Body: "Measure distances in exact pixels (width, height, diagonal, Shift-snap) right over your screen or inside the editor. During region selection, scroll the mouse wheel to zoom the pixel loupe in or out and press C to copy the HEX color.",
      hkRuler: "Editor ruler",
      hkHex: "Copy HEX or size",
      hkLoupe: "Toggle loupe",
      s4Title: "Enhanced offline OCR with translation & QR code reader",
      s4Body: "SnipTen upscales small UI text and boosts dark-theme contrast before running Windows 10's local OCR, then translates results into 12 languages in the same window. The built-in QR reader decodes screen QR codes into clickable links or Wi-Fi credentials.",
      hkOcr: "Recognize text",
      hkTranslate: "Translate",
      hkQr: "Read QR code",
      s5Title: "Custom hotkeys and installer pre-configuration",
      s5Body: "Record any key combination for capture, repeat last region, pixel ruler, and QR scanning—no fixed dropdown limits. SnipTenSetup.exe with smooth scrolling lets you configure theme, capture behavior, hotkeys, and multi-format export before first launch.",
      cmpHeading: "Compared to Lightshot and Windows 10 Snipping Tool",
      cmpSub: "Built-in capabilities available out of the box with no account or plugins.",
      cmpColFeature: "Feature",
      cmpColWin10: "Win 10 Snipping",
      cmpRowMarkup: "On-screen quick markup + full annotation editor",
      cmpLightshotOnlyInline: "On-screen only",
      cmpWinOnlyEditor: "Editor only",
      cmpRowPii: "Manual blur + one-click OCR redaction (emails, phones, cards)",
      cmpRowBeautify: "Beautify export (backdrop, padding, rounded corners, shadow)",
      cmpRowOcr: "Offline dark-theme OCR + built-in translator",
      cmpRowQr: "Screen QR code reader",
      cmpRowLoupeRuler: "Wheel-zoomable loupe, HEX picker & pixel ruler",
      cmpRowHotkeys: "Any custom global hotkeys & repeat last region",
      cmpLimited: "Limited",
      cmpRowMultiFmt: "Save in multiple formats at once (7 formats)",
      cmpRowDrag: "Pin on top & drag directly into Telegram / Discord",
      yes: "Yes",
      no: "No",
      noOnly3: "Only 3 formats",
      dlHeading: "Download SnipTen for Windows",
      dlSub: "The installer lets you pre-configure theme, custom hotkeys, capture behavior, and export formats upfront. Installs per-user with no UAC prompt.",
      dlInstallerLabel: "Download SnipTenSetup.exe",
      dlPortableLabel: "Portable SnipTen.exe",
      dlReqLabel: "Requirements:",
      dlReqText: "Windows 10 (1903+) or Windows 11 (x64),",
      stepsTitle: "Install and capture",
      step1Title: "Run SnipTenSetup.exe",
      step1Desc: "Installs cleanly into your user folder without an administrator prompt.",
      step2Title: "Configure on step 2",
      step2Desc: "Pick post-capture behavior, custom hotkeys, theme, and file formats.",
      step3Title: "Press PrintScreen",
      step3Desc: "Take your first capture—SnipTen stays quietly in the tray and checks GitHub Releases for updates.",
      allReleases: "All release files & changelog on GitHub",
      footRepo: "GitHub Repository",
      footReleases: "Releases",
      footIssues: "Report an Issue",
      versionPrefix: "Version",
      versionSuffix: "for Windows 10 & 11 (x64)",
      releasedOn: "Latest release:",
      unitMb: "MB"
    }
  };

  let currentLang = localStorage.getItem("snipten_lang") || (navigator.language.toLowerCase().startsWith("ru") ? "ru" : "en");
  if (!I18N[currentLang]) currentLang = "ru";

  let currentTheme = localStorage.getItem("snipten_theme") ||
    (window.matchMedia && window.matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light");

  let activeShotKey = "editor";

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

    ["primaryDownloadBtn", "dlInstallerBtn"].forEach((id) => {
      const el = document.getElementById(id);
      if (el) el.href = releaseMeta.installerUrl;
    });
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
        const formatted = d.toLocaleDateString(currentLang === "ru" ? "ru-RU" : "en-US", {
          year: "numeric", month: "long", day: "numeric"
        });
        dateLine.textContent = `${dict.releasedOn} v${ver} — ${formatted}`;
      }
    }
  }

  function renderHeroShot() {
    const shot = HERO_SHOTS[activeShotKey] || HERO_SHOTS.editor;
    const img = document.getElementById("heroShotImg");
    const cap = document.getElementById("heroShotCaption");
    if (img) {
      img.src = shot.src;
      img.alt = currentLang === "en" ? shot.altEn : shot.altRu;
    }
    if (cap) {
      cap.textContent = I18N[currentLang][shot.captionKey] || "";
    }
    document.querySelectorAll(".mode-tab").forEach((btn) => {
      const active = btn.getAttribute("data-shot") === activeShotKey;
      btn.classList.toggle("is-active", active);
      btn.setAttribute("aria-selected", active ? "true" : "false");
    });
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
  document.addEventListener("keydown", (e) => {
    if (e.key === "Escape" && lightbox && !lightbox.hidden) closeLightbox();
  });

  // Theme & language & tabs
  document.getElementById("themeToggle")?.addEventListener("click", () => {
    applyTheme(currentTheme === "dark" ? "light" : "dark");
  });

  document.getElementById("langToggle")?.addEventListener("click", () => {
    applyLanguage(currentLang === "ru" ? "en" : "ru");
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
