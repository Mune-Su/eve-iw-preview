# pbump.ps1 - bump the Preview app version, update both changelogs, stage, and commit.
#
#   pbump "brief description"     patch bump: 0.19.83 -> 0.19.84
#   pbump -Minor "description"    0.19.83 -> 0.20.0
#   pbump -Major "description"    0.19.83 -> 1.0.0
#   pbump -NoCommit "description" update files only; leaves them staged
#
# The version is read from AUTZ.IronWorks.Preview.csproj; no version argument is needed.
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

if ($version -match '^(\d+)\.(\d+)\.(\d+)$') {
    $major = [int]$Matches[1]
    $minor = [int]$Matches[2]
    $patch = [int]$Matches[3]
} else { Stop-Bump "STOP: version '$version' is not X.Y.Z." }

if ($Major) { $major++; $minor = 0; $patch = 0 }
elseif ($Minor) { $minor++; $patch = 0 }
else { $patch++ }
$newVersion = "$major.$minor.$patch"
$tag = "v$newVersion"
if (git tag --list $tag) { Stop-Bump "STOP: tag $tag already exists. Increase the version." }

$currentTag = (git describe --tags --abbrev=0 2>$null).Trim()
if ($currentTag -and $currentTag -ne "v$version") {
    Write-Host "Note: nearest tag is $currentTag, but csproj version is $version." -ForegroundColor Yellow
}

$escaped = $description.Replace('\', '\\').Replace('"', '\"')

# csproj: single source of truth for ppush -Production.
$csproj = Read-Text $projectRel
$oldVersionTag = "<Version>$version</Version>"
if (-not $csproj.Contains($oldVersionTag)) { Stop-Bump "STOP: could not find $oldVersionTag in the csproj." }
Write-Text $projectRel $csproj.Replace($oldVersionTag, "<Version>$newVersion</Version>")

# CHANGELOG.md: newest entry first, immediately under the heading blurb.
$mdRel = 'CHANGELOG.md'
$md = Read-Text $mdRel
if ($md -match "(?m)^## v$([regex]::Escape($newVersion))\s") { Stop-Bump "STOP: CHANGELOG.md already has $tag." }
$mdNl = Get-Newline $md
$anchor = 'Every version of EVE-IW-Preview, newest first.'
$mdIndex = $md.IndexOf($anchor)
if ($mdIndex -lt 0) { Stop-Bump 'STOP: CHANGELOG.md heading was not recognised.' }
$mdBlock = $mdNl + "## v$newVersion - $description" + $mdNl + "- $description."
$md = $md.Insert($mdIndex + $anchor.Length, $mdBlock)
Write-Text $mdRel $md

# In-app What's New list.
$changelogRel = 'src\AUTZ.IronWorks.Preview\Services\Changelog.cs'
$changelog = Read-Text $changelogRel
if ($changelog.Contains("new(`"$newVersion`"")) { Stop-Bump "STOP: Changelog.cs already has $newVersion." }
$csNl = Get-Newline $changelog
$openBrace = '      {' + $csNl
$csIndex = $changelog.IndexOf($openBrace)
if ($csIndex -lt 0) { Stop-Bump 'STOP: Changelog.Entries opening brace was not recognised.' }
$entry = '        new("' + $newVersion + '", "' + $escaped + '", new[] { "' + $escaped + '." }),'
$changelog = $changelog.Insert($csIndex + $openBrace.Length, $entry + $csNl)
Write-Text $changelogRel $changelog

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
