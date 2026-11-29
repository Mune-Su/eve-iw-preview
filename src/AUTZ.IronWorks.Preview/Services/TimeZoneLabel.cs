using System;
using System.Collections.Generic;
using System.Linq;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>Short, DST-aware timezone abbreviations for ping timestamps.</summary>
internal static class TimeZoneLabel
{
    private static readonly Dictionary<string, (string Standard, string Daylight)> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AUS Eastern Standard Time"] = ("AEST", "AEDT"),
        ["Eastern Australia Standard Time"] = ("AEST", "AEST"),
        ["China Standard Time"] = ("CST", "CST"),
        ["Tokyo Standard Time"] = ("JST", "JST"),
        ["Korea Standard Time"] = ("KST", "KST"),
        ["India Standard Time"] = ("IST", "IST"),
        ["Singapore Standard Time"] = ("SGT", "SGT"),
        ["New Zealand Standard Time"] = ("NZST", "NZDT"),
        ["Pacific Standard Time"] = ("PST", "PDT"),
        ["Eastern Standard Time"] = ("EST", "EDT"),
        ["Central Standard Time"] = ("CST", "CDT"),
        ["Mountain Standard Time"] = ("MST", "MDT"),
        ["W. Europe Standard Time"] = ("CET", "CEST"),
        ["GMT Standard Time"] = ("GMT", "BST"),
        ["UTC"] = ("UTC", "UTC")
    };

    public static string Abbreviation(DateTime local)
    {
        TimeZoneInfo zone = TimeZoneInfo.Local;
        bool daylight = zone.IsDaylightSavingTime(DateTime.SpecifyKind(local, DateTimeKind.Local));
        if (Aliases.TryGetValue(zone.Id, out var pair) || Aliases.TryGetValue(zone.StandardName, out pair))
            return daylight ? pair.Daylight : pair.Standard;
        string name = daylight ? zone.DaylightName : zone.StandardName;
        var initials = name.Replace("Standard Time", "", StringComparison.OrdinalIgnoreCase)
            .Replace("Daylight Time", "", StringComparison.OrdinalIgnoreCase)
            .Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(word => !word.Equals("Time", StringComparison.OrdinalIgnoreCase))
            .Select(word => char.ToUpperInvariant(word[0]))
            .ToArray();
        return initials.Length == 0 ? "UTC" : new string(initials) + (daylight ? "DT" : "ST");
    }
}
