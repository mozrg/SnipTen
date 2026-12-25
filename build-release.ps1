param(
    [string]$Version = "1.0.15",
    [switch]$SelfContained,
    [switch]$BuildAll
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$outDir = Join-Path $root "release"
$payloadDir = Join-Path $root "src\SnipTen.Installer\Payload"
$payloadGz = Join-Path $payloadDir "SnipTen.exe.gz"

New-Item -ItemType Directory -Force -Path $outDir, $payloadDir | Out-Null

function Build-Flavor([bool]$isStandalone) {
    $label = if ($isStandalone) { "Standalone (no .NET required)" } else { "Framework-dependent (.NET 8)" }
    $suffix = if ($isStandalone) { "-Standalone" } else { "" }
    $flavorTag = if ($isStandalone) { "standalone" } else { "framework" }
    $appStage = Join-Path $root ("artifacts\app" + $suffix)
    $setupStage = Join-Path $root ("artifacts\setup" + $suffix)

    New-Item -ItemType Directory -Force -Path $appStage, $setupStage | Out-Null

    $scFlag = if ($isStandalone) { "--self-contained" } else { "--no-self-contained" }
    $extraProps = @(
        "-p:PublishSingleFile=true",
        "-p:DebugType=none",
        "-p:DebugSymbols=false",
        "-p:Version=$Version",
        "-p:AssemblyVersion=$Version.0",
        "-p:FileVersion=$Version.0",
        "-p:SnipTenBuildFlavor=$flavorTag"
    )
    if ($isStandalone) {
        $extraProps += "-p:IncludeNativeLibrariesForSelfExtract=true"
        $extraProps += "-p:EnableCompressionInSingleFile=true"
    }

    Write-Host "`n[1/3] Publishing SnipTen$suffix.exe v$Version ($label)..." -ForegroundColor Cyan
    dotnet publish (Join-Path $root "src\SnipTen\SnipTen.csproj") -c Release -r win-x64 $scFlag @extraProps -o $appStage
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $appExe = Join-Path $appStage "SnipTen.exe"
    Copy-Item $appExe (Join-Path $outDir "SnipTen$suffix.exe") -Force

    Write-Host "[2/3] Compressing payload into installer..." -ForegroundColor Cyan
    $inStream = [IO.File]::OpenRead($appExe)
    $outStream = [IO.File]::Create($payloadGz)
    $gzip = New-Object IO.Compression.GZipStream($outStream, [IO.Compression.CompressionLevel]::Optimal)
    $inStream.CopyTo($gzip)
    $gzip.Dispose(); $outStream.Dispose(); $inStream.Dispose()

    Write-Host "[3/3] Building universal net48 SnipTenSetup$suffix.exe v$Version ($label)..." -ForegroundColor Cyan
    $setupProps = @(
        "-p:DebugType=none",
        "-p:DebugSymbols=false",
        "-p:Version=$Version",
        "-p:AssemblyVersion=$Version.0",
        "-p:FileVersion=$Version.0"
    )
    dotnet build (Join-Path $root "src\SnipTen.Installer\SnipTen.Installer.csproj") -c Release @setupProps -o $setupStage
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Copy-Item (Join-Path $setupStage "SnipTenSetup.exe") (Join-Path $outDir "SnipTenSetup$suffix.exe") -Force
}

if ($BuildAll) {
    Build-Flavor $false
    Build-Flavor $true
} else {
    Build-Flavor ([bool]$SelfContained)
}

# Generate SHA256SUMS.txt for strict updater integrity verification
$sumsPath = Join-Path $outDir "SHA256SUMS.txt"
$exeFiles = Get-ChildItem $outDir -Filter "*.exe" | Sort-Object Name
$sumLines = foreach ($f in $exeFiles) {
    $hash = (Get-FileHash -Path $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $($f.Name)"
}
Set-Content -Path $sumsPath -Value ($sumLines -join "`n") -Encoding UTF8

Write-Host "`nRelease artifacts ready in $outDir :" -ForegroundColor Green
Get-ChildItem $outDir | Select-Object Name, Length
