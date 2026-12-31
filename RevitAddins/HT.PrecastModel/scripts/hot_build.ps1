param(
    [string]$Configuration = "Release",
    [string]$RevitVersion = "2024"
)

$ErrorActionPreference = "Stop"
$env:PATH = "C:\Program Files\dotnet;" + $env:PATH

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Split-Path -Parent $scriptDir
$csproj = Join-Path $repoRoot "src\HT.PrecastModel\HT.PrecastModel.csproj"

$stamp = Get-Date -Format "yyyyMMdd_HHmmss"
$hotName = "HT.PrecastModel.Hot_$stamp"

$hotDir = Join-Path $env:LOCALAPPDATA "HPCE\HotReload\HT.PrecastModel"
New-Item -ItemType Directory -Path $hotDir -Force | Out-Null

# Clean up old unlocked hot-reload DLLs quietly
Get-ChildItem $hotDir -Filter "HT.PrecastModel.Hot_*.dll" -ErrorAction SilentlyContinue | ForEach-Object {
    try { Remove-Item $_.FullName -Force -ErrorAction Stop } catch {}
}

$tfm = if ($RevitVersion -eq "2024") { "net48" } else { "net8.0-windows" }

Write-Host "==> Hot-building $hotName ($Configuration, Revit $RevitVersion / $tfm)..." -ForegroundColor Cyan
# --no-incremental forces WPF MarkupCompilePass1 to regenerate *.g.cs Pack URIs with the new $hotName
dotnet build $csproj -c $Configuration --no-incremental -p:RevitVersion=$RevitVersion -p:AssemblyName=$hotName
if ($LASTEXITCODE -ne 0) {
    throw "Hot build failed with exit code $LASTEXITCODE"
}

$builtDll = Join-Path $repoRoot "src\HT.PrecastModel\bin\$Configuration\$tfm\$hotName.dll"
if (-not (Test-Path $builtDll)) {
    throw "Built hot DLL not found: $builtDll"
}

$dstDll = Join-Path $hotDir "$hotName.dll"
Copy-Item $builtDll $dstDll -Force
Remove-Item $builtDll -Force -ErrorAction SilentlyContinue

$latestTxt = Join-Path $hotDir "latest.txt"
[System.IO.File]::WriteAllText($latestTxt, $dstDll, (New-Object System.Text.UTF8Encoding($false)))

$repoTxt = Join-Path $hotDir "repo_path.txt"
[System.IO.File]::WriteAllText($repoTxt, $repoRoot, (New-Object System.Text.UTF8Encoding($false)))

Write-Host "==> Hot-Reload DLL ready (NO Revit restart needed):" -ForegroundColor Green
Write-Host "    DLL    : $dstDll"
Write-Host "    Latest : $latestTxt"
