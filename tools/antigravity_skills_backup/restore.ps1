#requires -Version 5.1
<#
.SYNOPSIS
    Restores backed-up Antigravity rules, standalone skills, and upgraded plugin
    skill overrides into $env:USERPROFILE\.gemini\config.
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [string]$ConfigRoot = (Join-Path $env:USERPROFILE ".gemini\config")
)

$ErrorActionPreference = "Stop"
$BackupRoot = $PSScriptRoot

function Copy-BackupTree {
    param(
        [Parameter(Mandatory = $true)][string]$SourceDir,
        [Parameter(Mandatory = $true)][string]$DestDir
    )
    if (-not (Test-Path -LiteralPath $SourceDir)) {
        return 0
    }
    $count = 0
    $files = Get-ChildItem -LiteralPath $SourceDir -Recurse -File
    foreach ($file in $files) {
        $rel = $file.FullName.Substring($SourceDir.Length).TrimStart('\', '/')
        $target = Join-Path $DestDir $rel
        $parent = Split-Path -Path $target -Parent
        if ($PSCmdlet.ShouldProcess($target, "Restore file")) {
            if (-not (Test-Path -LiteralPath $parent)) {
                New-Item -ItemType Directory -Path $parent -Force | Out-Null
            }
            Copy-Item -LiteralPath $file.FullName -Destination $target -Force
        }
        $count++
    }
    return $count
}

$total = 0
$total += Copy-BackupTree -SourceDir (Join-Path $BackupRoot "rules") -DestDir (Join-Path $ConfigRoot "rules")
$total += Copy-BackupTree -SourceDir (Join-Path $BackupRoot "skills") -DestDir (Join-Path $ConfigRoot "skills")

$overrideUupmSrc = Join-Path $BackupRoot "plugin_overrides\antigravity-kit-plugin\skills\ui-ux-pro-max"
$overrideUupmDst = Join-Path $ConfigRoot "plugins\antigravity-kit-plugin\skills\ui-ux-pro-max"
if (Test-Path -LiteralPath (Join-Path $ConfigRoot "plugins\antigravity-kit-plugin")) {
    $total += Copy-BackupTree -SourceDir $overrideUupmSrc -DestDir $overrideUupmDst
    # Adapt search.py path inside ui-ux-pro-max/SKILL.md when restoring on a different Windows user profile
    $uupmSkillMd = Join-Path $overrideUupmDst "SKILL.md"
    if ((Test-Path -LiteralPath $uupmSkillMd) -and $PSCmdlet.ShouldProcess($uupmSkillMd, "Update user path")) {
        $txt = [System.IO.File]::ReadAllText($uupmSkillMd, [System.Text.UTF8Encoding]::new($false))
        $updated = $txt.Replace("C:\Users\HAI\.gemini\config", $ConfigRoot)
        [System.IO.File]::WriteAllText($uupmSkillMd, $updated, [System.Text.UTF8Encoding]::new($false))
    }
} else {
    Write-Warning "Plugin 'antigravity-kit-plugin' not installed yet; install plugin first or copy ui-ux-pro-max to skills\ manually."
}

$eliteRoot = Join-Path $ConfigRoot "plugins\elite-workflows-and-taste"
if (Test-Path -LiteralPath $eliteRoot) {
    $total += Copy-BackupTree `
        -SourceDir (Join-Path $BackupRoot "plugin_overrides\elite-workflows-and-taste\skills") `
        -DestDir (Join-Path $eliteRoot "skills")
} else {
    Write-Warning "Plugin 'elite-workflows-and-taste' not installed yet; install plugin first before restoring Superpowers overrides."
}

Write-Output "Restored $total files into $ConfigRoot"
