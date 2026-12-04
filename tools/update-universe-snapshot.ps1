# EVE-IW-Preview
# Copyright (C) 2026 Mune-Su
# SPDX-License-Identifier: GPL-3.0-only
# Regenerates the offline universe snapshot shipped inside the app.
# Run this only when preparing an app update, not from the running app.
param(
    [string]$OutFile = (Join-Path $PSScriptRoot '..\src\AUTZ.IronWorks.Preview\Assets\Universe\universe.json')
)

$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::DefaultConnectionLimit = 32

Add-Type -ReferencedAssemblies System.Net.Http -Language CSharp -TypeDefinition @'
using System;
using System.Net.Http;
using System.Threading.Tasks;

public static class EsiBulk
{
    private static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

    public static async Task<string> GetAsync(string route)
    {
        string url = "https://esi.evetech.net/latest/" + route + (route.Contains("?") ? "&" : "?") + "datasource=tranquility";
        for (int attempt = 0; ; attempt++)
        {
            string text = null;
            Exception failure = null;
            try { text = await Client.GetStringAsync(url); }
            catch (Exception ex) { failure = ex; }
            if (failure == null) return text;
            if (attempt >= 5) throw failure;
            await Task.Delay(300 * (attempt + 1));
        }
    }
}
'@

function Get-Route {
    param([string]$Route)
    return ([EsiBulk]::GetAsync($Route).GetAwaiter().GetResult() | ConvertFrom-Json)
}

function Get-Many {
    param([string[]]$Routes)
    $results = [System.Collections.Generic.List[object]]::new()
    for ($start = 0; $start -lt $Routes.Count; $start += 100)
    {
        $end = [Math]::Min($start + 99, $Routes.Count - 1)
        $tasks = @($Routes[$start..$end] | ForEach-Object { [EsiBulk]::GetAsync($_) })
        try { [System.Threading.Tasks.Task]::WaitAll([System.Threading.Tasks.Task[]]$tasks) } catch { }

        for ($i = 0; $i -lt $tasks.Count; $i++)
        {
            $route = $Routes[$start + $i]
            $json = $null
            if (-not $tasks[$i].IsFaulted) { $json = $tasks[$i].Result }
            if (-not $json)
            {
                for ($attempt = 0; $attempt -lt 8 -and -not $json; $attempt++)
                {
                    try { $json = [EsiBulk]::GetAsync($route).GetAwaiter().GetResult() }
                    catch { Start-Sleep -Milliseconds (500 * ($attempt + 1)) }
                }
            }
            if ($json) { $results.Add(($json | ConvertFrom-Json)) }
            # A skipped row here would silently misalign every index-zipped array built from these results.
            else { throw "ESI route failed after retries: $route" }
        }
        Start-Sleep -Milliseconds 150
    }
    return $results.ToArray()
}

Write-Host 'Reading regions...'
$regionIds = @(Get-Route 'universe/regions/')
$regions = @(Get-Many @($regionIds | ForEach-Object { "universe/regions/$_/" }) | ForEach-Object {
    [pscustomobject]@{
        id            = [int]$_.region_id
        name          = [string]$_.name
        constellations = @($_.constellations | ForEach-Object { [int]$_ })
    }
})
if ($regions.Count -ne $regionIds.Count) { throw "regions: got $($regions.Count) of $($regionIds.Count)" }

Write-Host 'Reading constellations...'
$constellationIds = @($regions | ForEach-Object { $_.constellations } | Sort-Object -Unique)
$constellations = @(Get-Many @($constellationIds | ForEach-Object { "universe/constellations/$_/" }) | ForEach-Object {
    [pscustomobject]@{
        id      = [int]$_.constellation_id
        name    = [string]$_.name
        x       = [double]$_.position.x
        z       = [double]$_.position.z
        systems = @($_.systems | ForEach-Object { [int]$_ })
    }
})
if ($constellations.Count -ne $constellationIds.Count) { throw "constellations: got $($constellations.Count) of $($constellationIds.Count)" }

Write-Host 'Reading systems...'
$systemIds = @($constellations | ForEach-Object { $_.systems } | Sort-Object -Unique)
$systems = @(Get-Many @($systemIds | ForEach-Object { "universe/systems/$_/" }) | ForEach-Object {
    # ESI returns null stargates for gateless systems (wormholes): an empty list, never [0].
    # The old @(null | ... {[int]$_}) produced a phantom gate id 0 whose 404'd fetch then
    # shifted every destination in the stargates map by one (see the zip guard below).
    $systemGates = @()
    if ($null -ne $_.stargates) { $systemGates = @($_.stargates | ForEach-Object { [int]$_ }) }
    [pscustomobject]@{
        id       = [int]$_.system_id
        name     = [string]$_.name
        x        = [double]$_.position.x
        z        = [double]$_.position.z
        security = [double]$_.security_status
        gates    = $systemGates
    }
})
if ($systems.Count -ne $systemIds.Count) { throw "systems: got $($systems.Count) of $($systemIds.Count)" }

Write-Host 'Reading stargates...'
$gateIds = @($systems | ForEach-Object { $_.gates } | Sort-Object -Unique)
if ($gateIds -contains 0) { throw 'phantom gate id 0 in systems[].gates' }
$gateRows = @(Get-Many @($gateIds | ForEach-Object { "universe/stargates/$_/" }))
# The zip below is positional: one skipped row would shift every destination after it.
if ($gateRows.Count -ne $gateIds.Count) { throw "stargates: got $($gateRows.Count) rows for $($gateIds.Count) gates" }
$stargates = [ordered]@{}
for ($i = 0; $i -lt $gateIds.Count; $i++)
{
    $stargates[[string]$gateIds[$i]] = [int]$gateRows[$i].destination.system_id
}

# Validate the link set before anything is written: destinations must be real systems,
# and the gate graph must be symmetric with no self-loops - a broken fetch shows up here.
Write-Host 'Validating links...'
$systemIdSet = [System.Collections.Generic.HashSet[int]]::new()
foreach ($s in $systems) { [void]$systemIdSet.Add([int]$s.id) }
$adj = @{}
foreach ($s in $systems)
{
    $dests = [System.Collections.Generic.HashSet[int]]::new()
    foreach ($g in $s.gates)
    {
        $dest = [int]$stargates[[string]$g]
        if ($dest -eq 0 -or -not $systemIdSet.Contains($dest)) { throw "gate $g of $($s.name) -> $dest is not a system" }
        [void]$dests.Add($dest)
    }
    $adj[[int]$s.id] = $dests
}
$selfLoops = 0
$oneWay = 0
$directed = 0
foreach ($s in $systems)
{
    foreach ($d in $adj[[int]$s.id])
    {
        $directed++
        if ($d -eq [int]$s.id) { $selfLoops++; continue }
        if (-not $adj[$d].Contains([int]$s.id)) { $oneWay++ }
    }
}
if ($selfLoops -gt 0) { throw "$selfLoops self-loop links" }
if ($oneWay -gt 0) { throw "$oneWay one-way links - destinations are misaligned" }

# Cross-region count is for the eyeball only: real New Eden is a few hundred.
$constSystems = @{}
foreach ($c in $constellations) { $constSystems[[int]$c.id] = $c.systems }
$regionOf = @{}
foreach ($r in $regions) { foreach ($cid in $r.constellations) { foreach ($sid in $constSystems[[int]$cid]) { $regionOf[[int]$sid] = [int]$r.id } } }
$cross = 0
foreach ($s in $systems) { foreach ($d in $adj[[int]$s.id]) { if ($d -ne [int]$s.id -and $regionOf[[int]$s.id] -ne $regionOf[$d]) { $cross++ } } }
Write-Host "  $($systems.Count) systems, $($gateIds.Count) stargates, $($directed / 2) links, $($cross / 2) region-border links"

$payload = [ordered]@{
    regions       = $regions
    constellations = $constellations
    systems       = $systems
    stargates     = $stargates
}

$directory = Split-Path -Parent $OutFile
if (-not [string]::IsNullOrWhiteSpace($directory)) { New-Item -ItemType Directory -Force -Path $directory | Out-Null }
$json = $payload | ConvertTo-Json -Depth 8 -Compress
[System.IO.File]::WriteAllText($OutFile, $json, [System.Text.UTF8Encoding]::new($false))
Write-Host "Wrote $OutFile ($([math]::Round($json.Length / 1MB, 2)) MB, $($regions.Count) regions, $($systems.Count) systems, $($gateIds.Count) stargates)"
