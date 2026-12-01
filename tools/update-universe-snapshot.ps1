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
            else { Write-Warning "Skipped failed ESI route: $route" }
        }
        Start-Sleep -Milliseconds 150
    }
    return $results.ToArray()
}

Write-Host 'Reading regions...'
$regions = @(Get-Many @((Get-Route 'universe/regions/') | ForEach-Object { "universe/regions/$_/" }) | ForEach-Object {
    [pscustomobject]@{
        id            = [int]$_.region_id
        name          = [string]$_.name
        constellations = @($_.constellations | ForEach-Object { [int]$_ })
    }
})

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

Write-Host 'Reading systems...'
$systemIds = @($constellations | ForEach-Object { $_.systems } | Sort-Object -Unique)
$systems = @(Get-Many @($systemIds | ForEach-Object { "universe/systems/$_/" }) | ForEach-Object {
    [pscustomobject]@{
        id       = [int]$_.system_id
        name     = [string]$_.name
        x        = [double]$_.position.x
        z        = [double]$_.position.z
        security = [double]$_.security_status
        gates    = @($_.stargates | ForEach-Object { [int]$_ })
    }
})

Write-Host 'Reading stargates...'
$gateIds = @($systems | ForEach-Object { $_.gates } | Sort-Object -Unique)
$gateRows = @(Get-Many @($gateIds | ForEach-Object { "universe/stargates/$_/" }))
$stargates = [ordered]@{}
for ($i = 0; $i -lt $gateIds.Count; $i++)
{
    $stargates[[string]$gateIds[$i]] = [int]$gateRows[$i].destination.system_id
}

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
