# version.ps1 - show the version you are about to commit, without opening any files.
# Usage: .\version.ps1  (run from anywhere inside the repository)

$ErrorActionPreference = 'Stop'

function Get-VersionFromText([string]$Text) {
    if ([string]::IsNullOrWhiteSpace($Text)) { return $null }
    try {
        [xml]$project = $Text
        $node = $project.SelectSingleNode('//Project/PropertyGroup/Version')
        if ($node) { return $node.InnerText.Trim() }
    } catch { }
    $match = [regex]::Match($Text, '<Version>\s*([^<]+?)\s*</Version>')
    if ($match.Success) { return $match.Groups[1].Value.Trim() }
    return $null
}

function Get-StagedText([string]$Path) {
    $exists = git cat-file -e ":$Path" 2>$null
    if ($LASTEXITCODE -ne 0) { return $null }
    return ((git show ":$Path") -join "`n")
}

$repo = git rev-parse --show-toplevel 2>$null
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($repo)) {
    Write-Host 'STOP: not inside a git repository.' -ForegroundColor Red
    exit 1
}
Set-Location -LiteralPath $repo

$projectRel = 'src/AUTZ.IronWorks.Preview/AUTZ.IronWorks.Preview.csproj'
$stagedVersion = Get-VersionFromText (Get-StagedText $projectRel)
$workingVersion = Get-VersionFromText (Get-Content -LiteralPath $projectRel -Raw)
if (-not $workingVersion) { $workingVersion = $stagedVersion }
if (-not $stagedVersion) { $stagedVersion = $workingVersion }

$latestTag = (git describe --tags --abbrev=0 2>$null)
if ($LASTEXITCODE -ne 0) { $latestTag = '(none)' }

$stagedChangelog = Get-StagedText 'CHANGELOG.md'
$title = ''
if ($stagedChangelog) {
    $heading = [regex]::Match($stagedChangelog, '(?m)^##\s+v[^\r\n]*')
    if ($heading.Success) { $title = $heading.Value.Substring(3).Trim() }
}
if (-not $title -and $stagedVersion) { $title = "v$stagedVersion" }

$displayVersion = if ($stagedVersion) { $stagedVersion } else { '(unknown)' }
Write-Host "Staged version  : $displayVersion"
Write-Host "Working version : $workingVersion"
if ($stagedVersion -and $workingVersion -and $stagedVersion -ne $workingVersion) {
    Write-Host 'WARNING: staged and working versions differ - stage the csproj before committing.' -ForegroundColor Yellow
}
Write-Host "Latest tag      : $latestTag"
Write-Host "Tag to push     : v$displayVersion"
Write-Host "Changelog       : $title"
if ($stagedVersion -and $title) {
    Write-Host "Suggested commit: $title"
}
