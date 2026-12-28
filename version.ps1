# version.ps1 - show the version you are about to commit, without opening any files.
# Usage: .\version.ps1  (run from anywhere inside the repository)

$ErrorActionPreference = 'Stop'

function Get-VersionValue([string]$Text) {
    if ([string]::IsNullOrWhiteSpace($Text)) { return $null }
    $candidate = $null
    try {
        [xml]$project = $Text
        $node = $project.SelectSingleNode('//Project/PropertyGroup/Version')
        if ($node) { $candidate = $node.InnerText.Trim() }
    } catch { }
    if (-not $candidate) {
        $match = [regex]::Match($Text, '<Version>\s*([^<]+?)\s*</Version>')
        if ($match.Success) { $candidate = $match.Groups[1].Value.Trim() }
    }
    if ($candidate -and $candidate -match '^\d+\.\d+\.\d+$') {
        return [version]$candidate
    }
    return $null
}

function Get-TextVersion([string]$Text) {
    $value = Get-VersionValue $Text
    if ($value) { return "$($value.Major).$($value.Minor).$($value.Build)" }
    return $null
}

function Get-StagedText([string]$Path) {
    $exists = git cat-file -e ":$Path" 2>$null
    if ($LASTEXITCODE -ne 0) { return $null }
    return ((git show ":$Path") -join "`n")
}

function Get-LatestTagVersion([string]$Ref) {
    $best = $null
    foreach ($tag in (git tag --merged $Ref --list 'v*' 2>$null)) {
        if ($tag -match '^v(\d+\.\d+\.\d+)$') {
            $parsed = $null
            if ([version]::TryParse($Matches[1], [ref]$parsed) -and (-not $best -or $parsed -gt $best)) {
                $best = $parsed
            }
        }
    }
    return $best
}

$repo = git rev-parse --show-toplevel 2>$null
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($repo)) {
    Write-Host 'STOP: not inside a git repository.' -ForegroundColor Red
    exit 1
}
Set-Location -LiteralPath $repo

$projectRel = 'src/AUTZ.IronWorks.Preview/AUTZ.IronWorks.Preview.csproj'
$stagedVersion = Get-TextVersion (Get-StagedText $projectRel)
$workingVersion = Get-TextVersion (Get-Content -LiteralPath $projectRel -Raw)
if (-not $workingVersion) { $workingVersion = $stagedVersion }
if (-not $stagedVersion) { $stagedVersion = $workingVersion }

git rev-parse --verify --quiet origin/release 2>$null | Out-Null
$releaseRef = if ($LASTEXITCODE -eq 0) { 'origin/release' } else { $null }
$tagVersion = $null
if ($releaseRef) { $tagVersion = Get-LatestTagVersion $releaseRef } else { $tagVersion = Get-LatestTagVersion 'HEAD' }
$latestTag = '(none)'
if ($tagVersion) { $latestTag = "v$($tagVersion.Major).$($tagVersion.Minor).$($tagVersion.Build)" }

$expectedNext = $null
if ($releaseRef) {
    $refText = (git show "${releaseRef}:$projectRel" 2>$null) -join "`n"
    if ($LASTEXITCODE -eq 0) { $expectedNext = Get-TextVersion $refText }
}
$tagText = $null
if ($tagVersion) { $tagText = "$($tagVersion.Major).$($tagVersion.Minor).$($tagVersion.Build)" }
if ($tagText -and (-not $expectedNext -or [version]$tagText -gt [version]$expectedNext)) { $expectedNext = $tagText }
if ($expectedNext -and $expectedNext -match '^(\d+)\.(\d+)\.(\d+)$') {
    $nextPatch = [int]$Matches[3] + 1
    $expectedNext = "$($Matches[1]).$($Matches[2]).$nextPatch"
}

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
if ($expectedNext) {
    Write-Host "Expected next   : $expectedNext"
    if ($workingVersion -and $workingVersion -ne $expectedNext) {
        Write-Host "WARNING: working version $workingVersion is not the next version after $latestTag ($expectedNext)." -ForegroundColor Yellow
    }
}
Write-Host "Tag to push     : v$displayVersion"
Write-Host "Changelog       : $title"
if ($stagedVersion -and $title) {
    Write-Host "Suggested commit: $title"
}
