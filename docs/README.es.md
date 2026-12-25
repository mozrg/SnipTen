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
  Aplicación nativa de capturas, anotación y vídeo en GPU para <b>Windows 10</b> (y Windows 11), con la comodidad de Recortes de <b>Windows 11</b>, editor NLE integrado y ~6 MB de RAM en la bandeja.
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

- **7 modos de captura**: rectángulo, ventana, pantalla completa, forma libre, **captura con desplazamiento** (`Ctrl+Shift+L`), **regla de píxeles** (`R` / `Ctrl+Shift+M`) y **grabación de vídeo** (`Ctrl+Shift+V`, complemento opcional).
- **Vídeo GPU modular + editor NLE (complemento ~32 MB)**: **MP4**, **GIF**, **WebM**, DXGI `ddagrab`, **NVIDIA NVENC / AMD AMF / Intel QuickSync** (respaldo CPU), volumen separado de sistema y micrófono (`10–200%`), corte (`S`), reordenar clips, zoom de línea de tiempo `1×–8×`, recorte de cuadro, velocidad `0.5×–2×` y compresión para chats.
- **Editor completo**: seleccionar, redimensionar y duplicar (`Ctrl+D`), **rotar 90°, voltear, tamaño y autorrecorte de bordes**, **collage «Antes / Después»**, Spotlight, lupa de detalle, pasos `1, 2, 3`, desenfoque y marca de agua.
- **Ocultar datos personales con OCR**, **exportación estilizada** (`Ctrl+Shift+B`), **OCR local + traductor de 12 idiomas** (`Ctrl+Shift+T`) y **lector QR** (`Ctrl+Shift+Q`).
- **Lupa (`1.2×–26×`) y cuentagotas HEX independientes**, bandeja personalizable, historial, 3 sonidos suaves de obturador (+ `.wav` propio), memoria de modos, cualquier atajo y **7 formatos** (`PNG`, `JPEG`, `BMP`, `GIF`, `TIFF`, `ICO`, `PDF`).

## Instalación

El instalador universal funciona en `.NET Framework 4.8` integrado en Windows y arranca en cualquier Windows 10/11 sin `.NET 8` ([Releases](https://github.com/mozrg/SnipTen/releases)):
- **`SnipTenSetup-Standalone.exe`** (~65 MB) — todo incluido **sin instalar .NET**;
- **`SnipTenSetup.exe`** (~7 MB) — compacto, instala .NET 8 automáticamente (SHA-512 verificado) si falta;
- o portátiles `SnipTen-Standalone.exe` / `SnipTen.exe`.

## Licencia

[MIT License](../LICENSE).
