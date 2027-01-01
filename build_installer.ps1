$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$BuildDir = Join-Path $Root "build"
$StageDir = Join-Path $BuildDir "installer_stage"
$ReleaseDir = Join-Path $Root "release"
$IssFile = Join-Path $Root "installer\JamesDSP.iss"

Write-Host "========================================" -ForegroundColor Magenta
Write-Host "  JamesDSP for Windows - Installer Build" -ForegroundColor Magenta
Write-Host "========================================" -ForegroundColor Magenta

# 1. Stop running app instances to avoid file locks
Get-Process -Name "JamesDSP.App" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 300

# 2. Ensure app.ico exists
$IcoPath = Join-Path $Root "installer\app.ico"
$AppIcoPath = Join-Path $Root "src\JamesDSP.App\Assets\app.ico"
if (-not (Test-Path $IcoPath) -or -not (Test-Path $AppIcoPath)) {
    Write-Host "`n[ICON] Generating Material 3 app.ico..." -ForegroundColor Cyan
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Root "installer\generate_icon.ps1")
    if ($LASTEXITCODE -ne 0) { throw "Icon generation failed" }
}

# 3. Full native + .NET build and test suite
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Root "build.ps1")
if ($LASTEXITCODE -ne 0) { throw "build.ps1 failed" }

# 4. Self-contained win-x64 staging for Inno Setup
Write-Host "`n[STAGE] Publishing self-contained win-x64 payload to $StageDir..." -ForegroundColor Cyan
if (Test-Path $StageDir) { Remove-Item -Recurse -Force $StageDir }
New-Item -ItemType Directory -Force -Path $StageDir | Out-Null

& dotnet publish (Join-Path $Root "src\JamesDSP.App\JamesDSP.App.csproj") `
    -c Release -r win-x64 --self-contained true -o $StageDir --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish JamesDSP.App failed" }

& dotnet publish (Join-Path $Root "src\JamesDSP.Configurator\JamesDSP.Configurator.csproj") `
    -c Release -r win-x64 --self-contained true -o $StageDir --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish JamesDSP.Configurator failed" }

Copy-Item -Force (Join-Path $BuildDir "JamesDSPAPO.dll"), (Join-Path $BuildDir "libjamesdsp_ui.dll") $StageDir
Copy-Item -Recurse -Force (Join-Path $Root "assets") (Join-Path $StageDir "assets")
Copy-Item -Force (Join-Path $Root "third_party\libjamesdsp\LICENSE") (Join-Path $StageDir "LICENSE.libjamesdsp.txt")

# Remove debug symbols to keep installer compact
Get-ChildItem -Path $StageDir -Filter "*.pdb" -Recurse | Remove-Item -Force

# 5. Smoke-test staged self-contained Configurator
Write-Host "`n[SMOKE] Testing staged JamesDSP.Configurator.exe --diagnose..." -ForegroundColor Cyan
$diagOut = & (Join-Path $StageDir "JamesDSP.Configurator.exe") --diagnose
if ($LASTEXITCODE -ne 0) { throw "Staged Configurator --diagnose failed with exit code $LASTEXITCODE" }
Write-Output $diagOut

# 6. Locate Inno Setup 6 compiler (ISCC.exe)
$iscc = $null
$cmd = Get-Command "ISCC.exe" -ErrorAction SilentlyContinue
if ($cmd) { $iscc = $cmd.Source }
if (-not $iscc) {
    foreach ($cand in @(
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
        "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
        "C:\Program Files\Inno Setup 6\ISCC.exe"
    )) {
        if (Test-Path $cand) { $iscc = $cand; break }
    }
}
if (-not $iscc) { throw "ISCC.exe (Inno Setup 6) not found. Install via: winget install --id JRSoftware.InnoSetup --scope user" }

Write-Host "`n[ISCC] Compiling installer with $iscc..." -ForegroundColor Cyan
if (-not (Test-Path $ReleaseDir)) { New-Item -ItemType Directory -Force -Path $ReleaseDir | Out-Null }
& $iscc $IssFile
if ($LASTEXITCODE -ne 0) { throw "ISCC compilation failed with exit code $LASTEXITCODE" }

# 7. Emit latest.json update manifest (UTF-8 without BOM) & summary
$AppVersion = "1.1.0"
$setupExe = Join-Path $ReleaseDir "JamesDSP_Windows_Setup_${AppVersion}_x64.exe"
if (-not (Test-Path $setupExe)) { throw "Expected installer not found: $setupExe" }
$item = Get-Item $setupExe
$hash = (Get-FileHash -Path $setupExe -Algorithm SHA256).Hash
$manifestPath = Join-Path $ReleaseDir "latest.json"
$manifestObj = [ordered]@{
    version      = $AppVersion
    tag_name     = "v$AppVersion"
    name         = "JamesDSP for Windows $AppVersion"
    published_at = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
    notes        = "JamesDSP for Windows ${AppVersion}: Automatic preset/reverb/EQ/Liveprog/IR selection sync across the UI, built-in GitHub Feedback & Bug Report entry points with sanitized diagnostics, bilingual Issue Templates, and native APO v1.1."
    html_url     = "https://github.com/Ling-san/JamesDSP-Windows/releases/tag/v$AppVersion"
    download_url = $item.Name
    sha256       = $hash.ToLowerInvariant()
    size_bytes   = [int64]$item.Length
}
$manifestJson = $manifestObj | ConvertTo-Json -Depth 4
[System.IO.File]::WriteAllText($manifestPath, $manifestJson, (New-Object System.Text.UTF8Encoding($false)))

Write-Host "`n========================================" -ForegroundColor Green
Write-Host "  Installer Ready!" -ForegroundColor Green
Write-Host "  Path     : $($item.FullName)" -ForegroundColor Green
Write-Host "  Manifest : $manifestPath" -ForegroundColor Green
Write-Host "  Size     : $([Math]::Round($item.Length / 1MB, 2)) MB ($($item.Length) bytes)" -ForegroundColor Green
Write-Host "  SHA256   : $hash" -ForegroundColor Green
Write-Host "========================================" -ForegroundColor Green
