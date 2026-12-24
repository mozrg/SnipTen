<p align="center">
  <img src="../src/SnipTen/Assets/logo.svg" width="96" height="96" alt="SnipTen Logo"/>
</p>

<h1 align="center">SnipTen</h1>

<p align="center">
  <a href="../README.md">Русский</a> •
  <a href="README.en.md">English</a> •
  <a href="README.uk.md">Українська</a> •
  <a href="README.de.md">Deutsch</a> •
  <b>Español</b> •
  <a href="README.fr.md">Français</a>
</p>

<p align="center">
  Aplicación nativa de capturas y anotaciones para <b>Windows 10</b>, que combina la experiencia de Recortes de <b>Windows 11</b> con la rapidez de edición en pantalla estilo <b>Lightshot</b>.
</p>

<p align="center">
  <a href="https://snipten-web.vercel.app"><b>Sitio web (snipten-web.vercel.app)</b></a> •
  <a href="https://github.com/mozrg/SnipTen/releases/latest">Descargar última versión</a> •
  <a href="../CHANGELOG.md">Historial de cambios</a>
</p>

<p align="center">
  <img src="../web/screenshots/real-editor.png" alt="SnipTen" width="760"/>
</p>

---

## Características

- **5 modos de captura**: rectángulo, ventana, pantalla completa, forma libre y **regla de píxeles** (`R` / `Ctrl+Shift+M`).
- **Cualquier atajo personalizado**: asigna cualquier tecla y combinación (`Ctrl`, `Shift`, `Alt`, `Win`, `Impr Pant`, `Supr`, `F1–F24`, teclas multimedia).
- **Edición rápida en pantalla y editor completo**: bolígrafo, resaltador, formas, texto, pixelado/desenfoque, pasos numerados `1, 2, 3`, recorte y borrador.
- **Ocultar datos personales con OCR en 1 clic**: detecta correos, teléfonos y tarjetas (revisa la imagen antes de compartir).
- **Exportación estilizada** (`Ctrl+Shift+B`): fondo degradado, márgenes, bordes redondeados, sombra y proporciones (`Auto`, `16:9`, `4:3`, `1:1`).
- **OCR local mejorado para temas oscuros + traductor de 12 idiomas** (`Ctrl+Shift+T`).
- **Lector de códigos QR** (`Ctrl+Shift+Q`), **lupa con zoom en rueda y HEX**, fijar encima (`Ctrl+P`), arrastrar a Telegram/Discord y exportar en **7 formatos** (`PNG`, `JPEG`, `BMP`, `GIF`, `TIFF`, `ICO`, `PDF`).
- **6 idiomas**, selección de idioma en el paso 0 del instalador `SnipTenSetup.exe`, actualizaciones automáticas y ~6 MB de RAM en la bandeja.

## Privacidad y seguridad

- El **OCR** y la **ocultación automática** funcionan totalmente en local; tras editar u ocultar datos, SnipTen sobrescribe automáticamente el archivo en `Screenshots`.
- La **traducción** es opcional y envía texto por internet (**Google Translate** / **MyMemory**). Evita traducir datos personales.
- **Verificación SHA-256** antes de ejecutar actualizaciones; en modo administrador se descargan en `%ProgramData%\SnipTen\Updates` (solo Administradores/SYSTEM) y el modo juegos usa reinicio manual con UAC.

## Instalación

1. Descarga desde [Releases](https://github.com/mozrg/SnipTen/releases):
   - **`SnipTenSetup.exe`** (~7 MB, requiere [.NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/8.0));
   - **`SnipTenSetup-Standalone.exe`** (versión autónoma **sin instalar .NET**);
   - o las versiones portátiles `SnipTen.exe` / `SnipTen-Standalone.exe`.
2. Elige tu idioma en el paso 0, ajusta tus preferencias en el paso 2 e instala sin permisos de administrador.

## Licencia

[MIT License](../LICENSE).
