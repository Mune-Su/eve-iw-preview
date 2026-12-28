# pbump.ps1 - bump the Preview app version, update both changelogs, stage, and commit.
#
#   pbump "brief description"     patch bump: 0.19.83 -> 0.19.84
#   pbump -Minor "description"    0.19.83 -> 0.20.0
#   pbump -Major "description"    0.19.83 -> 1.0.0
#   pbump -NoCommit "description" update files only; leaves them staged
#
# The base version is the newest version already on origin/release (its csproj version
# and the newest published vX.Y.Z tag), never the working csproj. Running pbump again
# before committing and pushing the prepared version stops instead of skipping versions.
# AGENTS.md is local-only and is never staged.

param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$Description,
    [switch]$Minor,
    [switch]$Major,
    [switch]$NoCommit
)

function Stop-Bump([string]$Message) { Write-Host ''; Write-Host $Message -ForegroundColor Red; exit 1 }
function Read-Text([string]$Path) { return [System.IO.File]::ReadAllText((Join-Path $repo $Path)) }
function Write-Text([string]$Path, [string]$Text) {
    [System.IO.File]::WriteAllText((Join-Path $repo $Path), $Text, (New-Object System.Text.UTF8Encoding($false)))
}
function Get-Newline([string]$Text) { if ($Text.Contains("`r`n")) { return "`r`n" }; return "`n" }
function Get-VersionFromXmlText([string]$Text) {
    if ([string]::IsNullOrWhiteSpace($Text)) { return $null }
    try {
        [xml]$project = $Text
        $node = $project.SelectSingleNode('//Project/PropertyGroup/Version')
        if ($node -and $node.InnerText.Trim() -match '^\d+\.\d+\.\d+$') {
            return [version]$node.InnerText.Trim()
        }
    } catch { }
    return $null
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
if (-not $repo) { Stop-Bump 'STOP: run pbump from inside a git repo.' }
Set-Location $repo

$remote = git remote get-url origin 2>$null
if (-not $remote -or $remote -notmatch 'github\.com[/:]Mune-Su/eve-iw-preview(?:\.git)?$') {
    Stop-Bump "STOP: this folder is not Mune-Su/eve-iw-preview (remote: '$remote')."
}

$description = $Description.Trim()
if ([string]::IsNullOrWhiteSpace($description)) { Stop-Bump 'STOP: a brief description is required.' }
if ($Minor -and $Major) { Stop-Bump 'STOP: choose -Minor or -Major, not both.' }

$projectRel = 'src\AUTZ.IronWorks.Preview\AUTZ.IronWorks.Preview.csproj'
$projectPath = Join-Path $repo $projectRel
if (-not (Test-Path -LiteralPath $projectPath)) { Stop-Bump 'STOP: Preview csproj not found.' }
[xml]$projectXml = Get-Content -LiteralPath $projectPath -Raw
$versionNode = $projectXml.SelectSingleNode('//Project/PropertyGroup/Version')
if (-not $versionNode) { Stop-Bump 'STOP: <Version> not found in the Preview csproj.' }
$version = $versionNode.InnerText.Trim()
$workingVersion = $null
if (-not [version]::TryParse($version, [ref]$workingVersion) -or $version -notmatch '^\d+\.\d+\.\d+$') {
    Stop-Bump "STOP: version '$version' is not X.Y.Z."
}

# What is already pushed? The release branch csproj and the newest published tag.
$releaseRef = $null
git rev-parse --verify --quiet origin/release 2>$null | Out-Null
if ($LASTEXITCODE -eq 0) { $releaseRef = 'origin/release' }
$baseVersion = $null
if ($releaseRef) {
    $refText = (git show "${releaseRef}:$($projectRel -replace '\\', '/')" 2>$null) -join "`n"
    if ($LASTEXITCODE -eq 0) {
        $refVersion = Get-VersionFromXmlText $refText
        if ($refVersion -and (-not $baseVersion -or $refVersion -gt $baseVersion)) { $baseVersion = $refVersion }
    }
    $tagVersion = Get-LatestTagVersion $releaseRef
    if ($tagVersion -and (-not $baseVersion -or $tagVersion -gt $baseVersion)) { $baseVersion = $tagVersion }
}
if (-not $baseVersion) {
    $baseVersion = $workingVersion
    Write-Host "Note: origin/release has no readable version yet; using the working csproj $version." -ForegroundColor Yellow
}

$nextMajor = $baseVersion.Major
$nextMinor = $baseVersion.Minor
$nextPatch = $baseVersion.Build
if ($Major) { $nextMajor++; $nextMinor = 0; $nextPatch = 0 }
elseif ($Minor) { $nextMinor++; $nextPatch = 0 }
else { $nextPatch++ }
$newVersion = "$nextMajor.$nextMinor.$nextPatch"
$tag = "v$newVersion"

if (git tag --list $tag) { Stop-Bump "STOP: tag $tag already exists. Increase the version." }
$baseText = "$($baseVersion.Major).$($baseVersion.Minor).$($baseVersion.Build)"
$workingText = "$($workingVersion.Major).$($workingVersion.Minor).$($workingVersion.Build)"
if ($workingVersion -gt $baseVersion) {
    if ($workingText -eq $newVersion) {
        Stop-Bump "STOP: already prepared v$newVersion (next after origin/release $baseText). Commit and push this version before bumping again."
    }
    Stop-Bump "STOP: working version $workingText skipped ahead of the next version v$newVersion (last pushed/published $baseText). Correct the version files first."
}
if ($workingVersion -lt $baseVersion) {
    Stop-Bump "STOP: working version $workingText is behind origin/release $baseText. Pull or merge the release branch first."
}

$escaped = $description.Replace('\', '\\').Replace('"', '\"')

# Read and validate every file before writing any of them.
$csproj = Read-Text $projectRel
$oldVersionTag = "<Version>$version</Version>"
if (-not $csproj.Contains($oldVersionTag)) { Stop-Bump "STOP: could not find $oldVersionTag in the csproj." }
$nextCsproj = $csproj.Replace($oldVersionTag, "<Version>$newVersion</Version>")

$mdRel = 'CHANGELOG.md'
$md = Read-Text $mdRel
if ($md -match "(?m)^## v$([regex]::Escape($newVersion))\s") { Stop-Bump "STOP: CHANGELOG.md already has $tag." }
$mdNl = Get-Newline $md
$anchor = 'Every version of EVE-IW-Preview, newest first.'
$mdIndex = $md.IndexOf($anchor)
if ($mdIndex -lt 0) { Stop-Bump 'STOP: CHANGELOG.md heading was not recognised.' }
$mdBlock = $mdNl + "## v$newVersion - $description" + $mdNl + "- $description."
$nextMd = $md.Insert($mdIndex + $anchor.Length, $mdBlock)

$changelogRel = 'src\AUTZ.IronWorks.Preview\Services\Changelog.cs'
$changelog = Read-Text $changelogRel
if ($changelog.Contains("new(`"$newVersion`"")) { Stop-Bump "STOP: Changelog.cs already has $newVersion." }
$csNl = Get-Newline $changelog
$openBrace = '      {' + $csNl
$csIndex = $changelog.IndexOf($openBrace)
if ($csIndex -lt 0) { Stop-Bump 'STOP: Changelog.Entries opening brace was not recognised.' }
$entry = '        new("' + $newVersion + '", "' + $escaped + '", new[] { "' + $escaped + '." }),'
$nextChangelog = $changelog.Insert($csIndex + $openBrace.Length, $entry + $csNl)

# csproj: single source of truth for ppush -Production.
Write-Text $projectRel $nextCsproj
Write-Text $mdRel $nextMd
Write-Text $changelogRel $nextChangelog

# Stage everything except the local-only agent instructions file.
git add --all -- . ':(exclude)AGENTS.md'
if ($LASTEXITCODE -ne 0) { Stop-Bump 'STOP: git add failed.' }

if ($NoCommit) {
    Write-Host "Prepared v$newVersion; changes are staged but not committed." -ForegroundColor Green
    exit 0
}

$message = "v$newVersion - $description"
git commit -m $message
if ($LASTEXITCODE -ne 0) { Stop-Bump 'STOP: git commit failed.' }
Write-Host "Committed: $message" -ForegroundColor Green
Write-Host 'Next: ppush, then ppush -Production when validation passes.' -ForegroundColor Cyan
