using System;
using System.Collections.Generic;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>Static doctrine name to strategy-thread links used by Pings and Jabber topics.</summary>
internal static class DoctrineLinks
{
    public static IReadOnlyDictionary<string, string> ByName { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["NANI"] = "https://goonfleet.com/index.php/topic/387491-active-strat-nani-naga-navies/",
        ["TYPHOONS"] = "https://goonfleet.com/index.php/topic/380930-active-strat-typhoons/",
        ["Maelstrom"] = "https://goonfleet.com/index.php/topic/374474-active-strat-alpha-fleet-maelstroms/",
        ["TOMAHAWKS"] = "https://goonfleet.com/index.php/topic/355156-active-strat-tomahawks-ravens/",
        ["Tiger Claw"] = "https://goonfleet.com/index.php/topic/376533-active-strat-tigers-claw-carriers/",
        ["Svipul"] = "https://goonfleet.com/index.php/topic/374663-active-strat-svipuls/",
        ["SIR"] = "https://goonfleet.com/index.php/topic/379775-active-beehive-stupid-idiot-rorquals-sir/",
        ["ENIS"] = "https://goonfleet.com/index.php/topic/349390-active-strat-eni-fleet/",
        ["Flycatchers"] = "https://goonfleet.com/index.php/topic/326958-active-strat-flycatchers/",
        ["HarpyFleet"] = "https://goonfleet.com/index.php/topic/346057-active-strat-harpyfleet/",
        ["Sacrileges"] = "https://goonfleet.com/index.php/topic/381392-active-strat-sacrileges/",
        ["HammerFleet"] = "https://goonfleet.com/index.php/topic/357801-active-strat-hammerfleet-fni/",
        ["Hammer Fleet"] = "https://goonfleet.com/index.php/topic/357801-active-strat-hammerfleet-fni/",
        ["FNI"] = "https://goonfleet.com/index.php/topic/357801-active-strat-hammerfleet-fni/",
        ["Snail"] = "https://goonfleet.com/index.php/topic/366187-active-strat-snail-fleet/",
        ["Void Rays"] = "https://goonfleet.com/index.php/topic/345055-active-strat-void-rays-mwd-kikis/",
        ["Vultures"] = "https://goonfleet.com/index.php/topic/369029-active-strat-vultures/",
        ["Siegefleet"] = "https://goonfleet.com/index.php/topic/344458-active-strat-siegefleet-40-torp-bombers/",
        ["Torp Bombers"] = "https://goonfleet.com/index.php/topic/344458-active-strat-siegefleet-40-torp-bombers/",
        ["CONTRACEPTORS"] = "https://goonfleet.com/index.php/topic/372184-active-strat-contraceptors/",
        ["Crusader"] = "https://goonfleet.com/index.php/topic/372184-active-strat-contraceptors/",
        ["Crusaders"] = "https://goonfleet.com/index.php/topic/372184-active-strat-contraceptors/",
        ["Thrasher Fleet Issue"] = "https://goonfleet.com/index.php/topic/349435-active-peacetime-tfis/",
        ["Thrasher"] = "https://goonfleet.com/index.php/topic/349435-active-peacetime-tfis/",
        ["TFI"] = "https://goonfleet.com/index.php/topic/349435-active-peacetime-tfis/"
    };
}

