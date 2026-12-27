namespace AUTZ.IronWorks.Preview.Services;

internal sealed record UniverseSystem(int Id, string Name, int[] Gates);

internal static class UniverseData
{
    internal static IReadOnlyDictionary<string, UniverseSystem> SystemsByName { get; } = new[]
    {
        new UniverseSystem(1, "Q-3HS5", [101]), new UniverseSystem(2, "C-J6MT", [102]),
        new UniverseSystem(3, "88A-RA", []), new UniverseSystem(4, "8-WYQZ", []),
        new UniverseSystem(5, "X5-0EM", []), new UniverseSystem(6, "78-0R6", []),
        new UniverseSystem(7, "3AE-CP", []), new UniverseSystem(8, "3AE-XX", []), new UniverseSystem(9, "MSHD-4", [])
    }.ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase);
    internal static IReadOnlyDictionary<int, int> Gates { get; } = new Dictionary<int, int> { [101] = 7, [102] = 3 };
}

internal static class ShipNames
{
    internal static bool TryGet(string name, out int id, out string english, out string group)
    {
        (id, english, group) = name.ToLowerInvariant() switch
        {
            "stabber" => (522, "Stabber", "Cruiser"),
            "stabber fleet issue" => (10002, "Stabber Fleet Issue", "Cruiser"),
            "ikitursa" => (10001, "Ikitursa", "Heavy Assault Cruiser"),
            _ => (0, "", "")
        };
        return id > 0;
    }
}
