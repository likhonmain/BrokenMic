param(
    [switch]$Release,
    [switch]$SkipAndroid,
    [switch]$SkipWindows,
    [switch]$InstallToDevice,
    [string]$AdbTarget = ""
)

$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path

if (-not $SkipWindows) {
    $cfg = if ($Release) { "Release" } else { "Debug" }
    Write-Host "=== Building BrokenMic Windows ($cfg) ===" -ForegroundColor Cyan
    dotnet build "$Root\windows\BrokenMic.sln" -c $cfg
    Write-Host "=== Running Windows Test Suite ===" -ForegroundColor Cyan
    dotnet test "$Root\windows\BrokenMic.Tests\BrokenMic.Tests.csproj" -c $cfg --no-build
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
