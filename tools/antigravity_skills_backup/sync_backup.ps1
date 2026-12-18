#requires -Version 5.1
<#
.SYNOPSIS
    Syncs custom Antigravity rules, standalone skills, and upgraded plugin skills
    from $env:USERPROFILE\.gemini\config into this repository backup folder.
#>
[CmdletBinding()]
param(
    [string]$ConfigRoot = (Join-Path $env:USERPROFILE ".gemini\config")
)

$ErrorActionPreference = "Stop"
$BackupRoot = $PSScriptRoot

function Sync-CleanTree {
    param(
        [Parameter(Mandatory = $true)][string]$SourceDir,
        [Parameter(Mandatory = $true)][string]$DestDir
    )
    if (-not (Test-Path -LiteralPath $SourceDir)) {
        Write-Warning "Source missing, skipped: $SourceDir"
        return 0
    }
    if (Test-Path -LiteralPath $DestDir) {
        Remove-Item -LiteralPath $DestDir -Recurse -Force
    }
    New-Item -ItemType Directory -Path $DestDir -Force | Out-Null

    $count = 0
    $files = Get-ChildItem -LiteralPath $SourceDir -Recurse -File | Where-Object {
        $_.FullName -notmatch '\\__pycache__(\\|$)' -and $_.Extension -ne '.pyc'
    }
    foreach ($file in $files) {
        $rel = $file.FullName.Substring($SourceDir.Length).TrimStart('\', '/')
        $target = Join-Path $DestDir $rel
        $parent = Split-Path -Path $target -Parent
        if (-not (Test-Path -LiteralPath $parent)) {
            New-Item -ItemType Directory -Path $parent -Force | Out-Null
        }
        Copy-Item -LiteralPath $file.FullName -Destination $target -Force
        $count++
    }
    return $count
}

$total = 0
$total += Sync-CleanTree -SourceDir (Join-Path $ConfigRoot "rules") -DestDir (Join-Path $BackupRoot "rules")
$total += Sync-CleanTree -SourceDir (Join-Path $ConfigRoot "skills") -DestDir (Join-Path $BackupRoot "skills")
$total += Sync-CleanTree `
    -SourceDir (Join-Path $ConfigRoot "plugins\antigravity-kit-plugin\skills\ui-ux-pro-max") `
    -DestDir (Join-Path $BackupRoot "plugin_overrides\antigravity-kit-plugin\skills\ui-ux-pro-max")

$superpowers = @(
    "brainstorming",
    "subagent-driven-development",
    "executing-plans",
    "writing-plans",
    "finishing-a-development-branch",
    "using-git-worktrees"
)
foreach ($sp in $superpowers) {
    $src = Join-Path $ConfigRoot ("plugins\elite-workflows-and-taste\skills\" + $sp)
    $dst = Join-Path $BackupRoot ("plugin_overrides\elite-workflows-and-taste\skills\" + $sp)
    $total += Sync-CleanTree -SourceDir $src -DestDir $dst
}

Write-Output "Synced $total files into $BackupRoot"
