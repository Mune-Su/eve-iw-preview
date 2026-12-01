# EVE-IW-Preview
# Copyright (C) 2026 Mune-Su
# SPDX-License-Identifier: GPL-3.0-only
# Converts the public EVE Nexus base map into the offline snapshot format used by the app.
# Run this only when preparing an app update; the app itself never pulls map data on open.
param(
    [string]$OutFile = (Join-Path $PSScriptRoot '..\src\AUTZ.IronWorks.Preview\Assets\Universe\universe-nexus.json'),
    [string]$Url = 'https://www.evenexus.app/api/intel-map/base/a94ab4599f0ad3d0?v=2'
)

$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::DefaultConnectionLimit = 8
$ErrorActionPreference = 'Stop'
$source = Invoke-RestMethod -Uri $Url -TimeoutSec 60

# Nexus rows are compact arrays:
#   regions:       [id, name]
#   constellations:[id, name, regionIndex]
#   systems:       [id, name, constellationIndex, security, x, y]
#   jumps:         flattened [fromSystemIndex, toSystemIndex] pairs
$systems = @()
$systemsByIndex = @{}
$systemsById = @{}
$constellationSystems = @{}

for ($i = 0; $i -lt $source.systems.Count; $i++) {
    $row = $source.systems[$i]
    $system = [ordered]@{
        id       = [int]$row[0]
        name     = [string]$row[1]
        x        = [double]$row[4]
        z        = [double]$row[5]
        security = [double]$row[3]
        gates    = @()
    }
    $systemsByIndex[$i] = $system.id
    $systemsById[$system.id] = $system
    $index = [int]$row[2]
    if (-not $constellationSystems.ContainsKey($index)) { $constellationSystems[$index] = [System.Collections.Generic.List[int]]::new() }
    $constellationSystems[$index].Add($system.id)
    $systems += ,$system
}

$constellations = @()
$regionConstellations = @{}
for ($i = 0; $i -lt $source.constellations.Count; $i++) {
    $row = $source.constellations[$i]
    $ids = if ($constellationSystems.ContainsKey($i)) { $constellationSystems[$i].ToArray() } else { @() }
    $xs = @($ids | ForEach-Object { [double]$systemsById[$_].x })
    $zs = @($ids | ForEach-Object { [double]$systemsById[$_].z })
    $x = if ($xs.Count -gt 0) { ($xs | Measure-Object -Average).Average } else { 0 }
    $z = if ($zs.Count -gt 0) { ($zs | Measure-Object -Average).Average } else { 0 }
    $regionIndex = [int]$row[2]
    if (-not $regionConstellations.ContainsKey($regionIndex)) { $regionConstellations[$regionIndex] = [System.Collections.Generic.List[int]]::new() }
    $regionConstellations[$regionIndex].Add([int]$row[0])
    $constellations += ,([ordered]@{
        id      = [int]$row[0]
        name    = [string]$row[1]
        x       = [double]$x
        z       = [double]$z
        systems = @($ids)
    })
}

$regions = @()
for ($i = 0; $i -lt $source.regions.Count; $i++) {
    $row = $source.regions[$i]
    $links = if ($regionConstellations.ContainsKey($i)) { $regionConstellations[$i].ToArray() } else { @() }
    $regions += ,([ordered]@{
        id            = [int]$row[0]
        name          = [string]$row[1]
        constellations = @($links)
    })
}

$gates = @{}
$gateSerial = 990000000
for ($i = 0; $i + 1 -lt $source.jumps.Count; $i += 2) {
    $fromKey = [int]$source.jumps[$i]
    $toKey = [int]$source.jumps[$i + 1]
    if (-not $systemsByIndex.ContainsKey($fromKey) -or -not $systemsByIndex.ContainsKey($toKey)) { continue }
    $fromId = [int]$systemsByIndex[$fromKey]
    $toId = [int]$systemsByIndex[$toKey]

    $outGate = $gateSerial++
    $inGate = $gateSerial++
    $systemsById[$fromId].gates += ,$outGate
    $systemsById[$toId].gates += ,$inGate
    $gates["$outGate"] = $toId
    $gates["$inGate"] = $fromId
}

$payload = [ordered]@{
    regions        = @($regions)
    constellations = @($constellations)
    systems        = @($systems)
    stargates      = $gates
}
$text = $payload | ConvertTo-Json -Depth 12 -Compress
[System.IO.File]::WriteAllText($OutFile, $text, [System.Text.UTF8Encoding]::new($false))
Write-Host "Wrote $OutFile ($($text.Length) bytes) from EVE Nexus base map"
