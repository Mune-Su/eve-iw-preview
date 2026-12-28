using System.Numerics;
using System.Text;
using AUTZ.IronWorks.Preview.Services;

// From the repo root: dotnet run --project tools/EveSettingsChecks
// Optional helpers for checking a real EVE settings file without modifying it:
//   --roundtrip <in.dat> <out.dat>
//   --selective <source.dat> <target.dat> <out.dat> <targetCharacterName>

if (args.Length == 3 && args[0] == "--roundtrip")
{
    var decoded = BlueMarshal.Decode(File.ReadAllBytes(args[1]));
    File.WriteAllBytes(args[2], BlueMarshal.Encode(decoded.Value, decoded.HadCrc));
    Console.WriteLine("round-trip file written");
    return;
}

if (args.Length == 5 && args[0] == "--selective")
{
    byte[] bytes = EveSettingsSelective.BuildCopy(File.ReadAllBytes(args[1]), File.ReadAllBytes(args[2]), args[4]);
    File.WriteAllBytes(args[3], bytes);
    Console.WriteLine("selective copy written");
    return;
}

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}

static BlueValue Bytes(string text) => BlueValue.BytesValue(Encoding.UTF8.GetBytes(text));
static BlueValue Tuple(params BlueValue[] items) => BlueValue.TupleValue(new List<BlueValue>(items));
static BlueValue List(params BlueValue[] items) => BlueValue.ListValue(new List<BlueValue>(items));
static BlueValue Str(string text) => BlueValue.StrValue(text);
static BlueValue Long(long value) => BlueValue.LongValue(new BigInteger(value));
static BlueValue Int(long value) => BlueValue.IntValue(value);
static BlueValue Setting(long timestamp, BlueValue value) => Tuple(Long(timestamp), value);

static BlueValue Settings(params (string Key, BlueValue Value)[] entries)
{
    var ui = new List<(BlueValue Key, BlueValue Value)>();
    foreach (var (key, value) in entries) ui.Add((Bytes(key), value));
    return BlueValue.DictValue(new List<(BlueValue Key, BlueValue Value)>
    {
        (Bytes("ui"), BlueValue.DictValue(ui)),
        (Bytes("windows"), Setting(1, Str("window-layout")))
    });
}

static int FindIndex(List<(BlueValue Key, BlueValue Value)> pairs, string name)
{
    for (int i = 0; i < pairs.Count; i++)
    {
        var key = pairs[i].Key;
        string text = key.Kind == BlueKind.Bytes ? Encoding.UTF8.GetString(key.Bytes) : key.Str;
        if (text == name) return i;
    }
    return -1;
}

static BlueValue Ui(BlueValue root)
{
    int index = FindIndex(root.Pairs, "ui");
    Check(index >= 0 && root.Pairs[index].Value.Kind == BlueKind.Dict, "decoded root has no ui dict");
    return root.Pairs[index].Value;
}

static BlueValue? Get(BlueValue root, string key)
{
    var ui = Ui(root);
    int index = FindIndex(ui.Pairs, key);
    return index >= 0 ? ui.Pairs[index].Value : null;
}

static bool Same(BlueValue a, BlueValue b)
{
    if (a.Kind != b.Kind) return false;
    return a.Kind switch
    {
        BlueKind.None => true,
        BlueKind.Bool => a.Bool == b.Bool,
        BlueKind.Int => a.Int == b.Int,
        BlueKind.Long => a.Long == b.Long,
        BlueKind.Float => (double.IsNaN(a.Float) && double.IsNaN(b.Float)) || a.Float.Equals(b.Float),
        BlueKind.Bytes => a.Bytes.AsSpan().SequenceEqual(b.Bytes),
        BlueKind.Str => a.Str == b.Str,
        BlueKind.Tuple or BlueKind.List => a.Items.Count == b.Items.Count &&
            a.Items.Zip(b.Items).All(pair => Same(pair.First, pair.Second)),
        BlueKind.Dict => a.Pairs.Count == b.Pairs.Count &&
            a.Pairs.Zip(b.Pairs).All(pair => Same(pair.First.Key, pair.Second.Key) && Same(pair.First.Value, pair.Second.Value)),
        BlueKind.Global => a.Name == b.Name,
        BlueKind.Instance => a.Name == b.Name && a.State is not null && b.State is not null && Same(a.State, b.State),
        BlueKind.Callback => a.State is not null && b.State is not null && Same(a.State, b.State),
        BlueKind.Reduce => a.NewObj == b.NewObj && a.ListItems.Count == b.ListItems.Count &&
            a.DictItems.Count == b.DictItems.Count &&
            Same(a.Callable!, b.Callable!) && Same(a.Args!, b.Args!) &&
            ((a.State is null && b.State is null) ||
             (a.State is not null && b.State is not null && Same(a.State, b.State))) &&
            a.ListItems.Zip(b.ListItems).All(pair => Same(pair.First, pair.Second)) &&
            a.DictItems.Zip(b.DictItems).All(pair =>
                Same(pair.First.Key, pair.Second.Key) && Same(pair.First.Value, pair.Second.Value)),
        _ => false
    };
}

// 1. Marshal round-trips every value family we can meet in settings files, with and without a checksum.
var sample = BlueValue.DictValue(new List<(BlueValue Key, BlueValue Value)>
{
    (Bytes("none"), BlueValue.None()),
    (Bytes("bool"), BlueValue.BoolValue(true)),
    (Bytes("int"), Int(long.MaxValue)),
    (Bytes("intMin"), Int(long.MinValue)),
    (Bytes("long"), Long(long.MaxValue)),
    (Bytes("longNeg"), BlueValue.LongValue(BigInteger.Parse("-123456789012345678901234567890"))),
    (Bytes("longZero"), BlueValue.LongValue(BigInteger.Zero)),
    (Bytes("float"), BlueValue.FloatValue(3.5)),
    (Bytes("floatZero"), BlueValue.FloatValue(0.0)),
    (Bytes("bytesEmpty"), BlueValue.BytesValue(Array.Empty<byte>())),
    (Bytes("byte"), BlueValue.BytesValue(new byte[] { 0xab })),
    (Bytes("bytes"), BlueValue.BytesValue(new byte[] { 0, 255, 1, 2 })),
    (Bytes("strEmpty"), Str("")),
    (Bytes("str"), Str("Target 'Name' \u2603")),
    (Tuple(Int(1), Str("two")), List(Int(0), Long(9), Bytes("x"))),
    (Str("global"), BlueValue.GlobalValue("__builtin__.dict")),
    (Str("instance"), BlueValue.InstanceValue("foo.Bar", BlueValue.DictValue(new List<(BlueValue, BlueValue)>()))),
    (Str("reduce"), new BlueValue
    {
        Kind = BlueKind.Reduce,
        NewObj = true,
        Callable = BlueValue.None(),
        Args = Tuple(BlueValue.GlobalValue("foo.Baz")),
        ListItems = new List<BlueValue> { Int(5) },
        DictItems = new List<(BlueValue Key, BlueValue Value)> { (Str("k"), Int(7)) }
    }),
    (Str("callback"), BlueValue.CallbackValue(Int(42)))
});
foreach (bool checksum in new[] { false, true })
{
    byte[] encoded = BlueMarshal.Encode(sample, checksum);
    BlueDecoded decoded = BlueMarshal.Decode(encoded);
    Check(decoded.HadCrc == checksum, "checksum flag was not preserved");
    Check(Same(sample, decoded.Value), "marshal round-trip changed a value");
}

// 2. Selective copy: source layout/content wins, target destination/market state stays, owner is rewritten.
var source = Settings(
    ("autopilot_waypoints", Setting(100, List(Long(1050204913087)))),
    ("market_searchText", Setting(101, Bytes("Tritanium"))),
    ("marketGroupID_groupList", Setting(102, Int(1698))),
    ("mycontracts_filter_owner", Setting(103, Str("Source Pilot"))),
    ("layoutKey", Setting(104, Str("source-layout"))),
    ("chatKey", Setting(105, List(Str("source-channel")))));
var target = Settings(
    ("autopilot_waypoints", Setting(200, List(Long(30000142)))),
    ("market_searchText", Setting(201, Bytes("Pyerite"))),
    ("marketGroupID_groupList", Setting(202, Int(42))),
    ("mycontracts_filter_owner", Setting(203, Str("Target Pilot"))),
    ("layoutKey", Setting(204, Str("target-layout"))),
    ("targetOnlyKey", Setting(205, Str("must-not-survive"))));

byte[] copied = EveSettingsSelective.BuildCopy(BlueMarshal.Encode(source, false), BlueMarshal.Encode(target, true), "Target Pilot");
BlueDecoded copiedDecoded = BlueMarshal.Decode(copied);
Check(copiedDecoded.HadCrc, "selective copy did not follow the target checksum style");
BlueValue copiedRoot = copiedDecoded.Value;
Check(Same(Get(copiedRoot, "autopilot_waypoints")!, Get(target, "autopilot_waypoints")!), "destination was not kept from target");
Check(Same(Get(copiedRoot, "market_searchText")!, Get(target, "market_searchText")!), "market search text was not kept from target");
Check(Same(Get(copiedRoot, "marketGroupID_groupList")!, Get(target, "marketGroupID_groupList")!), "market selection was not kept from target");
Check(Same(Get(copiedRoot, "layoutKey")!, Get(source, "layoutKey")!), "unrelated source setting was not copied");
Check(Same(Get(copiedRoot, "chatKey")!, Get(source, "chatKey")!), "unrelated source list was not copied");
Check(Get(copiedRoot, "targetOnlyKey") is null, "a non-preserved target-only key survived");
var owner = Get(copiedRoot, "mycontracts_filter_owner");
Check(owner is { Kind: BlueKind.Tuple, Items.Count: 2 } &&
      owner.Items[0].Kind == BlueKind.Long && owner.Items[0].Long == 103 &&
      owner.Items[1].Kind == BlueKind.Str && owner.Items[1].Str == "Target Pilot",
      "contracts owner was not rewritten to the target name while keeping the timestamp");

// 3. A preserved key the target never had is not copied from the source.
var sparseTarget = Settings(("layoutKey", Setting(300, Str("target-layout"))));
var sparseRoot = BlueMarshal.Decode(EveSettingsSelective.BuildCopy(
    BlueMarshal.Encode(source, false), BlueMarshal.Encode(sparseTarget, false), "Sparse Pilot")).Value;
Check(Get(sparseRoot, "autopilot_waypoints") is null, "source destination leaked into a target without one");
Check(Get(sparseRoot, "market_searchText") is null, "source market search leaked into a target without one");
Check(Get(sparseRoot, "marketGroupID_groupList") is null, "source market selection leaked into a target without one");
Check(Get(sparseRoot, "mycontracts_filter_owner") is { Items: [_, { Kind: BlueKind.Str, Str: "Sparse Pilot" }] },
    "owner was not set for a target without its own filter");

// 4. If the source has no owner filter, the target's own filter is kept.
var noOwnerSource = Settings(("layoutKey", Setting(400, Str("source-layout"))));
var keepOwnerRoot = BlueMarshal.Decode(EveSettingsSelective.BuildCopy(
    BlueMarshal.Encode(noOwnerSource, false), BlueMarshal.Encode(target, false), "Target Pilot")).Value;
Check(Same(Get(keepOwnerRoot, "mycontracts_filter_owner")!, Get(target, "mycontracts_filter_owner")!),
    "target owner filter was lost when the source had none");

// 5. Every real EVE settings file on this PC (when any exist) decodes, re-encodes and decodes identically.
string eveRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CCP", "EVE");
int realFiles = 0;
if (Directory.Exists(eveRoot))
{
    foreach (string file in Directory.EnumerateFiles(eveRoot, "core_*.dat", SearchOption.AllDirectories))
    {
        string name = Path.GetFileName(file);
        if (!(name.StartsWith("core_char_", StringComparison.Ordinal) || name.StartsWith("core_user_", StringComparison.Ordinal))) continue;
        try
        {
            BlueDecoded first = BlueMarshal.Decode(File.ReadAllBytes(file));
            BlueDecoded second = BlueMarshal.Decode(BlueMarshal.Encode(first.Value, first.HadCrc));
            Check(Same(first.Value, second.Value), "real settings file round-trip changed: " + file);
            realFiles++;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("real settings file check failed for " + file + ": " + ex.Message, ex);
        }
    }
}

Console.WriteLine($"EveSettingsChecks passed (real files checked: {realFiles}).");
