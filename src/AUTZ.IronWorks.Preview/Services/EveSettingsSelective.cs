// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.Text;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>Builds a character settings copy: everything comes from the source file except the few UI values
/// each character should keep as its own. The target's current destination and Regional Market search/selection
/// survive, and the My Contracts owner filter is rewritten from the source character to the target character.</summary>
internal static class EveSettingsSelective
{
    private const string UiSection = "ui";
    private const string OwnerKey = "mycontracts_filter_owner";

    // Keys in the "ui" section that stay exactly as the target had them (including being absent there).
    private static readonly string[] PreservedUiKeys =
    {
        "autopilot_waypoints",
        "market_searchText",
        "marketGroupID_groupList"
    };

    private static readonly HashSet<string> PreservedUiKeySet = new(PreservedUiKeys, StringComparer.Ordinal);

    /// <summary>Decodes both files, copies the source settings into a fresh target file, and returns the
    /// encoded marshal bytes. Throws when either file is malformed, leaving the caller to skip the target.</summary>
    public static byte[] BuildCopy(byte[] sourceBytes, byte[] targetBytes, string targetCharacterName)
    {
        if (string.IsNullOrWhiteSpace(targetCharacterName))
            throw new ArgumentException("The target character name is missing", nameof(targetCharacterName));
        BlueDecoded source = BlueMarshal.Decode(sourceBytes);
        BlueDecoded target = BlueMarshal.Decode(targetBytes);
        BlueValue merged = Merge(source.Value, target.Value, targetCharacterName);
        return BlueMarshal.Encode(merged, target.HadCrc);
    }

    /// <summary>Merges decoded settings values. Kept separate from file IO so it can be checked directly.</summary>
    public static BlueValue Merge(BlueValue source, BlueValue target, string targetCharacterName)
    {
        if (string.IsNullOrWhiteSpace(targetCharacterName))
            throw new ArgumentException("The target character name is missing", nameof(targetCharacterName));
        if (source.Kind != BlueKind.Dict) throw new InvalidDataException("Source settings file is not a dictionary");
        if (target.Kind != BlueKind.Dict) throw new InvalidDataException("Target settings file is not a dictionary");

        int sourceUiIndex = FindPairIndex(source.Pairs, UiSection);
        if (sourceUiIndex < 0 || source.Pairs[sourceUiIndex].Value.Kind != BlueKind.Dict)
            throw new InvalidDataException("Source settings file has no ui section");

        List<(BlueValue Key, BlueValue Value)> targetUiPairs;
        int targetUiIndex = FindPairIndex(target.Pairs, UiSection);
        if (targetUiIndex < 0)
        {
            targetUiPairs = new List<(BlueValue Key, BlueValue Value)>();
        }
        else
        {
            BlueValue targetUi = target.Pairs[targetUiIndex].Value;
            if (targetUi.Kind != BlueKind.Dict)
                throw new InvalidDataException("Target settings file has an invalid ui section");
            targetUiPairs = targetUi.Pairs;
        }

        List<(BlueValue Key, BlueValue Value)> sourceUiPairs = source.Pairs[sourceUiIndex].Value.Pairs;
        var mergedUiPairs = new List<(BlueValue Key, BlueValue Value)>(sourceUiPairs.Count);
        bool sourceHadOwner = false;

        foreach (var pair in sourceUiPairs)
        {
            string key = KeyText(pair.Key);
            if (PreservedUiKeySet.Contains(key))
            {
                int targetIndex = FindPairIndex(targetUiPairs, key);
                if (targetIndex >= 0) mergedUiPairs.Add(targetUiPairs[targetIndex]);
                continue;
            }
            if (key == OwnerKey)
            {
                sourceHadOwner = true;
                mergedUiPairs.Add((pair.Key, RewriteOwner(pair.Value, targetCharacterName)));
                continue;
            }
            mergedUiPairs.Add(pair);
        }

        // If the source has no owner filter, keep the target's own filter rather than losing it.
        if (!sourceHadOwner)
        {
            int targetOwnerIndex = FindPairIndex(targetUiPairs, OwnerKey);
            if (targetOwnerIndex >= 0) mergedUiPairs.Add(targetUiPairs[targetOwnerIndex]);
        }

        // Preserved keys the source never had still come from the target (rather than disappearing).
        foreach (var pair in targetUiPairs)
        {
            string key = KeyText(pair.Key);
            if (!PreservedUiKeySet.Contains(key)) continue;
            if (FindPairIndex(mergedUiPairs, key) < 0) mergedUiPairs.Add(pair);
        }

        var mergedRootPairs = new List<(BlueValue Key, BlueValue Value)>(source.Pairs.Count);
        for (int i = 0; i < source.Pairs.Count; i++)
        {
            var pair = source.Pairs[i];
            if (i == sourceUiIndex)
                mergedRootPairs.Add((pair.Key, BlueValue.DictValue(mergedUiPairs)));
            else
                mergedRootPairs.Add(pair);
        }
        return BlueValue.DictValue(mergedRootPairs);
    }

    private static BlueValue RewriteOwner(BlueValue value, string targetCharacterName)
    {
        if (value.Kind == BlueKind.Tuple && value.Items.Count >= 2)
        {
            var items = new List<BlueValue>(value.Items);
            items[1] = value.Items[1].Kind switch
            {
                BlueKind.Bytes => BlueValue.BytesValue(Encoding.UTF8.GetBytes(targetCharacterName)),
                _ => BlueValue.StrValue(targetCharacterName)
            };
            return BlueValue.TupleValue(items);
        }
        if (value.Kind == BlueKind.Str) return BlueValue.StrValue(targetCharacterName);
        if (value.Kind == BlueKind.Bytes) return BlueValue.BytesValue(Encoding.UTF8.GetBytes(targetCharacterName));
        throw new InvalidDataException("My Contracts owner setting has an unexpected format");
    }

    private static string KeyText(BlueValue key) => key.Kind switch
    {
        BlueKind.Bytes => Encoding.UTF8.GetString(key.Bytes),
        BlueKind.Str => key.Str,
        _ => ""
    };

    private static bool KeyMatches(BlueValue key, string name)
    {
        string text = KeyText(key);
        return text == name || text.EndsWith(":" + name, StringComparison.Ordinal);
    }

    private static int FindPairIndex(List<(BlueValue Key, BlueValue Value)> pairs, string name)
    {
        for (int i = 0; i < pairs.Count; i++)
            if (KeyMatches(pairs[i].Key, name)) return i;
        return -1;
    }
}
