param(
    [switch]$Release,
    [switch]$PublishWindows,
    [switch]$SkipAndroid,
    [switch]$SkipWindows,
    [switch]$InstallToDevice,
    [string]$AdbTarget = ""
)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path

if (-not $SkipWindows) {
    $dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
    $dotnet = if ($dotnetCmd) { $dotnetCmd.Source } else { "dotnet" }
    $userDotnet = Join-Path $env:USERPROFILE ".dotnet\dotnet.exe"
    if (Test-Path $userDotnet) {
        $dotnet = $userDotnet
    }

    $cfg = if ($Release -or $PublishWindows) { "Release" } else { "Debug" }
    Write-Host "=== Building BrokenMic Windows ($cfg) ===" -ForegroundColor Cyan
    & $dotnet build "$Root\windows\BrokenMic.sln" -c $cfg
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    Write-Host "=== Running Windows Test Suite ===" -ForegroundColor Cyan
    & $dotnet test "$Root\windows\BrokenMic.Tests\BrokenMic.Tests.csproj" -c $cfg --no-build
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    if ($PublishWindows) {
        $releaseDir = Join-Path $Root "release"
        $standaloneStage = Join-Path $Root "windows\BrokenMic.Setup\obj\win_standalone"
        $portableStage = Join-Path $Root "windows\BrokenMic.Setup\obj\win_portable"
        $setupAppStage = Join-Path $Root "windows\BrokenMic.Setup\obj\setup_app_stage"
        $setupOutStage = Join-Path $Root "windows\BrokenMic.Setup\obj\setup_out"
        $payloadDir = Join-Path $Root "windows\BrokenMic.Setup\Payload"
        $payloadZip = Join-Path $payloadDir "BrokenMic.zip"

        foreach ($d in @($standaloneStage, $portableStage, $setupAppStage, $setupOutStage)) {
            if (Test-Path $d) { Remove-Item -Recurse -Force $d }
        }
        New-Item -ItemType Directory -Force -Path $releaseDir, $standaloneStage, $portableStage, $setupAppStage, $setupOutStage, $payloadDir | Out-Null

        Write-Host "=== Publishing Windows Standalone Single-File EXE ===" -ForegroundColor Cyan
        & $dotnet publish "$Root\windows\BrokenMic.App\BrokenMic.App.csproj" `
            -c Release -r win-x64 --self-contained true `
            -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
            -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
            -o $standaloneStage
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

        Write-Host "=== Publishing Windows Portable Package ===" -ForegroundColor Cyan
        & $dotnet publish "$Root\windows\BrokenMic.App\BrokenMic.App.csproj" `
            -c Release -r win-x64 --self-contained false `
            -p:DebugType=None -p:DebugSymbols=false `
            -o $portableStage
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

        Write-Host "=== Packaging Windows Installer Payload (Self-Contained Multi-File) ===" -ForegroundColor Cyan
        & $dotnet publish "$Root\windows\BrokenMic.App\BrokenMic.App.csproj" `
            -c Release -r win-x64 --self-contained true `
            -p:PublishSingleFile=false -p:DebugType=None -p:DebugSymbols=false `
            -o $setupAppStage
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

        if (Test-Path $payloadZip) { Remove-Item -Force $payloadZip }
        Compress-Archive -Path "$setupAppStage\*" -DestinationPath $payloadZip -CompressionLevel Optimal

        Write-Host "=== Publishing Windows Setup Installer (BrokenMic-Windows-x64-Setup.exe) ===" -ForegroundColor Cyan
        & $dotnet publish "$Root\windows\BrokenMic.Setup\BrokenMic.Setup.csproj" `
            -c Release -r win-x64 --self-contained true `
            -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
            -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
            -o $setupOutStage
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

        Copy-Item (Join-Path $standaloneStage "BrokenMic.exe") (Join-Path $releaseDir "BrokenMic-Windows-x64-Standalone.exe") -Force
        Compress-Archive -Path "$portableStage\*" -DestinationPath (Join-Path $releaseDir "BrokenMic-Windows-x64-Portable.zip") -Force
        Copy-Item (Join-Path $setupOutStage "BrokenMic-Setup.exe") (Join-Path $releaseDir "BrokenMic-Windows-x64-Setup.exe") -Force

        Write-Host "Windows Release Assets Ready in $releaseDir" -ForegroundColor Green
    }
}

if (-not $SkipAndroid) {
    Write-Host "=== Building BrokenMic Android APK ===" -ForegroundColor Cyan
    if (-not $env:JAVA_HOME -or -not (Test-Path "$env:JAVA_HOME\bin\javac.exe")) {
        $jdk = "C:\Program Files\Eclipse Adoptium\jdk-17.0.20.8-hotspot"
        if (Test-Path $jdk) { $env:JAVA_HOME = $jdk }
    }
    if (-not $env:ANDROID_HOME) {
        $env:ANDROID_HOME = "$env:LOCALAPPDATA\Android\Sdk"
    }
    $env:PATH = "$env:JAVA_HOME\bin;$env:PATH"

    $gradle = Get-ChildItem "$env:USERPROFILE\.gradle\wrapper\dists\gradle-8.13-bin" -Recurse -Filter "gradle.bat" -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
    if (-not $gradle) {
        $gradle = "gradle"
    }

    Push-Location "$Root\android"
    try {
        $task = if ($Release) { "assembleRelease" } else { "assembleDebug" }
        & $gradle $task --no-daemon
    } finally {
        Pop-Location
    }

    $apk = if ($Release) {
        "$Root\android\app\build\outputs\apk\release\app-release-unsigned.apk"
    } else {
        "$Root\android\app\build\outputs\apk\debug\app-debug.apk"
    }
    Write-Host "APK Ready: $apk" -ForegroundColor Green

    if ($InstallToDevice -and (Test-Path $apk)) {
        $adbArgs = @()
        if ($AdbTarget) { $adbArgs += @("-s", $AdbTarget) }
        $adbArgs += @("install", "-r", $apk)
        Write-Host "=== Installing APK via ADB ===" -ForegroundColor Cyan
        & adb @adbArgs
    }
}
