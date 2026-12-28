using AUTZ.IronWorks.Preview.Services;

// From the repo root: dotnet run --project tools/IntelParserChecks
// The checks use the production parser with deterministic universe, hull and pilot fixtures.
var ids = new Dictionary<string, int>(StringComparer.Ordinal)
{
    ["Connorrr"] = 1, ["DANGERUS4U DEAD"] = 2, ["DANGERUS4U"] = 3,
    ["Blackshadow007"] = 4, ["Eli Chameleo"] = 5, ["Alexsale"] = 6,
    ["Mike 187"] = 7, ["F-E-L-I-C-I-A"] = 8, ["3100"] = 9, ["follow"] = 10,
    ["bubble"] = 11, ["Kill"] = 12, ["Alexsale Connorrr"] = 13, ["88A"] = 14, ["Drauger"] = 15, ["Raiden Rattlehead"] = 16, ["vaga"] = 17, ["male"] = 18, ["msh"] = 19,
    ["gang"] = 20, ["just filamented out"] = 21, ["low sec"] = 22, ["outrider"] = 23, ["think"] = 24,
    ["Millen Oriki"] = 25, ["walleater"] = 26
};
static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}
(IntelSyntax Syntax, IReadOnlyList<IntelSpan> Spans) Parse(string body, string sender = "Reporter")
{
    var report = IntelParser.Parse($"[ 2026.12.27 00:00:00 ] {sender} > {body}");
    var spans = IntelParser.Resolve(report, name => ids.GetValueOrDefault(name));
    var rebuilt = new System.Text.StringBuilder();
    int position = 0;
    foreach (var span in spans)
    {
        Check(span.Start >= position && span.Length > 0 && span.End <= body.Length, "Invalid span: " + body);
        rebuilt.Append(report.Body[position..span.Start]).Append(report.Body[span.Start..span.End]);
        position = span.End;
    }
    rebuilt.Append(report.Body[position..]);
    Check(rebuilt.ToString() == body && report.Sender == sender, "Changed visible text or sender: " + body);
    return (report, spans);
}
static string[] Text((IntelSyntax Syntax, IReadOnlyList<IntelSpan> Spans) parsed, IntelKind kind) =>
    parsed.Spans.Where(s => s.Kind == kind).Select(s => parsed.Syntax.Body[s.Start..s.End]).ToArray();

var speed = Parse(" Q-3HS5  Connorrr  3100 m/s ");
Check(speed.Syntax.System?.Name == "Q-3HS5", "Speed line lost system");
Check(Text(speed, IntelKind.Speed).SequenceEqual(new[] { "3100 m/s" }), "Speed not preserved");
Check(Text(speed, IntelKind.Pilot).SequenceEqual(new[] { "Connorrr" }), "Speed became a pilot");

var gate = Parse("C-J6MT 88A-RA gate bubble");
Check(gate.Syntax.System?.Name == "C-J6MT" && gate.Syntax.StatusText == "88A-RA Gate \u00b7 bubble", "Wrong gate location/status");
Check(Text(gate, IntelKind.Gate).SequenceEqual(new[] { "88A-RA" }) && Text(gate, IntelKind.Pilot).Length == 0, "Gate or bubble became a pilot");
var scoped = Parse("Q-3HS5 Connorrr ikitursa 3AE gate");
Check(scoped.Syntax.System?.Name == "Q-3HS5" && scoped.Spans.Any(s => s.Kind == IntelKind.Gate && s.Name == "3AE-CP"), "Gate shorthand was not disambiguated by adjacency");
Check(Parse("3AE gate status?").Syntax.System is null, "Gate question became a system sighting");
Check(Parse("88A gate status?").Syntax.System is null, "Gate-only report inherited a system");

var clear = Parse("8-WYQZ clr.");
var afterClear = Parse("DANGERUS4U DEAD 88A", "Other sender");
Check(clear.Syntax.IsClear && !afterClear.Syntax.IsClear && afterClear.Syntax.System?.Name == "88A-RA", "Clear or shorthand misread");
Check(Text(afterClear, IntelKind.Pilot).SequenceEqual(new[] { "DANGERUS4U DEAD" }), "Full pilot name was split");
var ambiguous = Parse("Connorrr 3AE");
Check(ambiguous.Syntax.System is null && Text(ambiguous, IntelKind.System).Length == 0, "Ambiguous system shorthand linked");

var first = Parse("Eli Chameleo X5-0EM", "First sender");
var second = Parse("stabber", "Second sender");
var third = Parse("ikiturSa to follow", "Second sender");
Check(first.Syntax.System?.Name == "X5-0EM" && second.Syntax.System is null && third.Syntax.System is null, "System leaked between log rows");
Check(Text(second, IntelKind.Ship).SequenceEqual(new[] { "stabber" }) && Text(third, IntelKind.Ship).SequenceEqual(new[] { "ikiturSa" }), "Systemless hull was lost");
Check(Text(third, IntelKind.Pilot).Length == 0, "Ordinary follow-up words were linked");

const string scan = "https://dscan.info/v/f3be11d843cc";
const string killUrl = "https://zkillboard.com/kill/123456/";
var dscan = Parse($"8-WYQZ {scan}  Blackshadow007   DANGERUS4U DEAD Mike 187");
Check(Text(dscan, IntelKind.Url).SequenceEqual(new[] { scan }), "D-scan URL split");
Check(Text(dscan, IntelKind.Pilot).SequenceEqual(new[] { "Blackshadow007", "DANGERUS4U DEAD", "Mike 187" }), "Wrong span after URL");
var twoUrls = Parse($"{scan} Alexsale ({killUrl}), Connorrr");
Check(Text(twoUrls, IntelKind.Url).SequenceEqual(new[] { scan, killUrl }), "Lost or modified URL destination");
Check(Text(twoUrls, IntelKind.Pilot).SequenceEqual(new[] { "Alexsale", "Connorrr" }), "Candidate crossed a URL");
Check(Text(Parse("Q-3HS5 F-E-L-I-C-I-A"), IntelKind.Pilot).SequenceEqual(new[] { "F-E-L-I-C-I-A" }), "Verified hyphenated pilot was treated as a system code");

var count = Parse("78-0R6 +7");
Check(count.Syntax.ExtraCount == 7 && Text(count, IntelKind.Pilot).Length == 0, "Count became a pilot");
Check(Parse("78-0R6") is { Syntax: { IsClear: false, HasSighting: false } }, "System-only line became an incident or a clear");
Check(Parse("Q-3HS5 2x Stabber").Spans.Any(s => s.Kind == IntelKind.Ship && s.Count == 2), "Ship count lost");
Check(Text(Parse("Kill: Alexsale (Stabber)"), IntelKind.Pilot).SequenceEqual(new[] { "Alexsale" }) &&
      Text(Parse("Kill: Alexsale (Stabber)"), IntelKind.Ship).Length == 0, "Plain kill text did not link only the pilot");
Check(Text(Parse($"Kill: Alexsale (Stabber) {killUrl}"), IntelKind.Url).SequenceEqual(new[] { killUrl }), "Explicit killmail URL lost");
Check(Text(Parse("Q-3HS5 Kill"), IntelKind.Pilot).SequenceEqual(new[] { "Kill" }), "Pilot named Kill was treated as kill text");
var lowercase = Parse("88A-RA Raiden Rattlehead drauger");
Check(Text(lowercase, IntelKind.Pilot).SequenceEqual(new[] { "Raiden Rattlehead" }),
    "Lowercase drauger was incorrectly linked to Drauger");
Check(Text(Parse("88A-RA Drauger"), IntelKind.Pilot).SequenceEqual(new[] { "Drauger" }),
    "The exact-case Drauger pilot name did not link");
Check(Text(Parse("88A-RA raiden Rattlehead"), IntelKind.Pilot).Length == 0,
    "A partial case mismatch in a multi-word pilot name was accepted");
var gateProse = Parse("78-0R6 vaga male on msh gate");
Check(gateProse.Syntax.System?.Name == "78-0R6" && !gateProse.Syntax.HasMapContent(0, 0),
    "Gate-only prose became a map sighting");
Check(gateProse.Spans.Any(s => s.Kind == IntelKind.Gate && s.Name == "MSHD-4") &&
    Text(gateProse, IntelKind.Pilot).Length == 0, "Gate mention misclassified or prose linked as pilots");
Check(Text(Parse("78-0R6 gang just filamented out low sec outrider i think"), IntelKind.Pilot).Length == 0,
    "Ordinary lowercase words became pilot links despite exact lookup fixtures");
var confirmed = Parse("Millen Oriki 78-0R6");
Check(Text(confirmed, IntelKind.Pilot).SequenceEqual(new[] { "Millen Oriki" }) &&
    confirmed.Syntax.HasMapContent(1, 0), "Confirmed pilot-only reports must remain on the map");
Check(gate.Syntax.HasMapContent(0, 0), "An explicitly reported gate bubble must remain on the map");
Check(Text(Parse("88A-RA Alexsale  Connorrr"), IntelKind.Pilot).SequenceEqual(new[] { "Alexsale", "Connorrr" }),
    "Separate dragged pilot names were combined across a whitespace boundary");
var chatterWithPilot = Parse("78-0R6 Millen Oriki nv 3100 m/s");
Check(chatterWithPilot.Syntax.StatusText.Length == 0 && chatterWithPilot.Syntax.HasMapContent(1, 0),
    "Feed-only commentary entered the map or removed a confirmed sighting");
Check(Text(chatterWithPilot, IntelKind.Pilot).SequenceEqual(new[] { "Millen Oriki" }),
    "NV text disturbed a confirmed pilot report");
var nvPilot = Parse("78-0R6 Millen Oriki nv");
Check(nvPilot.Syntax.StatusText.Length == 0 && Text(nvPilot, IntelKind.Pilot).SequenceEqual(new[] { "Millen Oriki" }),
    "NV was treated as structured status or hid the pilot");
var noVisualPilot = Parse("78-0R6 Millen Oriki no visual");
Check(noVisualPilot.Syntax.StatusText.Length == 0 && Text(noVisualPilot, IntelKind.Pilot).SequenceEqual(new[] { "Millen Oriki" }),
    "No visual text was treated as structured status or hid the pilot");
Check(!Parse("78-0R6 no visual").Syntax.HasMapContent(0, 0), "An NV-only line created a map entry");
Check(Parse("78-0R6 nv").Syntax.StatusText.Length == 0, "Bare NV became structured status text");
Check(Parse("78-0R6 clr").Syntax.IsClear, "Clear stopped updating map state");
foreach (string body in new[] { "Q-3HS5 walleater", "walleater Q-3HS5",
    "walleater (Stabber Fleet Issue) Q-3HS5" })
{
    var exactLowercase = Parse(body);
    Check(Text(exactLowercase, IntelKind.Pilot).SequenceEqual(new[] { "walleater" }) &&
        exactLowercase.Syntax.HasMapContent(1, 0), "An exact lowercase pilot in a name field was missed");
}
Check(Text(Parse("Q-3HS5 Walleater"), IntelKind.Pilot).Length == 0, "Incorrect pilot case was accepted");
Check(Text(Parse("Q-3HS5 drauger"), IntelKind.Pilot).Length == 0, "Lowercase drauger matched Drauger");
Check(Text(Parse("walleater (Stabber Fleet Issue) Q-3HS5"), IntelKind.Ship)
    .SequenceEqual(new[] { "Stabber Fleet Issue" }), "Multi-word hull was split");
Console.WriteLine("Intel parser regression checks passed.");
