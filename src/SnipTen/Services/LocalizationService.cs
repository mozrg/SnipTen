using System.Windows;
using WpfApplication = System.Windows.Application;

namespace SnipTen.Services;

public sealed class LocalizationService
{
    private ResourceDictionary? _activeDict;

    public string CurrentLanguage { get; private set; } = "ru";

    public event Action? LanguageChanged;

    public string this[string key]
    {
        get
        {
            if (_activeDict != null && _activeDict.Contains(key) && _activeDict[key] is string s)
                return s;
            return key;
        }
    }

    public void ApplyLanguage(string languageCode)
    {
        string normalized = languageCode.Equals("en", StringComparison.OrdinalIgnoreCase) ? "en" : "ru";
        CurrentLanguage = normalized;

        var source = normalized == "en" ? EnglishStrings : RussianStrings;
        var dict = new ResourceDictionary();
        foreach (var kv in source)
        {
            dict[kv.Key] = kv.Value;
        }

        var appResources = WpfApplication.Current?.Resources;
        if (appResources != null)
        {
            if (_activeDict != null)
                appResources.MergedDictionaries.Remove(_activeDict);
            appResources.MergedDictionaries.Add(dict);
        }

        _activeDict = dict;
        LanguageChanged?.Invoke();
    }

    private static readonly Dictionary<string, string> RussianStrings = new()
    {
        ["AppTitle"] = "SnipTen",
        ["AppSubtitle"] = "SnipTen — Быстрые скриншоты и редактор",

        // Main Toolbar
        ["BtnNew"] = "Создать",
        ["BtnNewTooltip"] = "Создать новый снимок экрана (Ctrl+N или PrintScreen)",
        ["ModeTooltip"] = "Режим снимка",
        ["ModeRectangle"] = "Прямоугольная область",
        ["ModeWindow"] = "Снимок отдельного окна (клик по окну)",
        ["ModeFullscreen"] = "Весь экран",
        ["ModeFreeform"] = "Произвольная форма (лассо)",
        ["ModeRectangleShort"] = "Прямоугольник",
        ["ModeWindowShort"] = "Выбор окна",
        ["ModeFullscreenShort"] = "Весь экран",
        ["ModeFreeformShort"] = "Произвольно",

        ["DelayTooltip"] = "Задержка перед снимком",
        ["DelayNone"] = "Без задержки",
        ["Delay3"] = "Задержка 3 с",
        ["Delay5"] = "Задержка 5 с",
        ["Delay10"] = "Задержка 10 с",
        ["DelayNoneShort"] = "Без задержки",
        ["Delay3Short"] = "3 с",
        ["Delay5Short"] = "5 с",
        ["Delay10Short"] = "10 с",

        // Editor Tools
        ["ToolSelect"] = "Выбор и перемещение фигур (V)",
        ["ToolPen"] = "Шариковая ручка (P)",
        ["ToolHighlighter"] = "Маркер (H)",
        ["ToolShapes"] = "Фигуры (S)",
        ["ToolText"] = "Текст (T)",
        ["ToolBlur"] = "Размытие / пикселизация (B)",
        ["ToolStepMarker"] = "Нумерованные метки 1, 2, 3... (N)",
        ["ToolOcr"] = "Распознать текст со снимка — OCR (Ctrl+Shift+T)",
        ["ToolPinFloat"] = "Закрепить снимок поверх всех окон (Ctrl+P)",
        ["ToolDragOut"] = "Перетащите мышкой в Telegram, Discord, браузер или папку",
        ["ToolDragOutShort"] = "Перетащить",
        ["ToolEraser"] = "Ластик (E)",
        ["ToolCrop"] = "Обрезка изображения (C)",
        ["ToolUndo"] = "Отменить (Ctrl+Z)",
        ["ToolRedo"] = "Повторить (Ctrl+Y)",
        ["ToolCopy"] = "Копировать (Ctrl+C)",
        ["ToolSave"] = "Сохранить как... (Ctrl+S)",
        ["ToolMore"] = "Дополнительно",

        // Flyouts
        ["FlyoutPenTitle"] = "Шариковая ручка",
        ["FlyoutHighlighterTitle"] = "Маркер",
        ["FlyoutShapesTitle"] = "Фигуры",
        ["FlyoutEraserTitle"] = "Ластик",
        ["FlyoutTextTitle"] = "Текст",
        ["FlyoutTextSize"] = "Размер шрифта",
        ["FlyoutTextBold"] = "Жирный шрифт",
        ["FlyoutTextBg"] = "Подложка для читаемости",
        ["FlyoutTextHint"] = "Кликните на холст, чтобы ввести текст (Enter — готово)",
        ["FlyoutBlurTitle"] = "Скрытие области",
        ["FlyoutBlurPixelate"] = "Пикселизация",
        ["FlyoutBlurSmooth"] = "Размытие",
        ["FlyoutBlurStrength"] = "Интенсивность",
        ["FlyoutBlurHint"] = "Выделите область, чтобы скрыть пароли, телефоны или переписку",
        ["FlyoutStepTitle"] = "Нумерованные метки",
        ["FlyoutStepSize"] = "Размер кружка",
        ["FlyoutStepReset"] = "Сбросить счётчик на 1",
        ["FlyoutStepNext"] = "Следующий номер",
        ["FlyoutStepHint"] = "Кликайте по снимку, чтобы ставить метки 1, 2, 3...",
        ["FlyoutSize"] = "Толщина",
        ["FlyoutColor"] = "Цвет",
        ["FlyoutOutlineColor"] = "Контур",
        ["FlyoutFillColor"] = "Заливка",
        ["FlyoutNoFill"] = "Без заливки",
        ["FlyoutEraseAll"] = "Очистить все рукописные фрагменты",
        ["FlyoutEraserHint"] = "Нажмите или проведите по линии или фигуре, чтобы удалить её",
        ["ShapeRect"] = "Прямоугольник",
        ["ShapeRoundedRect"] = "Скруглённый",
        ["ShapeEllipse"] = "Овал",
        ["ShapeLine"] = "Линия",
        ["ShapeArrow"] = "Стрелка",

        // Crop bar
        ["CropApply"] = "Применить",
        ["CropCancel"] = "Отмена",
        ["CropHint"] = "Перетащите рамку обрезки (Enter — применить, Esc — отмена)",

        // More menu
        ["MenuOpenFile"] = "Открыть файл...",
        ["MenuSaveAs"] = "Сохранить как...",
        ["MenuOpenFolder"] = "Открыть папку снимков",
        ["MenuRepeatLast"] = "Повторить последнюю область",
        ["MenuPinFloat"] = "Закрепить снимок поверх окон",
        ["MenuAlwaysOnTop"] = "Окно редактора поверх других окон",
        ["MenuClearCanvas"] = "Закрыть текущий снимок",
        ["MenuSettings"] = "Параметры",

        // Empty state
        ["EmptyHeroTitle"] = "Готово к созданию снимка экрана",
        ["EmptyHeroDesc"] = "Нажмите PrintScreen или кнопку «Создать», чтобы выбрать область, отдельное окно, весь экран или произвольную фигуру.",
        ["EmptyChipPrintScreen"] = "PrintScreen — быстрый снимок",
        ["EmptyChipNew"] = "Ctrl+N — новый снимок",
        ["EmptyChipOpen"] = "Ctrl+O — открыть изображение",
        ["EmptyOpenFolder"] = "Открыть папку со снимками",

        // Status bar
        ["StatusCopied"] = "Скопировано в буфер обмена",
        ["StatusSaved"] = "Сохранено",
        ["StatusAutoSaved"] = "Автосохранено",
        ["StatusPixels"] = "пикс.",
        ["StatusZoomFit"] = "По размеру окна",
        ["StatusZoom100"] = "Масштаб 100%",
        ["StatusOpenSavedTooltip"] = "Открыть файл в Проводнике",
        ["StatusPanHint"] = "Пробел + мышь — перемещение",
        ["StatusReady"] = "Готово",

        // Overlay
        ["OverlayClose"] = "Закрыть (Esc)",
        ["OverlayQuickMarkupToggle"] = "Быстрая разметка прямо на экране (рисование и правка рамки до копирования)",
        ["OverlayLoupeToggle"] = "Лупа и пипетка HEX-цвета (M — вкл/выкл, C — копировать HEX)",
        ["OverlayLoupeHint"] = "C — копировать HEX",
        ["OverlayHexCopied"] = "HEX скопирован",
        ["OverlayPinFloat"] = "Закрепить снимок поверх окон",
        ["OverlayOcr"] = "Распознать текст (OCR)",
        ["OverlayHintRect"] = "Выделите область мышью • Esc для отмены",
        ["OverlayHintWindow"] = "Наведите на нужное окно и нажмите для его захвата • Esc для отмены",
        ["OverlayHintFreeform"] = "Обведите произвольную область мышью • Esc для отмены",
        ["OverlayHintFullscreen"] = "Нажмите в любом месте для снимка всего экрана • Esc для отмены",
        ["OverlayHintQuickMarkup"] = "Подправьте рамку, добавьте пометки • Enter или Ctrl+C — копировать • Esc — отмена",
        ["OverlayOpenEditor"] = "Открыть в полном редакторе (Ctrl+E)",
        ["OverlayColorTooltip"] = "Выбор цвета и толщины",
        ["CountdownLabel"] = "Снимок через",
        ["CountdownSec"] = "с",
        ["CountdownCancel"] = "Отмена (Esc)",

        // Toast notification
        ["ToastTitle"] = "Снимок экрана скопирован",
        ["ToastTitleSaved"] = "Снимок сохранён и скопирован",
        ["ToastSubtitle"] = "Нажмите здесь, чтобы открыть редактор и добавить пометки",

        // Tray menu
        ["TrayNewSnip"] = "Создать снимок (PrintScreen)",
        ["TrayRepeatLast"] = "Повторить прошлую область",
        ["TrayDelay3"] = "Снимок с задержкой 3 с",
        ["TrayDelay5"] = "Снимок с задержкой 5 с",
        ["TrayOpenApp"] = "Открыть SnipTen",
        ["TrayOpenFolder"] = "Открыть папку снимков",
        ["TraySettings"] = "Параметры...",
        ["TrayExit"] = "Выход",

        // Settings Window
        ["SettingsTitle"] = "Параметры",
        ["SettingsSectionApp"] = "Приложение",
        ["SettingsSectionCapture"] = "Захват экрана",
        ["SettingsSectionSave"] = "Буфер обмена и сохранение",
        ["SettingsSectionUpdates"] = "Обновления и о программе",

        ["SettingsLanguage"] = "Язык интерфейса",
        ["SettingsLanguageDesc"] = "Мгновенное переключение без перезапуска приложения",
        ["SettingsTheme"] = "Тема оформления",
        ["SettingsThemeDesc"] = "Цветовая схема интерфейса SnipTen",
        ["ThemeSystem"] = "Системная",
        ["ThemeDark"] = "Тёмная",
        ["ThemeLight"] = "Светлая",
        ["SettingsSmoothScroll"] = "Плавная прокрутка и масштабирование",
        ["SettingsSmoothScrollDesc"] = "Мягкая инерция при прокрутке списков и холста в редакторе",
        ["SettingsAnimations"] = "Анимации интерфейса",
        ["SettingsAnimationsDesc"] = "Плавные переходы переключателей, панелей и уведомлений",
        ["SettingsRememberBounds"] = "Запоминать расположение и размер окна",
        ["SettingsRememberBoundsDesc"] = "Восстанавливает позицию и габариты SnipTen при каждом открытии",
        ["SettingsResetSection"] = "Сброс параметров",
        ["SettingsResetLayout"] = "Сбросить размер и масштаб",
        ["SettingsResetAll"] = "Сбросить все настройки",
        ["SettingsResetAllConfirm"] = "Сбросить все настройки SnipTen к значениям по умолчанию?",
        ["SettingsResetDone"] = "Сброшено к значениям по умолчанию",
        ["SettingsLoupe"] = "Показывать лупу и пипетку HEX при выделении",
        ["SettingsLoupeDesc"] = "Увеличивает пиксели у курсора и позволяет скопировать HEX-цвет клавишей C",
        ["SettingsRepeatHotkey"] = "Повтор прошлой области",
        ["SettingsRepeatHotkeyDesc"] = "Мгновенно переснимает последнюю выделенную область экрана",
        ["OcrTitle"] = "Распознавание и перевод текста (OCR)",
        ["OcrLanguage"] = "Язык текста",
        ["OcrLanguageAuto"] = "Авто (лучший язык)",
        ["OcrEnhance"] = "Улучшение",
        ["OcrEnhanceTooltip"] = "Увеличение мелкого шрифта и инверсия тёмных тем для более точного OCR",
        ["OcrOriginalLabel"] = "Распознанный текст",
        ["OcrCharsUnit"] = "симв.",
        ["OcrCopyShort"] = "Копировать",
        ["OcrTranslateTo"] = "Перевести на:",
        ["OcrTranslateBtn"] = "Перевести",
        ["OcrTranslatedLabel"] = "Перевод",
        ["OcrCopyTranslation"] = "Копировать перевод",
        ["OcrTranslating"] = "Перевод текста...",
        ["OcrTranslatedDone"] = "Перевод готов",
        ["OcrTranslationCopied"] = "Перевод скопирован!",
        ["OcrTranslateError"] = "Не удалось выполнить перевод. Проверьте подключение к интернету.",
        ["OcrRescan"] = "Повторить",
        ["OcrCopyAll"] = "Копировать текст",
        ["OcrCopied"] = "Текст скопирован!",
        ["OcrScanning"] = "Распознавание текста...",
        ["OcrNoText"] = "Текст на изображении не обнаружен. Попробуйте выбрать другой язык распознавания.",
        ["OcrNoLanguages"] = "В Windows не найдено установленных языковых пакетов OCR.",
        ["PinnedOpacity"] = "Прозрачность",
        ["PinnedHint"] = "Колесо — масштаб • Ctrl+Колесо — прозрачность • Esc — закрыть",
        ["ToastDragHint"] = "Потяните миниатюру в Telegram / Discord",
        ["SettingsAutostart"] = "Запускать вместе с Windows",
        ["SettingsAutostartDesc"] = "Автоматический запуск в свёрнутом виде в системном трее",
        ["SettingsTrayClose"] = "Сворачивать в трей при закрытии",
        ["SettingsTrayCloseDesc"] = "Окно скроется, а клавиша PrintScreen продолжит работать",

        ["SettingsPrintScreen"] = "Использовать клавишу PrintScreen",
        ["SettingsPrintScreenDesc"] = "Мгновенный запуск выбора области экрана по нажатию PrintScreen",
        ["SettingsSecondaryHotkey"] = "Дополнительная горячая клавиша",
        ["SettingsSecondaryHotkeyDesc"] = "Альтернативное сочетание клавиш для быстрого снимка",
        ["HotkeyNone"] = "Отключено",
        ["SettingsPostCapture"] = "Действие после выделения области",
        ["SettingsPostCaptureDesc"] = "Редактировать сразу на экране, открывать окно редактора или работать тихо",
        ["PostCaptureEditor"] = "Открывать окно редактора",
        ["PostCaptureQuickMarkup"] = "Быстрая разметка сразу на экране",
        ["PostCaptureQuiet"] = "Тихий режим (всплывающее уведомление с таймером)",
        ["SettingsToastDuration"] = "Таймер всплывающего уведомления",
        ["SettingsToastDurationDesc"] = "Через сколько секунд уведомление автоматически исчезнет",
        ["ToastSec3"] = "3 секунды",
        ["ToastSec5"] = "5 секунд",
        ["ToastSec8"] = "8 секунд",
        ["ToastSec10"] = "10 секунд",
        ["SettingsHideWindow"] = "Скрывать окно SnipTen при захвате",
        ["SettingsHideWindowDesc"] = "Убирает окно программы с экрана перед снимком",

        ["SettingsAutoCopy"] = "Автоматически копировать скриншоты",
        ["SettingsAutoCopyDesc"] = "Снимок сразу попадает в буфер обмена (Ctrl+V)",
        ["SettingsAutoCopyEdits"] = "Копировать изменения после редактирования",
        ["SettingsAutoCopyEditsDesc"] = "Обновляет буфер обмена после каждого штриха, фигуры или обрезки",
        ["SettingsAutoSave"] = "Автоматически сохранять скриншоты в папку",
        ["SettingsAutoSaveDesc"] = "Выключите, если хотите сохранять файлы только вручную через кнопку «Сохранить»",
        ["SettingsSaveFolder"] = "Папка для автосохранения",
        ["SettingsBrowse"] = "Обзор...",
        ["SettingsFormat"] = "Форматы сохранения (можно выбрать несколько)",
        ["SettingsFormatDesc"] = "Автосохранение и кнопка «Сохранить» запишут файл во всех отмеченных форматах",
        ["SaveMultiFilterPrefix"] = "Все выбранные форматы",
        ["SettingsDone"] = "Готово",

        // Updates
        ["SettingsAutoCheckUpdates"] = "Автоматически проверять обновления",
        ["SettingsAutoCheckUpdatesDesc"] = "Проверять наличие новых версий SnipTen на GitHub при запуске",
        ["UpdateVersionLabel"] = "Версия",
        ["UpdateCheckButton"] = "Проверить обновления",
        ["UpdateChecking"] = "Проверка обновлений...",
        ["UpdateUpToDate"] = "Установлена актуальная версия",
        ["UpdateAvailableShort"] = "Доступна новая версия",
        ["UpdateNoReleases"] = "Релизы на GitHub пока не опубликованы",
        ["UpdateCheckError"] = "Не удалось проверить обновления",
        ["UpdateWindowTitle"] = "Доступно обновление SnipTen",
        ["UpdateNow"] = "Обновить сейчас",
        ["UpdateLater"] = "Позже",
        ["UpdateOpenGitHub"] = "Открыть GitHub",
        ["UpdateDownloading"] = "Загрузка обновления...",
        ["UpdateInstalling"] = "Запуск установки обновления...",
        ["UpdateReleaseNotes"] = "Что нового",
        ["UpdateNoNotes"] = "Исправления ошибок и улучшения стабильности.",

        // Dialogs
        ["DialogSaveTitle"] = "Сохранить снимок экрана",
        ["DialogOpenTitle"] = "Открыть изображение",
        ["DialogFolderTitle"] = "Выберите папку для сохранения снимков",
        ["ImageFilter"] = "Изображение PNG (*.png)|*.png|Изображение JPEG (*.jpg)|*.jpg|Точечный рисунок BMP (*.bmp)|*.bmp|Изображение GIF (*.gif)|*.gif|Изображение TIFF (*.tiff)|*.tiff|Значок ICO (*.ico)|*.ico|Документ PDF (*.pdf)|*.pdf",
        ["OpenImageFilter"] = "Изображения (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|Все файлы (*.*)|*.*"
    };

    private static readonly Dictionary<string, string> EnglishStrings = new()
    {
        ["AppTitle"] = "SnipTen",
        ["AppSubtitle"] = "SnipTen — Fast screenshots & editor",

        // Main Toolbar
        ["BtnNew"] = "New",
        ["BtnNewTooltip"] = "Take a new snip (Ctrl+N or PrintScreen)",
        ["ModeTooltip"] = "Capture mode",
        ["ModeRectangle"] = "Rectangular area",
        ["ModeWindow"] = "Single window (click any window)",
        ["ModeFullscreen"] = "Full screen",
        ["ModeFreeform"] = "Freeform lasso",
        ["ModeRectangleShort"] = "Rectangle",
        ["ModeWindowShort"] = "Window",
        ["ModeFullscreenShort"] = "Full screen",
        ["ModeFreeformShort"] = "Freeform",

        ["DelayTooltip"] = "Snip delay",
        ["DelayNone"] = "No delay",
        ["Delay3"] = "3 second delay",
        ["Delay5"] = "5 second delay",
        ["Delay10"] = "10 second delay",
        ["DelayNoneShort"] = "No delay",
        ["Delay3Short"] = "3 s",
        ["Delay5Short"] = "5 s",
        ["Delay10Short"] = "10 s",

        // Editor Tools
        ["ToolSelect"] = "Select & move shapes (V)",
        ["ToolPen"] = "Ballpoint pen (P)",
        ["ToolHighlighter"] = "Highlighter (H)",
        ["ToolShapes"] = "Shapes (S)",
        ["ToolText"] = "Text (T)",
        ["ToolBlur"] = "Blur / Pixelate (B)",
        ["ToolStepMarker"] = "Numbered step markers 1, 2, 3... (N)",
        ["ToolOcr"] = "Recognize text — Offline OCR (Ctrl+Shift+T)",
        ["ToolPinFloat"] = "Pin screenshot on top of all windows (Ctrl+P)",
        ["ToolDragOut"] = "Drag directly into Telegram, Discord, browser, or folder",
        ["ToolDragOutShort"] = "Drag out",
        ["ToolEraser"] = "Eraser (E)",
        ["ToolCrop"] = "Image crop (C)",
        ["ToolUndo"] = "Undo (Ctrl+Z)",
        ["ToolRedo"] = "Redo (Ctrl+Y)",
        ["ToolCopy"] = "Copy (Ctrl+C)",
        ["ToolSave"] = "Save as... (Ctrl+S)",
        ["ToolMore"] = "See more",

        // Flyouts
        ["FlyoutPenTitle"] = "Ballpoint pen",
        ["FlyoutHighlighterTitle"] = "Highlighter",
        ["FlyoutShapesTitle"] = "Shapes",
        ["FlyoutEraserTitle"] = "Eraser",
        ["FlyoutTextTitle"] = "Text",
        ["FlyoutTextSize"] = "Font size",
        ["FlyoutTextBold"] = "Bold text",
        ["FlyoutTextBg"] = "Contrast background",
        ["FlyoutTextHint"] = "Click on the image to type text (Enter to confirm)",
        ["FlyoutBlurTitle"] = "Hide sensitive area",
        ["FlyoutBlurPixelate"] = "Pixelate",
        ["FlyoutBlurSmooth"] = "Blur",
        ["FlyoutBlurStrength"] = "Intensity",
        ["FlyoutBlurHint"] = "Drag over passwords, phone numbers, or messages to hide them",
        ["FlyoutStepTitle"] = "Numbered markers",
        ["FlyoutStepSize"] = "Badge size",
        ["FlyoutStepReset"] = "Reset counter to 1",
        ["FlyoutStepNext"] = "Next number",
        ["FlyoutStepHint"] = "Click on the image to place badges 1, 2, 3...",
        ["FlyoutSize"] = "Size",
        ["FlyoutColor"] = "Color",
        ["FlyoutOutlineColor"] = "Outline",
        ["FlyoutFillColor"] = "Fill",
        ["FlyoutNoFill"] = "No fill",
        ["FlyoutEraseAll"] = "Erase all ink",
        ["FlyoutEraserHint"] = "Click or drag across any stroke or shape to remove it",
        ["ShapeRect"] = "Rectangle",
        ["ShapeRoundedRect"] = "Rounded",
        ["ShapeEllipse"] = "Ellipse",
        ["ShapeLine"] = "Line",
        ["ShapeArrow"] = "Arrow",

        // Crop bar
        ["CropApply"] = "Apply",
        ["CropCancel"] = "Cancel",
        ["CropHint"] = "Adjust crop frame (Enter to apply, Esc to cancel)",

        // More menu
        ["MenuOpenFile"] = "Open file...",
        ["MenuSaveAs"] = "Save as...",
        ["MenuOpenFolder"] = "Open screenshots folder",
        ["MenuRepeatLast"] = "Repeat last region",
        ["MenuPinFloat"] = "Pin screenshot on top",
        ["MenuAlwaysOnTop"] = "Editor window always on top",
        ["MenuClearCanvas"] = "Close current snip",
        ["MenuSettings"] = "Settings",

        // Empty state
        ["EmptyHeroTitle"] = "Ready to capture your screen",
        ["EmptyHeroDesc"] = "Press PrintScreen or click New to capture a region, single window, full screen, or freeform shape.",
        ["EmptyChipPrintScreen"] = "PrintScreen — instant snip",
        ["EmptyChipNew"] = "Ctrl+N — new snip",
        ["EmptyChipOpen"] = "Ctrl+O — open image",
        ["EmptyOpenFolder"] = "Open screenshots folder",

        // Status bar
        ["StatusCopied"] = "Copied to clipboard",
        ["StatusSaved"] = "Saved",
        ["StatusAutoSaved"] = "Auto-saved",
        ["StatusPixels"] = "px",
        ["StatusZoomFit"] = "Fit to window",
        ["StatusZoom100"] = "Zoom 100%",
        ["StatusOpenSavedTooltip"] = "Reveal file in File Explorer",
        ["StatusPanHint"] = "Hold Space + drag to pan",
        ["StatusReady"] = "Ready",

        // Overlay
        ["OverlayClose"] = "Close (Esc)",
        ["OverlayQuickMarkupToggle"] = "Quick on-screen markup (adjust selection & annotate right on screen)",
        ["OverlayLoupeToggle"] = "Pixel magnifier & HEX picker (M to toggle, C to copy HEX)",
        ["OverlayLoupeHint"] = "C — copy HEX",
        ["OverlayHexCopied"] = "HEX copied",
        ["OverlayPinFloat"] = "Pin screenshot on top of all windows",
        ["OverlayOcr"] = "Recognize text (OCR)",
        ["OverlayHintRect"] = "Drag to select an area • Press Esc to cancel",
        ["OverlayHintWindow"] = "Hover a window and click to capture it • Press Esc to cancel",
        ["OverlayHintFreeform"] = "Draw a freeform shape around what you want • Press Esc to cancel",
        ["OverlayHintFullscreen"] = "Click anywhere to capture full screen • Press Esc to cancel",
        ["OverlayHintQuickMarkup"] = "Adjust frame or draw • Enter / Ctrl+C to copy • Esc to cancel",
        ["OverlayOpenEditor"] = "Open in full editor (Ctrl+E)",
        ["OverlayColorTooltip"] = "Color & thickness",
        ["CountdownLabel"] = "Snipping in",
        ["CountdownSec"] = "s",
        ["CountdownCancel"] = "Cancel (Esc)",

        // Toast notification
        ["ToastTitle"] = "Snip copied to clipboard",
        ["ToastTitleSaved"] = "Snip saved and copied",
        ["ToastSubtitle"] = "Click here to open the editor and mark up your image",

        // Tray menu
        ["TrayNewSnip"] = "New snip (PrintScreen)",
        ["TrayRepeatLast"] = "Repeat last region",
        ["TrayDelay3"] = "Snip in 3 seconds",
        ["TrayDelay5"] = "Snip in 5 seconds",
        ["TrayOpenApp"] = "Open SnipTen",
        ["TrayOpenFolder"] = "Open screenshots folder",
        ["TraySettings"] = "Settings...",
        ["TrayExit"] = "Exit",

        // Settings Window
        ["SettingsTitle"] = "Settings",
        ["SettingsSectionApp"] = "App",
        ["SettingsSectionCapture"] = "Screen capture",
        ["SettingsSectionSave"] = "Clipboard & saving",
        ["SettingsSectionUpdates"] = "Updates & About",

        ["SettingsLanguage"] = "Interface language",
        ["SettingsLanguageDesc"] = "Switches immediately without restarting the app",
        ["SettingsTheme"] = "App theme",
        ["SettingsThemeDesc"] = "Color scheme for SnipTen",
        ["ThemeSystem"] = "Use system setting",
        ["ThemeDark"] = "Dark",
        ["ThemeLight"] = "Light",
        ["SettingsSmoothScroll"] = "Smooth scrolling & zooming",
        ["SettingsSmoothScrollDesc"] = "Fluid momentum when scrolling settings or canvas",
        ["SettingsAnimations"] = "Interface animations",
        ["SettingsAnimationsDesc"] = "Smooth transitions for toggles, popups, and notifications",
        ["SettingsRememberBounds"] = "Remember window position & size",
        ["SettingsRememberBoundsDesc"] = "Restores SnipTen window location and dimensions on launch",
        ["SettingsResetSection"] = "Reset",
        ["SettingsResetLayout"] = "Reset size & zoom",
        ["SettingsResetAll"] = "Reset all settings",
        ["SettingsResetAllConfirm"] = "Reset all SnipTen settings back to defaults?",
        ["SettingsResetDone"] = "Reset to defaults",
        ["SettingsLoupe"] = "Show magnifier loupe & HEX picker",
        ["SettingsLoupeDesc"] = "Zooms pixels under the cursor and lets you copy HEX with the C key",
        ["SettingsRepeatHotkey"] = "Repeat last region hotkey",
        ["SettingsRepeatHotkeyDesc"] = "Instantly recaptures the previous selected area",
        ["OcrTitle"] = "Text Recognition & Translation (OCR)",
        ["OcrLanguage"] = "Language",
        ["OcrLanguageAuto"] = "Auto (best language)",
        ["OcrEnhance"] = "Enhance",
        ["OcrEnhanceTooltip"] = "Upscales small UI fonts and boosts dark-theme contrast for cleaner OCR",
        ["OcrOriginalLabel"] = "Recognized text",
        ["OcrCharsUnit"] = "chars",
        ["OcrCopyShort"] = "Copy",
        ["OcrTranslateTo"] = "Translate to:",
        ["OcrTranslateBtn"] = "Translate",
        ["OcrTranslatedLabel"] = "Translation",
        ["OcrCopyTranslation"] = "Copy translation",
        ["OcrTranslating"] = "Translating...",
        ["OcrTranslatedDone"] = "Translation ready",
        ["OcrTranslationCopied"] = "Translation copied!",
        ["OcrTranslateError"] = "Translation failed. Check your internet connection.",
        ["OcrRescan"] = "Rescan",
        ["OcrCopyAll"] = "Copy text",
        ["OcrCopied"] = "Text copied!",
        ["OcrScanning"] = "Recognizing text...",
        ["OcrNoText"] = "No text was detected. Try switching the recognition language.",
        ["OcrNoLanguages"] = "No Windows OCR language packs are installed.",
        ["PinnedOpacity"] = "Opacity",
        ["PinnedHint"] = "Wheel — resize • Ctrl+Wheel — opacity • Esc — close",
        ["ToastDragHint"] = "Drag thumbnail into Telegram / Discord",
        ["SettingsAutostart"] = "Start with Windows",
        ["SettingsAutostartDesc"] = "Launch automatically minimized to the system tray",
        ["SettingsTrayClose"] = "Minimize to tray on close",
        ["SettingsTrayCloseDesc"] = "Keeps PrintScreen active quietly in the background",

        ["SettingsPrintScreen"] = "Use the PrintScreen key",
        ["SettingsPrintScreenDesc"] = "Instantly open screen snipping when pressing PrintScreen",
        ["SettingsSecondaryHotkey"] = "Secondary shortcut",
        ["SettingsSecondaryHotkeyDesc"] = "Optional keyboard shortcut to trigger a snip",
        ["HotkeyNone"] = "Disabled",
        ["SettingsPostCapture"] = "After selecting an area",
        ["SettingsPostCaptureDesc"] = "Annotate directly on screen, open the editor window, or work silently",
        ["PostCaptureEditor"] = "Open editor window",
        ["PostCaptureQuickMarkup"] = "Quick on-screen markup",
        ["PostCaptureQuiet"] = "Quiet mode (floating toast with timer)",
        ["SettingsToastDuration"] = "Notification auto-close timer",
        ["SettingsToastDurationDesc"] = "Seconds before the screenshot toast automatically closes",
        ["ToastSec3"] = "3 seconds",
        ["ToastSec5"] = "5 seconds",
        ["ToastSec8"] = "8 seconds",
        ["ToastSec10"] = "10 seconds",
        ["SettingsHideWindow"] = "Hide SnipTen during capture",
        ["SettingsHideWindowDesc"] = "Temporarily hides the app window before freezing the screen",

        ["SettingsAutoCopy"] = "Automatically copy screenshots",
        ["SettingsAutoCopyDesc"] = "Immediately places every snip on your clipboard",
        ["SettingsAutoCopyEdits"] = "Automatically copy changes after editing",
        ["SettingsAutoCopyEditsDesc"] = "Updates the clipboard after every stroke, shape, or crop",
        ["SettingsAutoSave"] = "Automatically save original screenshots",
        ["SettingsAutoSaveDesc"] = "Saves every new snip to your screenshots folder",
        ["SettingsSaveFolder"] = "Auto-save folder",
        ["SettingsBrowse"] = "Browse...",
        ["SettingsFormat"] = "Save formats (select one or multiple)",
        ["SettingsFormatDesc"] = "Auto-save and Save As will export to all checked formats at once",
        ["SaveMultiFilterPrefix"] = "All selected formats",
        ["SettingsDone"] = "Done",

        // Updates
        ["SettingsAutoCheckUpdates"] = "Automatically check for updates",
        ["SettingsAutoCheckUpdatesDesc"] = "Check GitHub Releases for new SnipTen versions on startup",
        ["UpdateVersionLabel"] = "Version",
        ["UpdateCheckButton"] = "Check for updates",
        ["UpdateChecking"] = "Checking for updates...",
        ["UpdateUpToDate"] = "You're up to date",
        ["UpdateAvailableShort"] = "Update available",
        ["UpdateNoReleases"] = "No GitHub releases published yet",
        ["UpdateCheckError"] = "Could not check for updates",
        ["UpdateWindowTitle"] = "SnipTen Update Available",
        ["UpdateNow"] = "Update now",
        ["UpdateLater"] = "Later",
        ["UpdateOpenGitHub"] = "Open GitHub",
        ["UpdateDownloading"] = "Downloading update...",
        ["UpdateInstalling"] = "Launching update installer...",
        ["UpdateReleaseNotes"] = "What's new",
        ["UpdateNoNotes"] = "Bug fixes and stability improvements.",

        // Dialogs
        ["DialogSaveTitle"] = "Save screenshot",
        ["DialogOpenTitle"] = "Open image",
        ["DialogFolderTitle"] = "Choose screenshots folder",
        ["ImageFilter"] = "PNG Image (*.png)|*.png|JPEG Image (*.jpg)|*.jpg|BMP Image (*.bmp)|*.bmp|GIF Image (*.gif)|*.gif|TIFF Image (*.tiff)|*.tiff|ICO Icon (*.ico)|*.ico|PDF Document (*.pdf)|*.pdf",
        ["OpenImageFilter"] = "Images (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All Files (*.*)|*.*"
    };
}
