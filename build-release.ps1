param(
    [string]$Version = "1.0.1",
    [switch]$SelfContained
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$outDir = Join-Path $root "release"
$appStage = Join-Path $root "artifacts\app"
$payloadDir = Join-Path $root "src\SnipTen.Installer\Payload"
$payloadGz = Join-Path $payloadDir "SnipTen.exe.gz"

New-Item -ItemType Directory -Force -Path $outDir, $appStage, $payloadDir | Out-Null

$scFlag = if ($SelfContained) { "--self-contained" } else { "--no-self-contained" }
$extraProps = @("-p:PublishSingleFile=true", "-p:DebugType=none", "-p:DebugSymbols=false", "-p:Version=$Version", "-p:AssemblyVersion=$Version.0", "-p:FileVersion=$Version.0")
if ($SelfContained) {
    $extraProps += "-p:IncludeNativeLibrariesForSelfExtract=true"
}

Write-Host "[1/3] Publishing SnipTen.exe v$Version..." -ForegroundColor Cyan
dotnet publish (Join-Path $root "src\SnipTen\SnipTen.csproj") -c Release -r win-x64 $scFlag @extraProps -o $appStage
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$appExe = Join-Path $appStage "SnipTen.exe"
Copy-Item $appExe (Join-Path $outDir "SnipTen.exe") -Force

Write-Host "[2/3] Compressing payload into installer..." -ForegroundColor Cyan
$inStream = [IO.File]::OpenRead($appExe)
$outStream = [IO.File]::Create($payloadGz)
$gzip = New-Object IO.Compression.GZipStream($outStream, [IO.Compression.CompressionLevel]::Optimal)
$inStream.CopyTo($gzip)
$gzip.Dispose(); $outStream.Dispose(); $inStream.Dispose()

Write-Host "[3/3] Publishing SnipTenSetup.exe v$Version..." -ForegroundColor Cyan
dotnet publish (Join-Path $root "src\SnipTen.Installer\SnipTen.Installer.csproj") -c Release -r win-x64 $scFlag @extraProps -o $outDir
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "`nRelease artifacts ready in $outDir :" -ForegroundColor Green
Get-ChildItem $outDir | Select-Object Name, Length
