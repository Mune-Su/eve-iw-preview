// EVE-IW-Preview tool
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
//
// Builds src/AUTZ.IronWorks.Preview/Assets/Ships/shipnames.json: every ship hull (ESI universe
// category 6) with its English name and group, plus a name -> type id index in English and the
// seven other ESI languages, so an intel line in any of them can be recognised offline and shown
// with its English name. Run it once when CCP adds ships:  dotnet run --project tools/shipnames
using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

const string Esi = "https://esi.evetech.net/latest/";
string[] OtherLanguages = ["zh", "ru", "ja", "ko", "de", "fr", "es"];

string repo = FindRepoRoot();
string output = Path.Combine(repo, "src", "AUTZ.IronWorks.Preview", "Assets", "Ships", "shipnames.json");

using var http = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
{ Timeout = TimeSpan.FromSeconds(30) };
http.DefaultRequestHeaders.UserAgent.ParseAdd("EVE-IW-Preview (https://github.com/Mune-Su)");

async Task<JsonElement?> Get(string url)
{
    for (int attempt = 0; ; attempt++)
    {
        try
        {
            using var response = await http.GetAsync(url);
            if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
            {
                var delay = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(5);
                Console.WriteLine($"  rate limited, waiting {delay.TotalSeconds:0}s");
                await Task.Delay(delay);
                continue;
            }
            if ((int)response.StatusCode >= 500) { await Task.Delay(TimeSpan.FromSeconds(2 * (attempt + 1))); continue; }
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return doc.RootElement.Clone();
        }
        catch (HttpRequestException) when (attempt < 5) { await Task.Delay(TimeSpan.FromSeconds(2 * (attempt + 1))); }
        catch (TaskCanceledException) when (attempt < 5) { await Task.Delay(TimeSpan.FromSeconds(2 * (attempt + 1))); }
    }
}

async Task<Dictionary<int, T>> Each<T>(IReadOnlyList<int> ids, Func<int, Task<T>> one, string label)
{
    var results = new ConcurrentDictionary<int, T>();
    var gate = new SemaphoreSlim(10);
    int done = 0;
    await Task.WhenAll(ids.Select(async id =>
    {
        await gate.WaitAsync();
        try { results[id] = await one(id); }
        catch { /* one missing name must not fail the run */ }
        finally { gate.Release(); }
        int n = Interlocked.Increment(ref done);
        if (n % 500 == 0) Console.WriteLine($"  {label}: {n}/{ids.Count}");
    }));
    gate.Dispose();
    return results.ToDictionary(p => p.Key, p => p.Value);
}

Console.WriteLine("reading ship groups (ESI universe category 6)...");
var category = await Get(Esi + "universe/categories/6/") ?? throw new InvalidOperationException("category 6 missing");
var groupIds = category.GetProperty("groups").EnumerateArray().Select(x => x.GetInt32()).Distinct().OrderBy(x => x).ToArray();

// English group names feed the bracket icon; every hull id comes from its group.
var groupNames = new ConcurrentDictionary<int, string>();
var hulls = new List<int>();
foreach (int groupId in groupIds)
{
    var json = await Get($"{Esi}universe/groups/{groupId}/?language=en") ?? throw new InvalidOperationException($"group {groupId} missing");
    groupNames[groupId] = json.GetProperty("name").GetString() ?? "";
    if (json.TryGetProperty("types", out var types))
        foreach (var type in types.EnumerateArray()) hulls.Add(type.GetInt32());
}
var ids = hulls.Distinct().OrderBy(x => x).ToArray();
Console.WriteLine($"{groupIds.Length} groups, {ids.Length} ship types");

Console.WriteLine("english names...");
var english = await Each(ids, async id =>
{
    var json = await Get($"{Esi}universe/types/{id}/?language=en") ?? throw new InvalidOperationException($"type {id} missing");
    int groupId = json.GetProperty("group_id").GetInt32();
    return (Name: json.GetProperty("name").GetString() ?? "", GroupId: groupId, Group: groupNames.GetValueOrDefault(groupId, ""));
}, "en");

var localized = new Dictionary<string, ConcurrentDictionary<int, string>>(StringComparer.Ordinal);
foreach (string language in OtherLanguages)
{
    Console.WriteLine($"{language} names...");
    var table = new ConcurrentDictionary<int, string>();
    var rows = await Each(ids, async id =>
    {
        var json = await Get($"{Esi}universe/types/{id}/?language={language}");
        return json is null ? "" : json.Value.GetProperty("name").GetString() ?? "";
    }, language);
    foreach (var pair in rows) if (!string.IsNullOrWhiteSpace(pair.Value)) table[pair.Key] = pair.Value;
    localized[language] = table;
}

// ---- assemble the bundle: groups, type rows, and a name -> id index ----
var groups = new List<string>();
var groupIndex = new Dictionary<string, int>(StringComparer.Ordinal);
int IndexOf(string group)
{
    if (groupIndex.TryGetValue(group, out int index)) return index;
    groupIndex[group] = groups.Count;
    groups.Add(group);
    return groups.Count - 1;
}

var typeRows = new Dictionary<int, (string English, int Group)>();
foreach (int id in ids)
{
    if (!english.TryGetValue(id, out var row) || row.Name.Length == 0) continue;
    typeRows[id] = (row.Name, IndexOf(row.Group));
}

// Non-English names first, English last, so an English name always maps to its own hull when a
// translation happens to be spelled like another ship's English name.
var names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
foreach (var table in localized.Values)
    foreach (var pair in table)
        if (typeRows.ContainsKey(pair.Key)) names[pair.Value] = pair.Key;
foreach (var pair in typeRows) names[pair.Value.English] = pair.Key;

var bundle = new
{
    groups,
    types = typeRows.ToDictionary(p => p.Key.ToString(), p => new object[] { p.Value.English, p.Value.Group }),
    names
};

Directory.CreateDirectory(Path.GetDirectoryName(output)!);
var options = new JsonSerializerOptions { WriteIndented = false };
File.WriteAllText(output, JsonSerializer.Serialize(bundle, options));
Console.WriteLine($"wrote {output}");
Console.WriteLine($"  {groups.Count} groups, {typeRows.Count} ship types, {names.Count} names");

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AUTZ.IronWorks.Preview.sln")))
        dir = dir.Parent!;
    return dir?.FullName ?? Directory.GetCurrentDirectory();
}
