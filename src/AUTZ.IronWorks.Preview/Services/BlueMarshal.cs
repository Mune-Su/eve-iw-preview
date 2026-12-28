// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
//
// A small C# port of TrueBrain's blue-marshal-rs (MIT, Copyright (c) 2026 TrueBrain),
// itself ported from CCP's blue Marshal.cpp. See THIRD-PARTY-NOTICES.md.
using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace AUTZ.IronWorks.Preview.Services;

internal enum BlueKind
{
    None,
    Bool,
    Int,
    Long,
    Float,
    Bytes,
    Str,
    Tuple,
    List,
    Dict,
    Global,
    Instance,
    Reduce,
    Callback
}

/// <summary>One decoded blue.Marshal object. Int (Python int) and Long (Python long) stay distinct so
/// re-encoding keeps the same wire family; bytes and unicode strings stay distinct too.</summary>
internal sealed class BlueValue
{
    public BlueKind Kind { get; init; }
    public bool Bool { get; init; }
    public long Int { get; init; }
    public BigInteger Long { get; init; }
    public double Float { get; init; }
    public byte[] Bytes { get; init; } = Array.Empty<byte>();
    public string Str { get; init; } = "";
    public List<BlueValue> Items { get; init; } = new();
    public List<(BlueValue Key, BlueValue Value)> Pairs { get; init; } = new();
    public string Name { get; init; } = "";
    public BlueValue? State { get; init; }
    public bool NewObj { get; init; }
    public BlueValue? Callable { get; init; }
    public BlueValue? Args { get; init; }
    public List<BlueValue> ListItems { get; init; } = new();
    public List<(BlueValue Key, BlueValue Value)> DictItems { get; init; } = new();

    public static BlueValue None() => new() { Kind = BlueKind.None };
    public static BlueValue BoolValue(bool value) => new() { Kind = BlueKind.Bool, Bool = value };
    public static BlueValue IntValue(long value) => new() { Kind = BlueKind.Int, Int = value };
    public static BlueValue LongValue(BigInteger value) => new() { Kind = BlueKind.Long, Long = value };
    public static BlueValue FloatValue(double value) => new() { Kind = BlueKind.Float, Float = value };
    public static BlueValue BytesValue(byte[] value) => new() { Kind = BlueKind.Bytes, Bytes = value };
    public static BlueValue StrValue(string value) => new() { Kind = BlueKind.Str, Str = value };
    public static BlueValue TupleValue(List<BlueValue> items) => new() { Kind = BlueKind.Tuple, Items = items };
    public static BlueValue ListValue(List<BlueValue> items) => new() { Kind = BlueKind.List, Items = items };
    public static BlueValue DictValue(List<(BlueValue Key, BlueValue Value)> pairs) => new() { Kind = BlueKind.Dict, Pairs = pairs };
    public static BlueValue GlobalValue(string name) => new() { Kind = BlueKind.Global, Name = name };
    public static BlueValue InstanceValue(string className, BlueValue state) => new() { Kind = BlueKind.Instance, Name = className, State = state };
    public static BlueValue CallbackValue(BlueValue data) => new() { Kind = BlueKind.Callback, State = data };
}

internal sealed record BlueDecoded(BlueValue Value, bool HadCrc);

/// <summary>Reads and writes EVE's blue.Marshal binary settings format without losing value types,
/// timestamps or structure. Encoding writes format version 1 without shared-reference elision, which
/// EVE reads natively, and preserves whether the decoded stream carried an Adler-32 checksum.</summary>
internal static class BlueMarshal
{
    private const byte TySignature = 126;
    private const byte TySignature2 = 125;
    private const byte TyNone = 1;
    private const byte TyGlobal = 2;
    private const byte TyInt64 = 3;
    private const byte TyInt32 = 4;
    private const byte TyInt16 = 5;
    private const byte TyInt8 = 6;
    private const byte TyIntN1 = 7;
    private const byte TyInt0 = 8;
    private const byte TyInt1 = 9;
    private const byte TyFloat = 10;
    private const byte TyFloat0 = 11;
    private const byte TyStr = 13;
    private const byte TyStrEmpty = 14;
    private const byte TyStrChar = 15;
    private const byte TyStrShort = 16;
    private const byte TyStrTable = 17;
    private const byte TyUnicode = 18;
    private const byte TyBuffer = 19;
    private const byte TyTuple = 20;
    private const byte TyList = 21;
    private const byte TyDict = 22;
    private const byte TyInstance = 23;
    private const byte TyCallback = 25;
    private const byte TyReference = 27;
    private const byte TyCrcCheck = 28;
    private const byte TyTrue = 31;
    private const byte TyFalse = 32;
    private const byte TyPickler = 33;
    private const byte TyReduce = 34;
    private const byte TyNewObj = 35;
    private const byte TyTuple0 = 36;
    private const byte TyTuple1 = 37;
    private const byte TyList0 = 38;
    private const byte TyList1 = 39;
    private const byte TyUnicode0 = 40;
    private const byte TyUnicode1 = 41;
    private const byte TyDbRow = 42;
    private const byte TyWStream = 43;
    private const byte TyTuple2 = 44;
    private const byte TyMark = 45;
    private const byte TyUtf8 = 46;
    private const byte TyLong = 47;
    private const byte TySharedFlag = 0x40;
    private const byte TyTypeMask = 0x3F;
    private const int RecursionLimit = 1000;

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly UnicodeEncoding StrictUtf16 = new(false, false, true);

    // 1-based built-in string table copied verbatim from Marshal.cpp (same order as blue-marshal-rs).
    private static readonly string[] MarshalStrings =
    {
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
        "agent.missionTemplatizedContent_StorylineKillMission",
        "agent.missionTemplatizedContent_GenericStorylineKillMission",
        "agent.missionTemplatizedContent_BasicCourierMission",
        "agent.missionTemplatizedContent_ResearchCourierMission",
        "agent.missionTemplatizedContent_StorylineCourierMission",
        "agent.missionTemplatizedContent_GenericStorylineCourierMission",
        "agent.missionTemplatizedContent_BasicTradeMission",
        "agent.missionTemplatizedContent_ResearchTradeMission",
        "agent.missionTemplatizedContent_StorylineTradeMission",
        "agent.missionTemplatizedContent_GenericStorylineTradeMission",
        "agent.offerTemplatizedContent_BasicExchangeOffer",
        "agent.offerTemplatizedContent_BasicExchangeOffer_ContrabandDemand",
        "agent.offerTemplatizedContent_BasicExchangeOffer_Crafting", "agent.LoyaltyPoints",
        "agent.ResearchPoints", "agent.Credits", "agent.Item", "agent.Entity", "agent.Objective",
        "agent.FetchObjective", "agent.EncounterObjective", "agent.DungeonObjective",
        "agent.TransportObjective", "agent.Reward", "agent.TimeBonusReward", "agent.MissionReferral",
        "agent.Location", "agent.StandardMissionDetails", "agent.OfferDetails",
        "agent.ResearchMissionDetails", "agent.StorylineMissionDetails"
    };

    public static BlueDecoded Decode(byte[] buffer)
    {
        var reader = new Reader(buffer);
        reader.ReadHeader();
        BlueValue value = reader.ReadObject();
        if (reader.GotCrc && reader.Version > 0) reader.VerifyCrc(reader.Position);
        return new BlueDecoded(value, reader.GotCrc);
    }

    public static byte[] Encode(BlueValue value, bool checksum)
    {
        var writer = new Writer();
        writer.WriteRawType(TySignature2);
        writer.WriteU8(1);
        int? crcPos = null;
        if (checksum)
        {
            writer.WriteRawType(TyCrcCheck);
            crcPos = writer.Length;
            writer.WriteI32(0);
        }
        writer.WriteValue(value);
        if (crcPos is int pos)
        {
            uint crc = Adler32(1, writer.Slice(pos + 4, writer.Length - (pos + 4)));
            writer.PatchI32(pos, unchecked((int)crc));
        }
        return writer.ToArray();
    }

    private static uint Adler32(uint seed, ReadOnlySpan<byte> data)
    {
        const uint ModAdler = 65521;
        uint a = seed & 0xffff;
        uint b = (seed >> 16) & 0xffff;
        for (int offset = 0; offset < data.Length; offset += 5552)
        {
            int end = Math.Min(data.Length, offset + 5552);
            for (int i = offset; i < end; i++)
            {
                a += data[i];
                b += a;
            }
            a %= ModAdler;
            b %= ModAdler;
        }
        return (b << 16) | a;
    }

    private sealed class Reader
    {
        private readonly byte[] _buf;
        private int _pos;
        private int _ssize;
        private byte _version;
        private readonly List<BlueValue> _shared = new();
        private int[] _mapping = Array.Empty<int>();
        private int _numSharedSeen;
        private int _recursion;
        private bool _gotCrc;
        private int _crcPos;
        private int _crcVal;

        public bool GotCrc => _gotCrc;
        public byte Version => _version;
        public int Position => _pos;

        public Reader(byte[] buffer)
        {
            _buf = buffer;
            _ssize = buffer.Length;
        }

        private int Remaining => Math.Max(0, _ssize - _pos);

        private void CheckSpace(int n)
        {
            if (n < 0 || n > Remaining) throw new InvalidDataException("Unexpected end of marshal data");
        }

        private byte ReadU8()
        {
            CheckSpace(1);
            return _buf[_pos++];
        }

        private ReadOnlySpan<byte> ReadSpan(int n)
        {
            CheckSpace(n);
            var span = _buf.AsSpan(_pos, n);
            _pos += n;
            return span;
        }

        private int ReadI32() => BinaryPrimitives.ReadInt32LittleEndian(ReadSpan(4));
        private short ReadI16() => BinaryPrimitives.ReadInt16LittleEndian(ReadSpan(2));
        private sbyte ReadI8() => unchecked((sbyte)ReadU8());
        private long ReadI64() => BinaryPrimitives.ReadInt64LittleEndian(ReadSpan(8));
        private double ReadF64() => BitConverter.Int64BitsToDouble(ReadI64());

        private int ReadInteger()
        {
            byte c = ReadU8();
            return c == byte.MaxValue ? ReadI32() : c;
        }

        private byte[] ReadBuff()
        {
            int len = ReadInteger();
            if (len < 0) throw new InvalidDataException("Negative buffer length");
            return ReadSpan(len).ToArray();
        }

        private byte ReadRawType() => ReadU8();

        private byte PeekRawType()
        {
            byte t = ReadRawType();
            _pos--;
            return t;
        }

        public void ReadHeader()
        {
            byte tag = ReadRawType();
            if (tag == TySignature)
            {
                _version = 0;
            }
            else if (tag == TySignature2)
            {
                _version = ReadU8();
            }
            else
            {
                throw new InvalidDataException("Missing marshal signature");
            }

            if (_version != 0) return;
            int mapCount = ReadI32();
            if (mapCount < 0) throw new InvalidDataException("Negative shared-object map count");
            if (mapCount == 0) return;
            long mapLen = (long)mapCount * 4;
            if (mapLen > _buf.Length || mapLen > Remaining)
                throw new InvalidDataException("Truncated shared-object map");
            int mapStart = _buf.Length - (int)mapLen;
            _mapping = new int[mapCount];
            for (int i = 0; i < mapCount; i++)
            {
                int v = BinaryPrimitives.ReadInt32LittleEndian(_buf.AsSpan(mapStart + i * 4, 4));
                if (v < 1 || v > mapCount) throw new InvalidDataException("Bogus shared-object map entry");
                _mapping[i] = v;
            }
            _ssize = mapStart;
            for (int i = 0; i < mapCount; i++) _shared.Add(BlueValue.None());
        }

        private BlueValue MarkAndStore(BlueValue value)
        {
            int ix = AllocSharedSlot();
            _shared[ix] = value;
            return value;
        }

        private int AllocSharedSlot()
        {
            if (_version == 0)
            {
                if (_numSharedSeen >= _mapping.Length)
                    throw new InvalidDataException("Shared object table overflow");
                int ix = _mapping[_numSharedSeen] - 1;
                _numSharedSeen++;
                return ix;
            }
            int next = _shared.Count;
            _shared.Add(BlueValue.None());
            return next;
        }

        private void UpdateShared(int ix, BlueValue value) => _shared[ix] = value;

        private BlueValue ResolveReference(int id)
        {
            int ix = _version == 0 ? id - 1 : id;
            if (ix < 0 || ix >= _shared.Count) throw new InvalidDataException($"Bad marshal reference {id}");
            return _shared[ix];
        }

        public void VerifyCrc(int end)
        {
            end = Math.Min(end, _buf.Length);
            if (end < _crcPos) throw new InvalidDataException("Invalid CRC range");
            int computed = unchecked((int)Adler32(1, _buf.AsSpan(_crcPos, end - _crcPos)));
            if (computed != _crcVal) throw new InvalidDataException("Marshal checksum mismatch");
        }

        public BlueValue ReadObject()
        {
            _recursion++;
            if (_recursion > RecursionLimit) throw new InvalidDataException("Marshal recursion limit exceeded");
            try { return ReadObjectInner(); }
            finally { _recursion--; }
        }

        private BlueValue ReadObjectInner()
        {
            byte raw = ReadRawType();
            bool shared = (raw & TySharedFlag) != 0;
            byte ty = (byte)(raw & TyTypeMask);

            switch (ty)
            {
                case TyNone: return BlueValue.None();
                case TyTrue: return BlueValue.BoolValue(true);
                case TyFalse: return BlueValue.BoolValue(false);
                case TyIntN1: return BlueValue.IntValue(-1);
                case TyInt0: return BlueValue.IntValue(0);
                case TyInt1: return BlueValue.IntValue(1);
                case TyInt8: return BlueValue.IntValue(ReadI8());
                case TyInt16: return BlueValue.IntValue(ReadI16());
                case TyInt32: return BlueValue.IntValue(ReadI32());
                case TyInt64: return BlueValue.IntValue(ReadI64());
                case TyFloat0: return BlueValue.FloatValue(0.0);
                case TyFloat: return BlueValue.FloatValue(ReadF64());
                case TyLong:
                {
                    byte[] bytes = ReadBuff();
                    BigInteger n = bytes.Length == 0
                        ? BigInteger.Zero
                        : new BigInteger(bytes, isUnsigned: false, isBigEndian: false);
                    BlueValue v = BlueValue.LongValue(n);
                    return shared ? MarkAndStore(v) : v;
                }
                case TyStrEmpty: return BlueValue.BytesValue(Array.Empty<byte>());
                case TyStrChar: return BlueValue.BytesValue(new[] { ReadU8() });
                case TyStrShort:
                {
                    int n = ReadU8();
                    return BlueValue.BytesValue(ReadSpan(n).ToArray());
                }
                case TyStrTable:
                {
                    int idx = ReadU8();
                    if (idx < 1 || idx > MarshalStrings.Length)
                        throw new InvalidDataException($"Invalid string table index {idx}");
                    return BlueValue.BytesValue(StrictUtf8.GetBytes(MarshalStrings[idx - 1]));
                }
                case TyStr:
                case TyBuffer:
                {
                    byte[] bytes = ReadBuff();
                    BlueValue v = BlueValue.BytesValue(bytes);
                    return shared ? MarkAndStore(v) : v;
                }
                case TyUnicode0: return BlueValue.StrValue("");
                case TyUnicode1:
                {
                    byte[] b = ReadSpan(2).ToArray();
                    return BlueValue.StrValue(StrictUtf16.GetString(b));
                }
                case TyUnicode:
                {
                    int len = ReadInteger();
                    if (len < 0) throw new InvalidDataException("Negative unicode length");
                    long byteLen = (long)len * 2;
                    if (byteLen > int.MaxValue) throw new InvalidDataException("Unicode length overflow");
                    byte[] bytes = ReadSpan((int)byteLen).ToArray();
                    return BlueValue.StrValue(StrictUtf16.GetString(bytes));
                }
                case TyUtf8:
                {
                    int len = ReadInteger();
                    if (len < 0) throw new InvalidDataException("Negative utf8 length");
                    byte[] bytes = ReadSpan(len).ToArray();
                    return BlueValue.StrValue(StrictUtf8.GetString(bytes));
                }
                case TyGlobal:
                {
                    byte[] nameBytes = ReadBuff();
                    BlueValue v = BlueValue.GlobalValue(StrictUtf8.GetString(nameBytes));
                    return shared ? MarkAndStore(v) : v;
                }
                case TyTuple0: return BlueValue.TupleValue(new List<BlueValue>());
                case TyTuple1:
                {
                    int? ix = shared ? AllocSharedSlot() : null;
                    BlueValue item = ReadObject();
                    BlueValue v = BlueValue.TupleValue(new List<BlueValue> { item });
                    if (ix is int slot) UpdateShared(slot, v);
                    return v;
                }
                case TyTuple2:
                {
                    int? ix = shared ? AllocSharedSlot() : null;
                    BlueValue a = ReadObject();
                    BlueValue b = ReadObject();
                    BlueValue v = BlueValue.TupleValue(new List<BlueValue> { a, b });
                    if (ix is int slot) UpdateShared(slot, v);
                    return v;
                }
                case TyTuple:
                {
                    int len = ReadInteger();
                    if (len < 0) throw new InvalidDataException("Negative tuple length");
                    CheckSpace(len);
                    int? ix = shared ? AllocSharedSlot() : null;
                    var items = new List<BlueValue>(Math.Min(len, 1024));
                    for (int i = 0; i < len; i++) items.Add(ReadObject());
                    BlueValue v = BlueValue.TupleValue(items);
                    if (ix is int slot) UpdateShared(slot, v);
                    return v;
                }
                case TyList0: return BlueValue.ListValue(new List<BlueValue>());
                case TyList1:
                {
                    int? ix = shared ? AllocSharedSlot() : null;
                    BlueValue item = ReadObject();
                    BlueValue v = BlueValue.ListValue(new List<BlueValue> { item });
                    if (ix is int slot) UpdateShared(slot, v);
                    return v;
                }
                case TyList:
                {
                    int len = ReadInteger();
                    if (len < 0) throw new InvalidDataException("Negative list length");
                    CheckSpace(len);
                    int? ix = shared ? AllocSharedSlot() : null;
                    var items = new List<BlueValue>(Math.Min(len, 1024));
                    for (int i = 0; i < len; i++) items.Add(ReadObject());
                    BlueValue v = BlueValue.ListValue(items);
                    if (ix is int slot) UpdateShared(slot, v);
                    return v;
                }
                case TyDict:
                {
                    int len = ReadInteger();
                    if (len < 0) throw new InvalidDataException("Negative dict length");
                    if ((long)len * 2 > Remaining) throw new InvalidDataException("Unexpected end of marshal data");
                    int? ix = shared ? AllocSharedSlot() : null;
                    var pairs = new List<(BlueValue Key, BlueValue Value)>(Math.Min(len, 1024));
                    for (int i = 0; i < len; i++)
                    {
                        BlueValue val = ReadObject();
                        BlueValue key = ReadObject();
                        pairs.Add((key, val));
                    }
                    BlueValue v = BlueValue.DictValue(pairs);
                    if (ix is int slot) UpdateShared(slot, v);
                    return v;
                }
                case TyInstance:
                {
                    int? ix = shared ? AllocSharedSlot() : null;
                    BlueValue guid = ReadObject();
                    string className = AsStringLike(guid);
                    BlueValue data = ReadObject();
                    BlueValue v = BlueValue.InstanceValue(className, data);
                    if (ix is int slot) UpdateShared(slot, v);
                    return v;
                }
                case TyReduce:
                case TyNewObj:
                {
                    bool newObj = ty == TyNewObj;
                    int? ix = shared ? AllocSharedSlot() : null;
                    BlueValue rv = ReadObject();
                    if (rv.Kind != BlueKind.Tuple) throw new InvalidDataException("Reduce payload is not a tuple");
                    List<BlueValue> items = rv.Items;
                    BlueValue callable;
                    BlueValue args;
                    BlueValue? state;
                    if (newObj)
                    {
                        if (items.Count == 0) throw new InvalidDataException("Empty newobj tuple");
                        callable = BlueValue.None();
                        args = items[0];
                        state = items.Count > 1 ? items[1] : null;
                    }
                    else
                    {
                        if (items.Count < 2) throw new InvalidDataException("Reduce tuple too short");
                        callable = items[0];
                        args = items[1];
                        state = items.Count > 2 ? items[2] : null;
                    }
                    List<BlueValue> listItems = ReadListIter();
                    var dictItems = ReadDictIter();
                    BlueValue v = new()
                    {
                        Kind = BlueKind.Reduce,
                        NewObj = newObj,
                        Callable = callable,
                        Args = args,
                        State = state,
                        ListItems = listItems,
                        DictItems = dictItems
                    };
                    if (ix is int slot) UpdateShared(slot, v);
                    return v;
                }
                case TyCallback:
                {
                    BlueValue data = ReadObject();
                    return BlueValue.CallbackValue(data);
                }
                case TyReference:
                {
                    int id = ReadInteger();
                    return ResolveReference(id);
                }
                case TyCrcCheck:
                {
                    int crc = ReadI32();
                    _gotCrc = true;
                    _crcVal = crc;
                    _crcPos = _pos;
                    if (_version == 0) VerifyCrc(_buf.Length);
                    return ReadObject();
                }
                case TyDbRow:
                case TyWStream:
                case TyPickler:
                case 26: // TY_PICKLE
                case 12: // TY_COMPLEX
                    throw new InvalidDataException($"Unsupported marshal type tag {ty}");
                default:
                    throw new InvalidDataException($"Unknown marshal type tag {ty}");
            }
        }

        private static string AsStringLike(BlueValue value)
        {
            if (value.Kind == BlueKind.Bytes) return Encoding.UTF8.GetString(value.Bytes);
            if (value.Kind == BlueKind.Str) return value.Str;
            throw new InvalidDataException("Instance guid is not a string");
        }

        private List<BlueValue> ReadListIter()
        {
            var items = new List<BlueValue>();
            while (true)
            {
                byte t = PeekRawType();
                if ((t & TyTypeMask) == TyMark)
                {
                    ReadRawType();
                    return items;
                }
                items.Add(ReadObject());
            }
        }

        private List<(BlueValue Key, BlueValue Value)> ReadDictIter()
        {
            var items = new List<(BlueValue Key, BlueValue Value)>();
            while (true)
            {
                byte t = PeekRawType();
                if ((t & TyTypeMask) == TyMark)
                {
                    ReadRawType();
                    return items;
                }
                BlueValue key = ReadObject();
                BlueValue value = ReadObject();
                items.Add((key, value));
            }
        }
    }

    private sealed class Writer
    {
        private readonly List<byte> _buf = new();
        private int _recursion;

        public int Length => _buf.Count;
        public byte[] ToArray() => _buf.ToArray();
        public ReadOnlySpan<byte> Slice(int start, int length) => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_buf).Slice(start, length);

        public void WriteRawType(byte t) => _buf.Add(t);
        public void WriteU8(byte v) => _buf.Add(v);

        private void WriteI16(short v)
        {
            _buf.Add((byte)v);
            _buf.Add((byte)(v >> 8));
        }

        public void WriteI32(int v)
        {
            _buf.Add((byte)v);
            _buf.Add((byte)(v >> 8));
            _buf.Add((byte)(v >> 16));
            _buf.Add((byte)(v >> 24));
        }

        public void PatchI32(int pos, int v)
        {
            _buf[pos] = (byte)v;
            _buf[pos + 1] = (byte)(v >> 8);
            _buf[pos + 2] = (byte)(v >> 16);
            _buf[pos + 3] = (byte)(v >> 24);
        }

        private void WriteI64(long v)
        {
            for (int i = 0; i < 8; i++) _buf.Add((byte)(v >> (8 * i)));
        }

        private void WriteBytesRaw(ReadOnlySpan<byte> data)
        {
            foreach (byte b in data) _buf.Add(b);
        }

        private void WriteInteger(int v)
        {
            if (v >= 0 && v < byte.MaxValue)
            {
                _buf.Add((byte)v);
            }
            else
            {
                _buf.Add(byte.MaxValue);
                WriteI32(v);
            }
        }

        private void WriteBuff(ReadOnlySpan<byte> data)
        {
            WriteInteger(data.Length);
            WriteBytesRaw(data);
        }

        public void WriteValue(BlueValue value)
        {
            _recursion++;
            if (_recursion > RecursionLimit) throw new InvalidDataException("Marshal recursion limit exceeded");
            try { WriteValueInner(value); }
            finally { _recursion--; }
        }

        private void WriteValueInner(BlueValue value)
        {
            switch (value.Kind)
            {
                case BlueKind.None: WriteRawType(TyNone); break;
                case BlueKind.Bool: WriteRawType(value.Bool ? TyTrue : TyFalse); break;
                case BlueKind.Int: WriteInt(value.Int); break;
                case BlueKind.Long: WriteLong(value.Long); break;
                case BlueKind.Float: WriteFloat(value.Float); break;
                case BlueKind.Bytes: WriteBytesValue(value.Bytes); break;
                case BlueKind.Str: WriteStr(value.Str); break;
                case BlueKind.Global:
                {
                    WriteRawType(TyGlobal);
                    WriteBuff(StrictUtf8.GetBytes(value.Name));
                    break;
                }
                case BlueKind.Tuple: WriteTuple(value.Items); break;
                case BlueKind.List: WriteList(value.Items); break;
                case BlueKind.Dict: WriteDict(value.Pairs); break;
                case BlueKind.Instance:
                {
                    WriteRawType(TyInstance);
                    WriteBytesValue(StrictUtf8.GetBytes(value.Name));
                    WriteValue(value.State!);
                    break;
                }
                case BlueKind.Reduce: WriteReduce(value); break;
                case BlueKind.Callback:
                {
                    WriteRawType(TyCallback);
                    WriteValue(value.State!);
                    break;
                }
                default:
                    throw new InvalidDataException("Unknown blue.Marshal value kind");
            }
        }

        private void WriteInt(long i)
        {
            if (i == -1) { WriteRawType(TyIntN1); return; }
            if (i == 0) { WriteRawType(TyInt0); return; }
            if (i == 1) { WriteRawType(TyInt1); return; }
            if (i >= sbyte.MinValue && i <= sbyte.MaxValue)
            {
                WriteRawType(TyInt8);
                WriteU8(unchecked((byte)(sbyte)i));
            }
            else if (i >= short.MinValue && i <= short.MaxValue)
            {
                WriteRawType(TyInt16);
                WriteI16((short)i);
            }
            else if (i >= int.MinValue && i <= int.MaxValue)
            {
                WriteRawType(TyInt32);
                WriteI32((int)i);
            }
            else
            {
                WriteRawType(TyInt64);
                WriteI64(i);
            }
        }

        private void WriteLong(BigInteger n)
        {
            WriteRawType(TyLong);
            if (n.IsZero) WriteBuff(ReadOnlySpan<byte>.Empty);
            else WriteBuff(n.ToByteArray(isUnsigned: false, isBigEndian: false));
        }

        private void WriteFloat(double f)
        {
            if (f == 0.0)
            {
                WriteRawType(TyFloat0);
            }
            else
            {
                WriteRawType(TyFloat);
                WriteI64(BitConverter.DoubleToInt64Bits(f));
            }
        }

        private void WriteBytesValue(ReadOnlySpan<byte> b)
        {
            if (b.Length == 0)
            {
                WriteRawType(TyStrEmpty);
            }
            else if (b.Length == 1)
            {
                WriteRawType(TyStrChar);
                WriteU8(b[0]);
            }
            else
            {
                WriteRawType(TyBuffer);
                WriteBuff(b);
            }
        }

        private void WriteStr(string s)
        {
            if (s.Length == 0)
            {
                WriteRawType(TyUnicode0);
                return;
            }
            WriteRawType(TyUtf8);
            byte[] bytes = StrictUtf8.GetBytes(s);
            WriteInteger(bytes.Length);
            WriteBytesRaw(bytes);
        }

        private void WriteTuple(List<BlueValue> items)
        {
            switch (items.Count)
            {
                case 0: WriteRawType(TyTuple0); break;
                case 1:
                    WriteRawType(TyTuple1);
                    WriteValue(items[0]);
                    break;
                case 2:
                    WriteRawType(TyTuple2);
                    WriteValue(items[0]);
                    WriteValue(items[1]);
                    break;
                default:
                    WriteRawType(TyTuple);
                    WriteInteger(items.Count);
                    foreach (BlueValue item in items) WriteValue(item);
                    break;
            }
        }

        private void WriteList(List<BlueValue> items)
        {
            switch (items.Count)
            {
                case 0: WriteRawType(TyList0); break;
                case 1:
                    WriteRawType(TyList1);
                    WriteValue(items[0]);
                    break;
                default:
                    WriteRawType(TyList);
                    WriteInteger(items.Count);
                    foreach (BlueValue item in items) WriteValue(item);
                    break;
            }
        }

        private void WriteDict(List<(BlueValue Key, BlueValue Value)> pairs)
        {
            WriteRawType(TyDict);
            WriteInteger(pairs.Count);
            foreach (var (key, value) in pairs)
            {
                WriteValue(value);              // NB: value before key, matching Marshal.cpp
                WriteValue(key);
            }
        }

        private void WriteReduce(BlueValue value)
        {
            WriteRawType(value.NewObj ? TyNewObj : TyReduce);
            var dataItems = new List<BlueValue>();
            if (value.NewObj)
            {
                dataItems.Add(value.Args!);
                if (value.State is not null) dataItems.Add(value.State);
            }
            else
            {
                dataItems.Add(value.Callable!);
                dataItems.Add(value.Args!);
                if (value.State is not null) dataItems.Add(value.State);
            }
            WriteValue(BlueValue.TupleValue(dataItems));
            foreach (BlueValue item in value.ListItems) WriteValue(item);
            WriteRawType(TyMark);
            foreach (var (key, itemValue) in value.DictItems)
            {
                WriteValue(key);
                WriteValue(itemValue);
            }
            WriteRawType(TyMark);
        }
    }
}
