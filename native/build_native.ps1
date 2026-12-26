$ErrorActionPreference = "Stop"

$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$Root = Split-Path -Parent $ScriptDir
$BuildDir = Join-Path $Root "build"
$ObjDir = Join-Path $BuildDir "obj"
$LibJdspDir = Join-Path $Root "third_party\libjamesdsp"
$JdspSrc = Join-Path $LibJdspDir "jamesdsp\jdsp"

New-Item -ItemType Directory -Force -Path $BuildDir, $ObjDir | Out-Null

# Collect libjamesdsp C sources (matching JDSP4Linux/libjamesdsp/libjamesdsp.pro)
$CSources = @(
    "$JdspSrc\Effects\arbEqConv.c",
    "$JdspSrc\Effects\bs2b.c",
    "$JdspSrc\Effects\convolver1D.c",
    "$JdspSrc\Effects\crossfeed.c",
    "$JdspSrc\Effects\dbb.c",
    "$JdspSrc\Effects\dynamic.c",
    "$JdspSrc\Effects\eel2\cpthread.c",
    "$JdspSrc\Effects\eel2\fft.c",
    "$JdspSrc\Effects\eel2\nseel-compiler.c",
    "$JdspSrc\Effects\eel2\nseel-ram.c",
    "$JdspSrc\Effects\eel2\numericSys\FFTConvolver.c",
    "$JdspSrc\Effects\eel2\numericSys\FilterDesign\cos_fib_paraunitary.c",
    "$JdspSrc\Effects\eel2\numericSys\FilterDesign\eqnerror.c",
    "$JdspSrc\Effects\eel2\numericSys\FilterDesign\firls.c",
    "$JdspSrc\Effects\eel2\numericSys\FilterDesign\generalFdesign.c",
    "$JdspSrc\Effects\eel2\numericSys\FilterDesign\polyphaseASRC.c",
    "$JdspSrc\Effects\eel2\numericSys\FilterDesign\polyphaseFilterbank.c",
    "$JdspSrc\Effects\eel2\numericSys\MersenneTwister.c",
    "$JdspSrc\Effects\eel2\numericSys\SolveLinearSystem\inv.c",
    "$JdspSrc\Effects\eel2\numericSys\SolveLinearSystem\mldivide.c",
    "$JdspSrc\Effects\eel2\numericSys\SolveLinearSystem\mrdivide.c",
    "$JdspSrc\Effects\eel2\numericSys\SolveLinearSystem\pinv.c",
    "$JdspSrc\Effects\eel2\numericSys\SolveLinearSystem\qr_fact.c",
    "$JdspSrc\Effects\eel2\numericSys\codelet.c",
    "$JdspSrc\Effects\eel2\numericSys\cpoly.c",
    "$JdspSrc\Effects\eel2\numericSys\libsamplerate\samplerate.c",
    "$JdspSrc\Effects\eel2\numericSys\libsamplerate\src_sinc.c",
    "$JdspSrc\Effects\eel2\numericSys\libsamplerate\src_linear.c",
    "$JdspSrc\Effects\eel2\numericSys\quadprog.c",
    "$JdspSrc\Effects\eel2\numericSys\solvopt.c",
    "$JdspSrc\Effects\eel2\s_str.c",
    "$JdspSrc\Effects\eel2\y.tab.c",
    "$JdspSrc\Effects\liveprogWrapper.c",
    "$JdspSrc\Effects\reverb.c",
    "$JdspSrc\Effects\stereoEnhancement.c",
    "$JdspSrc\Effects\vacuumTube.c",
    "$JdspSrc\Effects\vdc.c",
    "$JdspSrc\Effects\multimodalEQ.c",
    "$JdspSrc\binaryBlobs.c",
    "$JdspSrc\generalDSP\ArbFIRGen.c",
    "$JdspSrc\generalDSP\TwoStageFFTConvolver.c",
    "$JdspSrc\generalDSP\digitalFilters.c",
    "$JdspSrc\generalDSP\generalProg.c",
    "$JdspSrc\generalDSP\interpolation.c",
    "$JdspSrc\generalDSP\spectralInterpolatorFloat.c",
    "$JdspSrc\jdspController.c",
    "$LibJdspDir\EELStdOutExtension.c",
    "$LibJdspDir\JdspImpResToolbox.c",
    "$Root\native\common\PrintfStdOutExtensionWin.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\atox.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\constant.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\cxaop.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\cxbasic.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\cxconstant.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\cxconvf.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\cxexp.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\cxhypb.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\cxidiv.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\cxpow.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\cxprcmp.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\cxtrig.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\hpaconf.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\prcxpr.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\print.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\prxpr.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\sfmod.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\shift.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\xadd.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\xchcof.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\xdiv.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\xevtch.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\xexp.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\xfmod.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\xfrac.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\xhypb.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\xivhypb.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\xivtrg.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\xlog.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\xmul.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\xneg.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\xprcmp.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\xpwr.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\xsigerr.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\xsqrt.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\xtodbl.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\xtoflt.c",
    "$JdspSrc\Effects\eel2\numericSys\HPFloat\xtrig.c"
)

$IncFlags = @(
    "-I$JdspSrc",
    "-I$LibJdspDir\jamesdsp",
    "-I$LibJdspDir",
    "-I$Root\native\common"
)

$CFlags = @(
    "-std=gnu11", "-O2", "-w",
    "-Wno-error=incompatible-pointer-types",
    "-Wno-error=implicit-int",
    "-Wno-error=implicit-function-declaration",
    "-DLIBJAMESDSP_PLUGIN",
    "-DCUSTOM_CMD",
    "-Dprintf=redirected_printf",
    "-DANDROID_LOG_INFO=0",
    "-DJDSP_NO_AUTO_BENCHMARK"
)

$LibObjFiles = @()
Write-Host "[1/4] Compiling libjamesdsp C sources ($($CSources.Count) files)..." -ForegroundColor Cyan
foreach ($src in $CSources) {
    if (-not (Test-Path $src)) {
        throw "Missing source file: $src"
    }
    $rel = $src.Substring($Root.Length + 1).Replace('\', '_').Replace('/', '_').Replace('.', '_')
    $obj = Join-Path $ObjDir "$rel.o"
    $LibObjFiles += $obj
    if (-not (Test-Path $obj) -or (Get-Item $src).LastWriteTime -gt (Get-Item $obj).LastWriteTime) {
        & gcc @CFlags @IncFlags -c $src -o $obj
        if ($LASTEXITCODE -ne 0) {
            throw "Failed compiling C file: $src"
        }
    }
}

$StaticLib = Join-Path $BuildDir "libjamesdsp.a"
Write-Host "[2/4] Archiving $StaticLib..." -ForegroundColor Cyan
if (Test-Path $StaticLib) { Remove-Item $StaticLib -Force }
& ar rcs $StaticLib @LibObjFiles
if ($LASTEXITCODE -ne 0) { throw "ar failed" }

$CppFlags = @(
    "-std=c++17", "-O2", "-Wall", "-Wextra",
    "-DUNICODE", "-D_UNICODE",
    "-DLIBJAMESDSP_PLUGIN", "-DCUSTOM_CMD", "-DJDSP_NO_AUTO_BENCHMARK"
)

$CommonCpp = @(
    "$Root\native\common\IpcSharedState.cpp",
    "$Root\native\common\DspConfig.cpp",
    "$Root\native\common\DspEngineWrapper.cpp"
)

$CommonObjs = @()
foreach ($src in $CommonCpp) {
    $name = [IO.Path]::GetFileNameWithoutExtension($src)
    $obj = Join-Path $ObjDir "common_$name.o"
    $CommonObjs += $obj
    & g++ @CppFlags @IncFlags -c $src -o $obj
    if ($LASTEXITCODE -ne 0) { throw "Failed compiling $src" }
}

$ApoDll = Join-Path $BuildDir "JamesDSPAPO.dll"
Write-Host "[3/4] Linking $ApoDll..." -ForegroundColor Cyan
$ApoCpp = @(
    "$Root\native\apo\JamesDSPAPO.cpp",
    "$Root\native\apo\ClassFactory.cpp",
    "$Root\native\apo\DllMain.cpp"
)
$ApoObjs = @()
foreach ($src in $ApoCpp) {
    $name = [IO.Path]::GetFileNameWithoutExtension($src)
    $obj = Join-Path $ObjDir "apo_$name.o"
    $ApoObjs += $obj
    & g++ @CppFlags @IncFlags -c $src -o $obj
    if ($LASTEXITCODE -ne 0) { throw "Failed compiling $src" }
}
& g++ -shared -o $ApoDll @ApoObjs @CommonObjs $StaticLib "$Root\native\apo\JamesDSPAPO.def" `
    -static -static-libgcc -static-libstdc++ `
    -lole32 -loleaut32 -luuid -ladvapi32 -lshlwapi -lm "-Wl,--kill-at"
if ($LASTEXITCODE -ne 0) { throw "Failed linking JamesDSPAPO.dll" }

$UiDll = Join-Path $BuildDir "libjamesdsp_ui.dll"
Write-Host "[4/4] Linking $UiDll..." -ForegroundColor Cyan
$UiObj = Join-Path $ObjDir "ui_bridge.o"
& g++ @CppFlags @IncFlags -c "$Root\native\ui_bridge\UiBridge.cpp" -o $UiObj
if ($LASTEXITCODE -ne 0) { throw "Failed compiling UiBridge.cpp" }
& g++ -shared -o $UiDll $UiObj @CommonObjs $StaticLib "$Root\native\ui_bridge\UiBridge.def" `
    -static -static-libgcc -static-libstdc++ `
    -lole32 -loleaut32 -luuid -ladvapi32 -lshlwapi -lm
if ($LASTEXITCODE -ne 0) { throw "Failed linking libjamesdsp_ui.dll" }

Write-Host "Native build completed successfully!" -ForegroundColor Green
Get-Item $ApoDll, $UiDll | Select-Object Name, Length
