param(
    [string]$Configuration = "Release",
    [string]$RevitVersion = "2024"
)

$ErrorActionPreference = "Stop"
$env:PATH = "C:\Program Files\dotnet;" + $env:PATH

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Split-Path -Parent $scriptDir
$sln = Join-Path $repoRoot "HT.PrecastModel.sln"
$csproj = Join-Path $repoRoot "src\HT.PrecastModel\HT.PrecastModel.csproj"

$tfm = if ($RevitVersion -eq "2024") { "net48" } else { "net8.0-windows" }
Write-Host "==> 1/3 Running full clean Release build (Revit $RevitVersion / $tfm)..." -ForegroundColor Cyan
dotnet build $csproj -c $Configuration --no-incremental -p:RevitVersion=$RevitVersion
if ($LASTEXITCODE -ne 0) { throw "Build failed!" }

Write-Host "==> 2/3 Running Unit Tests..." -ForegroundColor Cyan
dotnet test $sln -c $Configuration --verbosity minimal
if ($LASTEXITCODE -ne 0) { throw "Unit tests failed!" }

Write-Host "==> 3/3 Packaging release/Revit$RevitVersion..." -ForegroundColor Cyan
$releaseDir = Join-Path $repoRoot "release\Revit$RevitVersion"
New-Item -ItemType Directory -Path $releaseDir -Force | Out-Null

$dllSrc = Join-Path $repoRoot "src\HT.PrecastModel\bin\$Configuration\$tfm\HT.PrecastModel.dll"
$addinSrc = Join-Path $repoRoot "src\HT.PrecastModel\HT.PrecastModel.addin"

Copy-Item $dllSrc (Join-Path $releaseDir "HT.PrecastModel.dll") -Force
Copy-Item $addinSrc (Join-Path $releaseDir "HT.PrecastModel.addin") -Force

$batContent = @"
@echo off
setlocal
set "ADDIN_ROOT=%APPDATA%\Autodesk\Revit\Addins\$RevitVersion"
set "PLUGIN_DIR=%ADDIN_ROOT%\HT.PrecastModel"

if not exist "%PLUGIN_DIR%" mkdir "%PLUGIN_DIR%"
copy /Y "%~dp0HT.PrecastModel.dll" "%PLUGIN_DIR%\HT.PrecastModel.dll" >nul
if errorlevel 1 (
    echo [ERROR] Khong the ghi de HT.PrecastModel.dll - Hay dong Revit $RevitVersion truoc khi cai!
    pause
    exit /b 1
)
copy /Y "%~dp0HT.PrecastModel.addin" "%ADDIN_ROOT%\HT.PrecastModel.addin" >nul

echo.
echo [OK] Da cai dat thanh cong HT.PrecastModel cho Revit $RevitVersion!
echo     DLL   : %PLUGIN_DIR%\HT.PrecastModel.dll
echo     Addin : %ADDIN_ROOT%\HT.PrecastModel.addin
echo.
echo Hay mo Revit $RevitVersion -> tab "HT Tool C#" -> nut "Precast Model".
pause
"@
[System.IO.File]::WriteAllText((Join-Path $releaseDir "Install_Revit${RevitVersion}_NoSDK.bat"), $batContent, (New-Object System.Text.UTF8Encoding($false)))

Write-Host "==> Package ready at: $releaseDir" -ForegroundColor Green
Get-ChildItem $releaseDir | Select-Object Name, Length, LastWriteTime | Format-Table -AutoSize
