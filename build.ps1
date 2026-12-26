$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$BuildDir = Join-Path $Root "build"
$DistDir = Join-Path $Root "dist"

Write-Host "========================================" -ForegroundColor Magenta
Write-Host "  JamesDSP for Windows - Full Build" -ForegroundColor Magenta
Write-Host "========================================" -ForegroundColor Magenta

# 1. Native C/C++ build
& powershell -NoProfile -ExecutionPolicy Bypass -File "$Root\native\build_native.ps1"
if ($LASTEXITCODE -ne 0) { throw "Native build failed" }

# 2. Build & run native APO test harness
Write-Host "`n[TEST 1/2] Running native APO & DSP module verification..." -ForegroundColor Cyan
$HarnessExe = Join-Path $BuildDir "apo_test_harness.exe"
& g++ -std=c++17 -O2 -DUNICODE -D_UNICODE -I"$Root\native\common" `
    "$Root\native\tests\apo_test_harness.cpp" `
    "$BuildDir\obj\common_IpcSharedState.o" `
    "$BuildDir\obj\common_DspConfig.o" `
    -o $HarnessExe -static -static-libgcc -static-libstdc++ `
    -lole32 -loleaut32 -luuid -ladvapi32 -lshlwapi -lm
if ($LASTEXITCODE -ne 0) { throw "Failed building apo_test_harness.exe" }

Push-Location $BuildDir
& .\apo_test_harness.exe
$hrc = $LASTEXITCODE
Pop-Location
if ($hrc -ne 0) { throw "Native APO test harness failed ($hrc)" }

# 3. Build .NET solution (Release)
Write-Host "`n[DOTNET] Building JamesDSP.sln (Release)..." -ForegroundColor Cyan
& dotnet build "$Root\JamesDSP.sln" -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed" }

# 4. Copy native libjamesdsp_ui.dll into test output and run C# tests
Write-Host "`n[TEST 2/2] Running C# unit & ABI verification..." -ForegroundColor Cyan
$TestOut = Join-Path $Root "tests\JamesDSP.Core.Tests\bin\Release\net10.0-windows"
Copy-Item -Force "$BuildDir\libjamesdsp_ui.dll" $TestOut
& dotnet run --project "$Root\tests\JamesDSP.Core.Tests\JamesDSP.Core.Tests.csproj" -c Release --no-build
if ($LASTEXITCODE -ne 0) { throw "C# tests failed" }

# 5. Stage portable package in dist/
Write-Host "`n[DIST] Staging portable package to $DistDir..." -ForegroundColor Cyan
if (Test-Path $DistDir) { Remove-Item -Recurse -Force $DistDir }
New-Item -ItemType Directory -Force -Path $DistDir | Out-Null

$AppBin = Join-Path $Root "src\JamesDSP.App\bin\Release\net10.0-windows"
$CfgBin = Join-Path $Root "src\JamesDSP.Configurator\bin\Release\net10.0-windows"

Copy-Item -Recurse -Force "$AppBin\*" $DistDir
Copy-Item -Force "$CfgBin\JamesDSP.Configurator.exe", "$CfgBin\JamesDSP.Configurator.dll", "$CfgBin\JamesDSP.Configurator.runtimeconfig.json", "$CfgBin\JamesDSP.Configurator.deps.json" $DistDir
Copy-Item -Force "$BuildDir\JamesDSPAPO.dll", "$BuildDir\libjamesdsp_ui.dll" $DistDir
Copy-Item -Recurse -Force "$Root\assets" "$DistDir\assets"
Copy-Item -Force "$Root\third_party\libjamesdsp\LICENSE" "$DistDir\LICENSE.libjamesdsp.txt"

Write-Host "`nBuild & verification complete! Portable dist ready at: $DistDir" -ForegroundColor Green
Get-ChildItem $DistDir | Select-Object Name, Length | Format-Table -AutoSize
