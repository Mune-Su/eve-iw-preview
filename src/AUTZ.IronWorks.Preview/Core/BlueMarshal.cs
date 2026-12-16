// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace AUTZ.IronWorks.Preview.Core;

// ---------- value model ----------

internal abstract class BmValue { }
internal sealed class BmNone : BmValue { public static readonly BmNone Instance = new(); }
internal sealed class BmBool : BmValue { public bool Value { get; } public BmBool(bool value) => Value = value; }
internal sealed class BmInt : BmValue { public long Value { get; } public BmInt(long value) => Value = value; }
internal sealed class BmLong : BmValue { public BigInteger Value { get; } public BmLong(BigInteger value) => Value = value; }
internal sealed class BmFloat : BmValue { public double Value { get; } public BmFloat(double value) => Value = value; }
/// <summary>A byte string (EVE's "str"): keys, names, anything the format treats as bytes.</summary>
internal sealed class BmBytes : BmValue { public byte[] Value { get; } public BmBytes(byte[] value) => Value = value; }
/// <summary>A unicode string (TY_UNICODE / TY_UTF8).</summary>
internal sealed class BmStr : BmValue { public string Value { get; } public BmStr(string value) => Value = value; }
internal sealed class BmGlobal : BmValue { public string Name { get; } public BmGlobal(string name) => Name = name; }
internal sealed class BmTuple : BmValue { public List<BmValue> Items { get; } = new(); }
internal sealed class BmList : BmValue { public List<BmValue> Items { get; } = new(); }
internal sealed class BmDict : BmValue { public List<KeyValuePair<BmValue, BmValue>> Pairs { get; } = new(); }
internal sealed class BmInstance : BmValue { public string Class { get; } public BmValue State { get; } public BmInstance(string cls, BmValue state) { Class = cls; State = state; } }
internal sealed class BmReduce : BmValue
{
    public bool NewObj { get; }
    public BmValue Callable { get; }
    public BmValue Args { get; }
    public BmValue? State { get; }
    public List<BmValue> ListItems { get; } = new();
    public List<KeyValuePair<BmValue, BmValue>> DictItems { get; } = new();
    public BmReduce(bool newObj, BmValue callable, BmValue args, BmValue? state) { NewObj = newObj; Callable = callable; Args = args; State = state; }
}
internal sealed class BmCallback : BmValue { public BmValue Inner { get; } public BmCallback(BmValue inner) => Inner = inner; }

internal sealed class BlueMarshalException(string message) : Exception(message);

/// <summary>
/// The blue.Marshal binary object format EVE uses for its local configuration files
/// (core_char_*.dat / core_user_*.dat). C# port of TrueBrain/blue-marshal-rs (MIT),
/// itself a faithful port of CCP's Marshal.cpp (MIT) from carbonengine/blue.
/// Decoding resolves shared references by inlining them; encoding writes every value
/// in full (no shared flags, no TY_REFERENCE), which Marshal.cpp reads back fine.
/// TY_DBROW / TY_WSTREAM / TY_PICKLE / TY_PICKLER are rejected - EVE configuration
/// files don't contain them.
/// </summary>
internal static class BlueMarshal
{
    // wire tags (enum PYTYPES in Marshal.h)
    private const byte TyNone = 1, TyGlobal = 2, TyInt64 = 3, TyInt32 = 4, TyInt16 = 5, TyInt8 = 6,
        TyIntN1 = 7, TyInt0 = 8, TyInt1 = 9, TyFloat = 10, TyFloat0 = 11, TyComplex = 12,
        TyStr = 13, TyStrEmpty = 14, TyStrChar = 15, TyStrShort = 16, TyStrTable = 17, TyUnicode = 18,
        TyBuffer = 19, TyTuple = 20, TyList = 21, TyDict = 22, TyInstance = 23, TyCallback = 25,
        TyPickle = 26, TyReference = 27, TyCrcCheck = 28, TyTrue = 31, TyFalse = 32, TyPickler = 33,
        TyReduce = 34, TyNewObj = 35, TyTuple0 = 36, TyTuple1 = 37, TyList0 = 38, TyList1 = 39,
        TyUnicode0 = 40, TyUnicode1 = 41, TyDbRow = 42, TyWStream = 43, TyTuple2 = 44, TyMark = 45,
        TyUtf8 = 46, TyLong = 47, TySignature = 126, TySignature2 = 125;
    private const byte TySharedFlag = 0x40, TyTypeMask = 0x3F;
    private const int RecursionLimit = 1000;

    /// <summary>The built-in string table (MARSHAL_STRINGS in Marshal.cpp), 1-based for TY_STR_TABLE.</summary>
    private static readonly string[] StringTable =
    [
        "*corpid", "*locationid", "age", "Asteroid", "authentication", "ballID", "beyonce", "bloodlineID",
        "capacity", "categoryID", "character", "characterID", "characterName", "characterType", "charID",
        "chatx", "clientID", "config", "contraband", "corporationDateTime", "corporationID", "createDateTime",
        "customInfo", "description", "divisionID", "DoDestinyUpdate", "dogmaIM", "EVE System", "flag",
        "foo.SlimItem", "gangID", "Gemini", "gender", "graphicID", "groupID", "header", "idName", "invbroker",
        "itemID", "items", "jumps", "line", "lines", "locationID", "locationName", "macho.CallReq",
        "macho.CallRsp", "macho.MachoAddress", "macho.Notification", "macho.SessionChangeNotification",
        "modules", "name", "objectCaching", "objectCaching.CachedObject", "OnChatJoin", "OnChatLeave",
        "OnChatSpeak", "OnGodmaShipEffect", "OnItemChange", "OnModuleAttributeChange", "OnMultiEvent",
        "orbitID", "ownerID", "ownerName", "quantity", "raceID", "RowClass", "securityStatus", "Sentry Gun",
        "sessionchange", "singleton", "skillEffect", "squadronID", "typeID", "used", "userID",
        "util.CachedObject", "util.IndexRowset", "util.Moniker", "util.Row", "util.Rowset", "*multicastID",
        "AddBalls", "AttackHit3", "AttackHit3R", "AttackHit4R", "DoDestinyUpdates", "GetLocationsEx",
        "InvalidateCachedObjects", "JoinChannel", "LSC", "LaunchMissile", "LeaveChannel", "OID+", "OID-",
        "OnAggressionChange", "OnCharGangChange", "OnCharNoLongerInStation", "OnCharNowInStation",
        "OnDamageMessage", "OnDamageStateChange", "OnEffectHit", "OnGangDamageStateChange", "OnLSC",
        "OnSpecialFX", "OnTarget", "RemoveBalls", "SendMessage", "SetMaxSpeed", "SetSpeedFraction",
        "TerminalExplosion", "address", "alert", "allianceID", "allianceid", "bid", "bookmark", "bounty",
        "channel", "charid", "constellationid", "corpID", "corpid", "corprole", "damage", "duration",
        "effects.Laser", "gangid", "gangrole", "hqID", "issued", "jit", "languageID", "locationid",
        "machoVersion", "marketProxy", "minVolume", "orderID", "price", "range", "regionID", "regionid",
        "role", "rolesAtAll", "rolesAtBase", "rolesAtHQ", "rolesAtOther", "shipid", "sn", "solarSystemID",
        "solarsystemid", "solarsystemid2", "source", "splash", "stationID", "stationid", "target", "userType",
        "userid", "volEntered", "volRemaining", "weapon",
        "agent.missionTemplatizedContent_BasicKillMission", "agent.missionTemplatizedContent_ResearchKillMission",
        "agent.missionTemplatizedContent_StorylineKillMission", "agent.missionTemplatizedContent_GenericStorylineKillMission",
        "agent.missionTemplatizedContent_BasicCourierMission", "agent.missionTemplatizedContent_ResearchCourierMission",
        "agent.missionTemplatizedContent_StorylineCourierMission", "agent.missionTemplatizedContent_GenericStorylineCourierMission",
        "agent.missionTemplatizedContent_BasicTradeMission", "agent.missionTemplatizedContent_ResearchTradeMission",
        "agent.missionTemplatizedContent_StorylineTradeMission", "agent.missionTemplatizedContent_GenericStorylineTradeMission",
        "agent.offerTemplatizedContent_BasicExchangeOffer", "agent.offerTemplatizedContent_BasicExchangeOffer_ContrabandDemand",
        "agent.offerTemplatizedContent_BasicExchangeOffer_Crafting", "agent.LoyaltyPoints", "agent.ResearchPoints",
        "agent.Credits", "agent.Item", "agent.Entity", "agent.Objective", "agent.FetchObjective",
        "agent.EncounterObjective", "agent.DungeonObjective", "agent.TransportObjective", "agent.Reward",
        "agent.TimeBonusReward", "agent.MissionReferral", "agent.Location", "agent.StandardMissionDetails",
        "agent.OfferDetails", "agent.ResearchMissionDetails", "agent.StorylineMissionDetails"
    ];

    // ---------- decoding ----------

    /// <summary>Decodes one marshal buffer (starting with TY_SIGNATURE or TY_SIGNATURE2). Throws
    /// BlueMarshalException when the file can't be read - the caller must then leave the file alone.</summary>
    public static BmValue Decode(byte[] buffer) => new Reader(buffer).Read();

    private sealed class Reader(byte[] buf)
    {
        private int _pos;
        private int _ssize = buf.Length;       // usable content length (version 0: excludes the trailing map)
        private int _version;
        private readonly List<BmValue> _shared = new();
        private int[] _mapping = [];
        private int _numSharedSeen;
        private int _recursion;
        private bool _gotCrc;
        private int _crcPos, _crcVal;

        private int Remaining => _ssize - _pos;

        private void Space(int n)
        {
            if (n < 0 || _pos + n > _ssize) throw new BlueMarshalException("unexpected end of marshal stream");
        }

        private byte U8() { Space(1); return buf[_pos++]; }
        private byte[] Bytes(int n) { Space(n); var s = buf[_pos..( _pos + n)]; _pos += n; return s; }
        private int I32() { var b = Bytes(4); return BitConverter.ToInt32(b); }
        private short I16() { var b = Bytes(2); return BitConverter.ToInt16(b); }
        private long I64() { var b = Bytes(8); return BitConverter.ToInt64(b); }
        private double F64() { var b = Bytes(8); return BitConverter.ToDouble(b); }

        /// <summary>Matches ReadStream::ReadInteger: one byte, or 0xFF followed by an i32.</summary>
        private int ReadInteger()
        {
            byte c = U8();
            return c == 0xFF ? I32() : c;
        }

        /// <summary>Matches ReadStream::GetBuff: length-prefixed byte string.</summary>
        private byte[] ReadBuff()
        {
            int len = ReadInteger();
            if (len < 0) throw new BlueMarshalException("negative buffer length");
            return Bytes(len);
        }

        public BmValue Read()
        {
            ReadHeader();
            var value = ReadObject();
            if (_gotCrc && _version > 0) VerifyCrc(_pos);
            return value;
        }

        private void ReadHeader()
        {
            byte tag = U8();
            if (tag == TySignature) _version = 0;
            else if (tag == TySignature2) _version = U8();
            else throw new BlueMarshalException("missing marshal signature");

            if (_version != 0) return;
            int mapcount = I32();
            if (mapcount < 0) throw new BlueMarshalException("negative mapcount");
            if (mapcount == 0) return;
            long maplen = (long)mapcount * 4;
            if (maplen > buf.Length || Remaining < maplen) throw new BlueMarshalException("truncated shared-object map");
            int mapStart = (int)(buf.Length - maplen);
            _mapping = new int[mapcount];
            for (int i = 0; i < mapcount; i++)
            {
                int v = BitConverter.ToInt32(buf, mapStart + i * 4);
                if (v < 1 || v > mapcount) throw new BlueMarshalException("bogus shared-object map entry");
                _mapping[i] = v;
            }
            _ssize = mapStart;
            _shared.AddRange(Enumerable.Range(0, mapcount).Select(_ => (BmValue)BmNone.Instance));
        }

        private int AllocSharedSlot()
        {
            if (_version == 0)
            {
                if (_numSharedSeen >= _mapping.Length) throw new BlueMarshalException("shared object table overflow");
                return _mapping[_numSharedSeen++] - 1;
            }
            _shared.Add(BmNone.Instance);
            return _shared.Count - 1;
        }

        private BmValue ResolveReference(int id)
        {
            int ix = _version == 0 ? id - 1 : id;
            if (ix < 0 || ix >= _shared.Count) throw new BlueMarshalException($"bad reference {id}");
            return _shared[ix];
        }

        private void VerifyCrc(int end)
        {
            end = Math.Min(end, buf.Length);
            if (end < _crcPos) throw new BlueMarshalException("crc range invalid");
            if (Adler32(1, buf.AsSpan(_crcPos, end - _crcPos)) != (uint)_crcVal)
                throw new BlueMarshalException("checksum mismatch");
        }

        private BmValue ReadObject()
        {
            if (++_recursion > RecursionLimit) throw new BlueMarshalException("marshal stream is nested too deeply");
            try { return ReadObjectInner(); }
            finally { _recursion--; }
        }

        private BmValue Store(bool shared, BmValue v, int slot = -1)
        {
            if (slot >= 0) { _shared[slot] = v; return v; }
            if (shared) { _shared[AllocSharedSlot()] = v; return v; }
            return v;
        }

        private BmValue ReadObjectInner()
        {
            byte raw = U8();
            bool shared = (raw & TySharedFlag) != 0;
            byte ty = (byte)(raw & TyTypeMask);
            switch (ty)
            {
                case TyNone: return BmNone.Instance;
                case TyTrue: return new BmBool(true);
                case TyFalse: return new BmBool(false);
                case TyIntN1: return new BmInt(-1);
                case TyInt0: return new BmInt(0);
                case TyInt1: return new BmInt(1);
                case TyInt8: return new BmInt((sbyte)U8());
                case TyInt16: return new BmInt(I16());
                case TyInt32: return new BmInt(I32());
                case TyInt64: return new BmInt(I64());
                case TyFloat0: return new BmFloat(0);
                case TyFloat: return new BmFloat(F64());
                case TyLong:
                {
                    var bytes = ReadBuff();
                    var v = new BmLong(bytes.Length == 0 ? BigInteger.Zero : new BigInteger(bytes, isUnsigned: false, isBigEndian: false));
                    return Store(shared, v);
                }
                case TyStrEmpty: return new BmBytes([]);
                case TyStrChar: return new BmBytes([U8()]);
                case TyStrShort: return new BmBytes(Bytes(U8()));
                case TyStrTable:
                {
                    int index = U8();
                    if (index < 1 || index > StringTable.Length) throw new BlueMarshalException($"bad string table index {index}");
                    return new BmBytes(Encoding.UTF8.GetBytes(StringTable[index - 1]));
                }
                case TyStr:
                case TyBuffer:
                {
                    var v = new BmBytes(ReadBuff());
                    return Store(shared, v);
                }
                case TyUnicode0: return new BmStr("");
                case TyUnicode1: return new BmStr(char.ConvertFromUtf32(BitConverter.ToUInt16(Bytes(2))));
                case TyUnicode:
                {
                    int len = ReadInteger();
                    if (len < 0) throw new BlueMarshalException("negative unicode length");
                    var units = new char[len];
                    var bytes = Bytes(len * 2);
                    for (int i = 0; i < len; i++) units[i] = (char)BitConverter.ToUInt16(bytes, i * 2);
                    return new BmStr(new string(units));
                }
                case TyUtf8:
                {
                    int len = ReadInteger();
                    if (len < 0) throw new BlueMarshalException("negative utf8 length");
                    try { return new BmStr(new UTF8Encoding(false, true).GetString(Bytes(len))); }
                    catch (DecoderFallbackException) { throw new BlueMarshalException("bad utf-8 data"); }
                }
                case TyGlobal:
                {
                    var v = new BmGlobal(new UTF8Encoding(false, true).GetString(ReadBuff()));
                    return Store(shared, v);
                }
                case TyTuple0: return new BmTuple();
                case TyTuple1: return ReadContainer(new BmTuple(), shared, 1);
                case TyTuple2: return ReadContainer(new BmTuple(), shared, 2);
                case TyTuple: return ReadContainer(new BmTuple(), shared, ReadCount("tuple"));
                case TyList0: return new BmList();
                case TyList1: return ReadContainer(new BmList(), shared, 1);
                case TyList: return ReadContainer(new BmList(), shared, ReadCount("list"));
                case TyDict: return ReadDict(shared, ReadCount("dict"));
                case TyInstance:
                {
                    int slot = shared ? AllocSharedSlot() : -1;
                    var guid = ReadObject();
                    if (AsString(guid) is not { } cls) throw new BlueMarshalException("instance guid isn't a string");
                    var state = ReadObject();
                    return Store(shared, new BmInstance(cls, state), slot);
                }
                case TyReduce:
                case TyNewObj:
                {
                    bool newObj = ty == TyNewObj;
                    int slot = shared ? AllocSharedSlot() : -1;
                    if (ReadObject() is not BmTuple payload || payload.Items.Count == 0)
                        throw new BlueMarshalException("reduce payload isn't a tuple");
                    var items = payload.Items;
                    BmValue callable, args; BmValue? state;
                    if (newObj)
                    {
                        callable = BmNone.Instance;
                        args = items[0];
                        state = items.Count > 1 ? items[1] : null;
                    }
                    else
                    {
                        if (items.Count < 2) throw new BlueMarshalException("reduce tuple too short");
                        callable = items[0];
                        args = items[1];
                        state = items.Count > 2 ? items[2] : null;
                    }
                    var reduce = new BmReduce(newObj, callable, args, state);
                    ReadMarked(reduce.ListItems, null);
                    ReadMarked(null, reduce.DictItems);
                    return Store(shared, reduce, slot);
                }
                case TyCallback: return new BmCallback(ReadObject());
                case TyReference: return ResolveReference(ReadInteger());
                case TyCrcCheck:
                {
                    _crcVal = I32();
                    _gotCrc = true;
                    _crcPos = _pos;
                    if (_version == 0) VerifyCrc(buf.Length);
                    return ReadObject();
                }
                case TyDbRow: throw new BlueMarshalException("TY_DBROW is not supported");
                case TyWStream: throw new BlueMarshalException("TY_WSTREAM is not supported");
                case TyPickle:
                case TyPickler: throw new BlueMarshalException("TY_PICKLE is not supported");
                case TyComplex: throw new BlueMarshalException("TY_COMPLEX is not supported");
                default: throw new BlueMarshalException($"unknown type tag {ty}");
            }
        }

        private int ReadCount(string what)
        {
            int len = ReadInteger();
            if (len < 0) throw new BlueMarshalException($"negative {what} length");
            Space(len);          // each item is at least one byte: fail fast on absurd counts
            return len;
        }

        private BmValue ReadContainer(BmValue container, bool shared, int count)
        {
            int slot = shared ? AllocSharedSlot() : -1;
            var items = container is BmTuple t ? t.Items : ((BmList)container).Items;
            for (int i = 0; i < count; i++) items.Add(ReadObject());
            return Store(shared, container, slot);
        }

        private BmDict ReadDict(bool shared, int count)
        {
            int slot = shared ? AllocSharedSlot() : -1;
            var dict = new BmDict();
            for (int i = 0; i < count; i++)
            {
                // value is read before key, matching Marshal.cpp ('d')
                var val = ReadObject();
                var key = ReadObject();
                dict.Pairs.Add(new KeyValuePair<BmValue, BmValue>(key, val));
            }
            return (BmDict)Store(shared, dict, slot);
        }

        /// <summary>Reads values (or key/value pairs) until a TY_MARK.</summary>
        private void ReadMarked(List<BmValue>? list, List<KeyValuePair<BmValue, BmValue>>? pairs)
        {
            while (true)
            {
                byte t = Peek();
                if ((t & TyTypeMask) == TyMark) { U8(); return; }
                if (list is not null) { list.Add(ReadObject()); continue; }
                var key = ReadObject();
                var val = ReadObject();
                pairs!.Add(new KeyValuePair<BmValue, BmValue>(key, val));
            }
        }

        private byte Peek() { Space(1); return buf[_pos]; }

        private static string? AsString(BmValue v) => v switch
        {
            BmStr s => s.Value,
            BmBytes b => TryUtf8(b.Value),
            _ => null
        };

        private static string? TryUtf8(byte[] bytes)
        {
            try { return new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException) { return null; }
        }
    }

    // ---------- encoding ----------

    /// <summary>Encodes a value as a version-1 stream with an adler32 checksum, the shape Marshal.cpp
    /// reads natively. Shared references are never emitted: every value is written in full.</summary>
    public static byte[] Encode(BmValue value)
    {
        var w = new Writer();
        w.Buf.Add(TySignature2);
        w.Buf.Add(1);                                   // stream version 1
        w.Buf.Add(TyCrcCheck);
        int crcPos = w.Buf.Count;
        w.Buf.AddRange([0, 0, 0, 0]);                   // placeholder
        w.Write(value);
        byte[] bytes = w.Buf.ToArray();
        uint crc = Adler32(1, bytes.AsSpan(crcPos + 4));
        BitConverter.GetBytes(crc).CopyTo(bytes, crcPos);
        return bytes;
    }

    private sealed class Writer
    {
        public readonly List<byte> Buf = new();
        private int _recursion;

        private void Raw(byte t) => Buf.Add(t);

        /// <summary>Matches WriteStream::WriteInteger: one byte for 0-254, else 0xFF + i32.</summary>
        private void WriteInteger(int v)
        {
            if (v is >= 0 and < 0xFF) Buf.Add((byte)v);
            else { Buf.Add(0xFF); Buf.AddRange(BitConverter.GetBytes(v)); }
        }

        private void WriteBuff(byte[] data)
        {
            WriteInteger(data.Length);
            Buf.AddRange(data);
        }

        public void Write(BmValue v)
        {
            if (++_recursion > RecursionLimit) throw new BlueMarshalException("value is nested too deeply");
            try { WriteInner(v); }
            finally { _recursion--; }
        }

        private void WriteInner(BmValue v)
        {
            switch (v)
            {
                case BmNone: Raw(TyNone); break;
                case BmBool b: Raw(b.Value ? TyTrue : TyFalse); break;
                case BmInt i: WriteInt(i.Value); break;
                case BmLong l:
                    Raw(TyLong);
                    WriteBuff(l.Value.IsZero ? [] : l.Value.ToByteArray(isUnsigned: false, isBigEndian: false));
                    break;
                case BmFloat f:
                    if (f.Value == 0) Raw(TyFloat0);
                    else { Raw(TyFloat); Buf.AddRange(BitConverter.GetBytes(f.Value)); }
                    break;
                case BmBytes bytes:
                    if (bytes.Value.Length == 0) Raw(TyStrEmpty);
                    else if (bytes.Value.Length == 1) { Raw(TyStrChar); Buf.Add(bytes.Value[0]); }
                    else { Raw(TyBuffer); WriteBuff(bytes.Value); }
                    break;
                case BmStr s:
                    if (s.Value.Length == 0) Raw(TyUnicode0);
                    else { Raw(TyUtf8); var utf8 = Encoding.UTF8.GetBytes(s.Value); WriteInteger(utf8.Length); Buf.AddRange(utf8); }
                    break;
                case BmGlobal g:
                    Raw(TyGlobal);
                    WriteBuff(Encoding.UTF8.GetBytes(g.Name));
                    break;
                case BmTuple t:
                    switch (t.Items.Count)
                    {
                        case 0: Raw(TyTuple0); break;
                        case 1: Raw(TyTuple1); Write(t.Items[0]); break;
                        case 2: Raw(TyTuple2); Write(t.Items[0]); Write(t.Items[1]); break;
                        default:
                            Raw(TyTuple); WriteInteger(t.Items.Count);
                            foreach (var item in t.Items) Write(item);
                            break;
                    }
                    break;
                case BmList list:
                    if (list.Items.Count == 0) Raw(TyList0);
                    else if (list.Items.Count == 1) { Raw(TyList1); Write(list.Items[0]); }
                    else
                    {
                        Raw(TyList); WriteInteger(list.Items.Count);
                        foreach (var item in list.Items) Write(item);
                    }
                    break;
                case BmDict dict:
                    Raw(TyDict); WriteInteger(dict.Pairs.Count);
                    foreach (var pair in dict.Pairs)
                    {
                        // value before key, matching Marshal.cpp ('d')
                        Write(pair.Value);
                        Write(pair.Key);
                    }
                    break;
                case BmInstance instance:
                    Raw(TyInstance);
                    WriteBytes(Encoding.UTF8.GetBytes(instance.Class));   // the guid is a plain string, not a global
                    Write(instance.State);
                    break;
                case BmReduce reduce:
                {
                    Raw(reduce.NewObj ? TyNewObj : TyReduce);
                    var payload = new BmTuple();
                    if (reduce.NewObj)
                    {
                        payload.Items.Add(reduce.Args);
                        if (reduce.State is not null) payload.Items.Add(reduce.State);
                    }
                    else
                    {
                        payload.Items.Add(reduce.Callable);
                        payload.Items.Add(reduce.Args);
                        if (reduce.State is not null) payload.Items.Add(reduce.State);
                    }
                    Write(payload);
                    foreach (var item in reduce.ListItems) Write(item);
                    Raw(TyMark);
                    foreach (var pair in reduce.DictItems) { Write(pair.Key); Write(pair.Value); }
                    Raw(TyMark);
                    break;
                }
                case BmCallback callback:
                    Raw(TyCallback);
                    Write(callback.Inner);
                    break;
                default: throw new BlueMarshalException("cannot encode " + v.GetType().Name);
            }
        }

        private void WriteInt(long i)
        {
            switch (i)
            {
                case -1: Raw(TyIntN1); return;
                case 0: Raw(TyInt0); return;
                case 1: Raw(TyInt1); return;
            }
            if (i is >= sbyte.MinValue and <= sbyte.MaxValue) { Raw(TyInt8); Buf.Add((byte)(sbyte)i); }
            else if (i is >= short.MinValue and <= short.MaxValue) { Raw(TyInt16); Buf.AddRange(BitConverter.GetBytes((short)i)); }
            else if (i is >= int.MinValue and <= int.MaxValue) { Raw(TyInt32); Buf.AddRange(BitConverter.GetBytes((int)i)); }
            else { Raw(TyInt64); Buf.AddRange(BitConverter.GetBytes(i)); }
        }

        private void WriteBytes(byte[] b)
        {
            if (b.Length == 0) Raw(TyStrEmpty);
            else if (b.Length == 1) { Raw(TyStrChar); Buf.Add(b[0]); }
            else { Raw(TyBuffer); WriteBuff(b); }
        }
    }

    /// <summary>Zlib's adler32 with seed 1, what Marshal.cpp uses for its stream checksum.</summary>
    private static uint Adler32(uint seed, ReadOnlySpan<byte> data)
    {
        const uint mod = 65521;
        uint a = seed & 0xFFFF, b = (seed >> 16) & 0xFFFF;
        for (int i = 0; i < data.Length; i++)
        {
            a += data[i];
            b += a;
        }
        return ((b % mod) << 16) | (a % mod);
    }

    // ---------- inspection helpers ----------

    /// <summary>The bytes of a byte-string value decoded as text when it is printable, else null.</summary>
    public static string? AsText(BmValue v) => v switch
    {
        BmStr s => s.Value,
        BmBytes b => IsPrintable(b.Value) ? Encoding.UTF8.GetString(b.Value) : null,
        _ => null
    };

    private static bool IsPrintable(byte[] bytes)
    {
        if (bytes.Length == 0) return true;
        try { new UTF8Encoding(false, true).GetChars(bytes); }
        catch (DecoderFallbackException) { return false; }
        return bytes.All(b => b is >= 0x20 and < 0x7F || b is (byte)'\t' or (byte)'\n' or (byte)'\r');
    }

    /// <summary>Reads a dict value by its text key (byte or unicode string keys).</summary>
    public static BmValue? Get(BmDict dict, string key) =>
        dict.Pairs.FirstOrDefault(p => AsText(p.Key)?.Equals(key, StringComparison.Ordinal) == true).Value;

    /// <summary>A readable JSON view of the tree, for debugging and the round-trip gate
    /// (encode(decode(x)) must dump identically to x).</summary>
    public static string DumpJson(BmValue value)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            WriteJson(json, value);
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteJson(Utf8JsonWriter json, BmValue v)
    {
        switch (v)
        {
            case BmNone: json.WriteNullValue(); break;
            case BmBool b: json.WriteBooleanValue(b.Value); break;
            case BmInt i: json.WriteNumberValue(i.Value); break;
            case BmLong l:
                if (l.Value >= long.MinValue && l.Value <= long.MaxValue) json.WriteNumberValue((long)l.Value);
                else json.WriteStringValue("long:" + l.Value.ToString());
                break;
            case BmFloat f:
                if (double.IsFinite(f.Value)) json.WriteNumberValue(f.Value);
                else json.WriteStringValue("float:" + (double.IsNaN(f.Value) ? "nan" : f.Value > 0 ? "inf" : "-inf"));
                break;
            case BmBytes b:
                if (IsPrintable(b.Value)) json.WriteStringValue(Encoding.UTF8.GetString(b.Value));
                else json.WriteStringValue("bytes:b64:" + Convert.ToBase64String(b.Value));
                break;
            case BmStr s: json.WriteStringValue(s.Value); break;
            case BmGlobal g: json.WriteStringValue("global:" + g.Name); break;
            case BmTuple t:
                json.WriteStartObject();
                json.WritePropertyName("tuple");
                json.WriteStartArray();
                foreach (var item in t.Items) WriteJson(json, item);
                json.WriteEndArray();
                json.WriteEndObject();
                break;
            case BmList list:
                json.WriteStartArray();
                foreach (var item in list.Items) WriteJson(json, item);
                json.WriteEndArray();
                break;
            case BmDict dict:
            {
                bool asObject = dict.Pairs.Select(p => AsText(p.Key)).All(k => k is not null)
                                && dict.Pairs.Select(p => AsText(p.Key)).Distinct().Count() == dict.Pairs.Count;
                if (asObject)
                {
                    json.WriteStartObject();
                    foreach (var pair in dict.Pairs)
                    {
                        json.WritePropertyName(AsText(pair.Key)!);
                        WriteJson(json, pair.Value);
                    }
                    json.WriteEndObject();
                }
                else
                {
                    json.WriteStartArray();
                    foreach (var pair in dict.Pairs)
                    {
                        json.WriteStartArray();
                        WriteJson(json, pair.Key);
                        WriteJson(json, pair.Value);
                        json.WriteEndArray();
                    }
                    json.WriteEndArray();
                }
                break;
            }
            case BmInstance instance:
                json.WriteStartObject();
                json.WritePropertyName("instance");
                json.WriteStartObject();
                json.WriteString("class", instance.Class);
                json.WritePropertyName("state");
                WriteJson(json, instance.State);
                json.WriteEndObject();
                json.WriteEndObject();
                break;
            case BmReduce reduce:
                json.WriteStartObject();
                json.WritePropertyName("reduce");
                json.WriteStartObject();
                json.WriteBoolean("newobj", reduce.NewObj);
                json.WritePropertyName("callable");
                WriteJson(json, reduce.Callable);
                json.WritePropertyName("args");
                WriteJson(json, reduce.Args);
                if (reduce.State is not null)
                {
                    json.WritePropertyName("state");
                    WriteJson(json, reduce.State);
                }
                json.WritePropertyName("list_items");
                json.WriteStartArray();
                foreach (var item in reduce.ListItems) WriteJson(json, item);
                json.WriteEndArray();
                json.WritePropertyName("dict_items");
                json.WriteStartArray();
                foreach (var pair in reduce.DictItems)
                {
                    json.WriteStartArray();
                    WriteJson(json, pair.Key);
                    WriteJson(json, pair.Value);
                    json.WriteEndArray();
                }
                json.WriteEndArray();
                json.WriteEndObject();
                json.WriteEndObject();
                break;
            case BmCallback callback:
                json.WriteStartObject();
                json.WritePropertyName("callback");
                WriteJson(json, callback.Inner);
                json.WriteEndObject();
                break;
            default: json.WriteStringValue("?"); break;
        }
    }
}
