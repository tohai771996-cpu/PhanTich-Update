param(
    [string]$Configuration = "Release",
    [string]$RevitVersion = "2024"
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Split-Path -Parent $scriptDir
$csproj = Join-Path $repoRoot "src\HT.PrecastModel\HT.PrecastModel.csproj"

$tfm = if ($RevitVersion -eq "2024") { "net48" } else { "net8.0-windows" }
Write-Host "==> Building HT.PrecastModel ($Configuration, Revit $RevitVersion / $tfm)..." -ForegroundColor Cyan
dotnet build $csproj -c $Configuration --no-incremental -p:RevitVersion=$RevitVersion
if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE"
}

$outDir = Join-Path $repoRoot "src\HT.PrecastModel\bin\$Configuration\$tfm"
$dllSrc = Join-Path $outDir "HT.PrecastModel.dll"
$addinSrc = Join-Path $repoRoot "src\HT.PrecastModel\HT.PrecastModel.addin"

if (-not (Test-Path $dllSrc)) {
    throw "Built DLL not found at: $dllSrc"
}

$addinRoot = Join-Path $env:APPDATA "Autodesk\Revit\Addins\$RevitVersion"
$pluginDir = Join-Path $addinRoot "HT.PrecastModel"
$addinDst = Join-Path $addinRoot "HT.PrecastModel.addin"

New-Item -ItemType Directory -Path $pluginDir -Force | Out-Null

# Try overwriting the primary DLL; if Revit holds a lock on it, stage a timestamped DLL and point .addin to it
$targetDllName = "HT.PrecastModel.dll"
$targetDllPath = Join-Path $pluginDir $targetDllName

try {
    Copy-Item $dllSrc $targetDllPath -Force -ErrorAction Stop
    # Clean up older staged DLLs when Revit is closed
    Get-ChildItem $pluginDir -Filter "HT.PrecastModel_*.dll" -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
} catch {
    $stamp = Get-Date -Format "yyyyMMdd_HHmmss"
    $targetDllName = "HT.PrecastModel_$stamp.dll"
    $targetDllPath = Join-Path $pluginDir $targetDllName
    Copy-Item $dllSrc $targetDllPath -Force
    Write-Host "==> Primary DLL is locked by running Revit; staged side-by-side: $targetDllName" -ForegroundColor Yellow
}

$addinContent = Get-Content $addinSrc -Raw -Encoding UTF8
$addinContent = $addinContent -replace "<Assembly>[^<]+</Assembly>", "<Assembly>HT.PrecastModel\$targetDllName</Assembly>"
[System.IO.File]::WriteAllText($addinDst, $addinContent, (New-Object System.Text.UTF8Encoding($false)))

Write-Host "==> Installed successfully!" -ForegroundColor Green
Write-Host "    DLL   : $targetDllPath"
Write-Host "    Addin : $addinDst"
Write-Host "    Note  : Restart Revit $RevitVersion to load the updated add-in." -ForegroundColor Yellow
