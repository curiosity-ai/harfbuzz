// Port of hb-serialize.hh (hb_serialize_context_t): the object graph serializer with links,
// deduplication and packing that every table's subset() writes through.
using System.Buffers.Binary;

namespace HarfBuzz.Subset;

[Flags]
internal enum SerializeError : uint
{
    None = 0,
    Other = 1,
    OffsetOverflow = 2,
    OutOfRoom = 4,
    IntOverflow = 8,
    ArrayOverflow = 16,
}

internal enum Whence : byte
{
    Head = 0,
    Tail = 1,
    Absolute = 2,
}

/// <summary><c>object_t::link_t</c>.</summary>
internal struct SerializeLink
{
    public byte Width;
    public bool IsSigned;
    public Whence Whence;
    public int Bias;
    public int Position;
    public int ObjIdx;
}

/// <summary><c>hb_serialize_context_t::object_t</c>. Head/Tail are positions in the serializer buffer.</summary>
internal sealed class SerializeObject
{
    public int Head;
    public int Tail;
    public List<SerializeLink> RealLinks = [];
    public List<SerializeLink> VirtualLinks = [];
    public SerializeObject? Next;
    public int HashV;

    public void AddVirtualLink(int objidx)
    {
        if (objidx == 0) return;
        VirtualLinks.Add(new SerializeLink { ObjIdx = objidx });
    }
}

/// <summary><c>hb_serialize_context_t</c>.</summary>
internal sealed class Serializer
{
    public byte[] Buf;
    public int Start, HeadPos, TailPos, End;
    private int _zerocopy = -1;
    public SerializeError Errors;

    private SerializeObject? _current;
    private readonly List<SerializeObject?> _packed = [];
    private readonly Dictionary<SerializeObject, int> _packedMap;

    public Serializer(byte[] buf, int size)
    {
        Buf = buf;
        Start = 0;
        End = size;
        _packedMap = new Dictionary<SerializeObject, int>(new ObjectComparer(this));
        Reset();
    }

    public void Reset(byte[] buf, int size)
    {
        Buf = buf;
        Start = 0;
        End = size;
        Reset();
        _current = null;
    }

    public void Reset()
    {
        Errors = SerializeError.None;
        HeadPos = Start;
        TailPos = End;
        _zerocopy = -1;
        _packed.Clear();
        _packedMap.Clear();
        _current = null;
        _packed.Add(null);
    }

    public int Head => HeadPos;

    public bool InError => Errors != SerializeError.None;
    public bool Successful => Errors == SerializeError.None;
    public bool RanOutOfRoom => (Errors & SerializeError.OutOfRoom) != 0;
    public bool OffsetOverflow => (Errors & SerializeError.OffsetOverflow) != 0;
    public bool OnlyOffsetOverflow => Errors == SerializeError.OffsetOverflow;
    public bool OnlyOverflow => Errors is SerializeError.OffsetOverflow or SerializeError.IntOverflow or SerializeError.ArrayOverflow;

    public IReadOnlyList<SerializeObject?> ObjectGraph => _packed;

    public bool Err(SerializeError e)
    {
        Errors |= e;
        return Errors == SerializeError.None;
    }

    public bool CheckSuccess(bool success, SerializeError e = SerializeError.Other) => Successful && (success || Err(e));

    public bool CheckEqual(long v1, long v2, SerializeError e)
    {
        if (v1 != v2) return Err(e);
        return true;
    }

    // ---- object stack ----

    public int StartSerialize()
    {
        return Push();
    }

    public void EndSerialize()
    {
        if (_current is null) return;
        if (InError)
        {
            if (OffsetOverflow) Err(SerializeError.Other);
            return;
        }
        if (_packed.Count <= 1) return;
        PopPack(false);
        ResolveLinks();
    }

    public int Push()
    {
        if (InError && !OnlyOverflow) return HeadPos;
        SerializeObject obj = new() { Head = HeadPos, Tail = TailPos, Next = _current };
        _current = obj;
        return HeadPos;
    }

    public void PopDiscard()
    {
        SerializeObject? obj = _current;
        if (obj is null) return;
        if (InError && !OnlyOverflow) return;
        _current = obj.Next;
        Revert(_zerocopy >= 0 ? _zerocopy : obj.Head, obj.Tail);
        _zerocopy = -1;
    }

    public int PopPack(bool share = true)
    {
        SerializeObject? obj = _current;
        if (obj is null) return 0;
        if (InError && !OnlyOverflow) return 0;

        _current = obj.Next;
        obj.Tail = HeadPos;
        obj.Next = null;
        int len = obj.Tail - obj.Head;
        HeadPos = _zerocopy >= 0 ? _zerocopy : obj.Head;
        bool wasZerocopy = _zerocopy >= 0;
        _zerocopy = -1;

        if (len == 0)
        {
            return 0;
        }

        int objidx;
        if (share)
        {
            obj.HashV = ComputeHash(obj);
            if (_packedMap.TryGetValue(obj, out objidx))
            {
                SerializeObject to = _packed[objidx]!;
                to.VirtualLinks.AddRange(obj.VirtualLinks);
                return objidx;
            }
        }

        TailPos -= len;
        if (!wasZerocopy)
        {
            System.Buffer.BlockCopy(Buf, obj.Head, Buf, TailPos, len);
        }
        obj.Head = TailPos;
        obj.Tail = TailPos + len;

        _packed.Add(obj);
        objidx = _packed.Count - 1;
        if (share)
        {
            _packedMap.TryAdd(obj, objidx);
        }
        return objidx;
    }

    public readonly record struct Snapshot(int Head, int Tail, SerializeObject? Current, int NumRealLinks, int NumVirtualLinks, SerializeError Errors);

    public Snapshot TakeSnapshot() => new(HeadPos, TailPos, _current, _current?.RealLinks.Count ?? 0, _current?.VirtualLinks.Count ?? 0, Errors);

    public void Revert(Snapshot snap)
    {
        if (InError && !OnlyOverflow) return;
        if (_current is not null)
        {
            Shrink(_current.RealLinks, snap.NumRealLinks);
            Shrink(_current.VirtualLinks, snap.NumVirtualLinks);
        }
        Errors = snap.Errors;
        Revert(snap.Head, snap.Tail);
    }

    private static void Shrink(List<SerializeLink> list, int n)
    {
        if (list.Count > n) list.RemoveRange(n, list.Count - n);
    }

    public void Revert(int snapHead, int snapTail)
    {
        if (InError) return;
        HeadPos = snapHead;
        TailPos = snapTail;
        DiscardStaleObjects();
    }

    private void DiscardStaleObjects()
    {
        if (InError) return;
        while (_packed.Count > 1 && _packed[^1]!.Head < TailPos)
        {
            SerializeObject obj = _packed[^1]!;
            if (_packedMap.TryGetValue(obj, out int idx) && idx == _packed.Count - 1)
            {
                _packedMap.Remove(obj);
            }
            _packed.RemoveAt(_packed.Count - 1);
        }
    }

    public void AddVirtualLink(int objidx)
    {
        if (InError) return;
        if (objidx == 0) return;
        _current!.AddVirtualLink(objidx);
    }

    public int LastAddedChildIndex()
    {
        if (InError) return -1;
        if (_current!.RealLinks.Count == 0) return -1;
        return _current.RealLinks[^1].ObjIdx;
    }

    public void RepackLast(int objidx)
    {
        if (InError) return;
        if (objidx == 0) return;
        foreach (SerializeLink l in _current!.RealLinks)
        {
            if (l.ObjIdx == objidx) continue;
            _packed[l.ObjIdx]!.AddVirtualLink(objidx);
        }
    }

    /// <summary><c>add_link</c>: an offset field of <paramref name="width"/> bytes at <paramref name="ofsPos"/>.</summary>
    public void AddLink(int ofsPos, int width, int objidx, Whence whence = Whence.Head, int bias = 0, bool isSigned = false)
    {
        if (InError) return;
        if (objidx == 0) return;
        SerializeObject cur = _current!;
        if (width == 0)
        {
            cur.RealLinks.Add(new SerializeLink { Width = 0, ObjIdx = objidx });
            return;
        }
        cur.RealLinks.Add(new SerializeLink
        {
            Width = (byte)width,
            IsSigned = isSigned,
            Whence = whence,
            Position = ofsPos - cur.Head,
            Bias = bias,
            ObjIdx = objidx,
        });
    }

    public void AddLink16(int ofsPos, int objidx, Whence whence = Whence.Head, int bias = 0) => AddLink(ofsPos, 2, objidx, whence, bias);
    public void AddLink24(int ofsPos, int objidx, Whence whence = Whence.Head, int bias = 0) => AddLink(ofsPos, 3, objidx, whence, bias);
    public void AddLink32(int ofsPos, int objidx, Whence whence = Whence.Head, int bias = 0) => AddLink(ofsPos, 4, objidx, whence, bias);

    public int ToBias(int basePos)
    {
        if (InError) return 0;
        if (basePos < 0) return 0;
        return basePos - _current!.Head;
    }

    /// <summary>The start position of the object under construction.</summary>
    public int CurrentHead => _current?.Head ?? HeadPos;

    private void ResolveLinks()
    {
        if (InError) return;
        for (int pi = 1; pi < _packed.Count; pi++)
        {
            SerializeObject parent = _packed[pi]!;
            foreach (SerializeLink link in parent.RealLinks)
            {
                SerializeObject? child = link.ObjIdx < _packed.Count ? _packed[link.ObjIdx] : null;
                if (child is null) { Err(SerializeError.Other); return; }
                long offset = link.Whence switch
                {
                    Whence.Head => child.Head - parent.Head,
                    Whence.Tail => child.Head - parent.Tail,
                    Whence.Absolute => (HeadPos - Start) + (child.Head - TailPos),
                    _ => 0,
                };
                offset -= link.Bias;
                int pos = parent.Head + link.Position;
                if (link.Width == 0) continue;
                if (link.IsSigned)
                {
                    if (link.Width == 4) { PutI32(pos, (int)offset); CheckEqual((int)offset, offset, SerializeError.OffsetOverflow); }
                    else { PutI16(pos, (short)offset); CheckEqual((short)offset, offset, SerializeError.OffsetOverflow); }
                }
                else
                {
                    if (link.Width == 4) { PutU32(pos, (uint)offset); CheckEqual((uint)offset, offset, SerializeError.OffsetOverflow); }
                    else if (link.Width == 3) { PutU24(pos, (uint)offset); CheckEqual((uint)offset & 0xFFFFFF, offset, SerializeError.OffsetOverflow); }
                    else { PutU16(pos, (ushort)offset); CheckEqual((ushort)offset, offset, SerializeError.OffsetOverflow); }
                }
            }
        }
    }

    /// <summary>The length of the object under construction.</summary>
    public int Length => _current is null ? 0 : HeadPos - _current.Head;

    public void Align(int alignment)
    {
        int l = Length % alignment;
        if (l != 0) AllocateSize(alignment - l);
    }

    public bool StartZerocopy(int size)
    {
        if (InError) return false;
        if (size < 0 || TailPos - HeadPos < size)
        {
            Err(SerializeError.OutOfRoom);
            return false;
        }
        _zerocopy = HeadPos;
        _current!.Head = _current.Tail = HeadPos = TailPos - size;
        return true;
    }

    /// <summary><c>allocate_size</c>: the position of <paramref name="size"/> new bytes, or -1 on error.</summary>
    public int AllocateSize(long size, bool clear = true)
    {
        if (InError) return -1;
        if (size > int.MaxValue || size < 0 || TailPos - HeadPos < size)
        {
            Err(SerializeError.OutOfRoom);
            return -1;
        }
        int ret = HeadPos;
        if (clear) Buf.AsSpan(ret, (int)size).Clear();
        HeadPos += (int)size;
        return ret;
    }

    public int Embed(ReadOnlySpan<byte> data)
    {
        int ret = AllocateSize(data.Length, false);
        if (ret < 0) return -1;
        data.CopyTo(Buf.AsSpan(ret));
        return ret;
    }

    /// <summary><c>extend_size</c>: makes the object at <paramref name="pos"/> <paramref name="size"/> bytes long.</summary>
    public bool ExtendSize(int pos, long size, bool clear = true)
    {
        if (InError) return false;
        if (size >= int.MaxValue) { Err(SerializeError.Other); return false; }
        long need = pos + size - HeadPos;
        if (need < 0) return true;
        return AllocateSize(need, clear) >= 0;
    }

    // ---- writes ----

    public Span<byte> Span(int pos, int len) => Buf.AsSpan(pos, len);
    public void PutU8(int pos, uint v) => Buf[pos] = (byte)v;
    public void PutU16(int pos, uint v) => BinaryPrimitives.WriteUInt16BigEndian(Buf.AsSpan(pos), (ushort)v);
    public uint GetU8(int pos) => Buf[pos];

    public void PutI16(int pos, int v) => BinaryPrimitives.WriteInt16BigEndian(Buf.AsSpan(pos), (short)v);
    public void PutU24(int pos, uint v)
    {
        Buf[pos] = (byte)(v >> 16);
        Buf[pos + 1] = (byte)(v >> 8);
        Buf[pos + 2] = (byte)v;
    }
    public void PutU32(int pos, uint v) => BinaryPrimitives.WriteUInt32BigEndian(Buf.AsSpan(pos), v);
    public void PutI32(int pos, int v) => BinaryPrimitives.WriteInt32BigEndian(Buf.AsSpan(pos), v);
    public ushort GetU16(int pos) => BinaryPrimitives.ReadUInt16BigEndian(Buf.AsSpan(pos));
    public short GetI16(int pos) => BinaryPrimitives.ReadInt16BigEndian(Buf.AsSpan(pos));
    public uint GetU32(int pos) => BinaryPrimitives.ReadUInt32BigEndian(Buf.AsSpan(pos));
    public uint GetU24(int pos) => ((uint)Buf[pos] << 16) | ((uint)Buf[pos + 1] << 8) | Buf[pos + 2];

    /// <summary>Allocates and writes a u16, returning its position (-1 on error).</summary>
    public int WriteU16(uint v)
    {
        int p = AllocateSize(2, false);
        if (p >= 0) PutU16(p, v);
        return p;
    }

    public int WriteU32(uint v)
    {
        int p = AllocateSize(4, false);
        if (p >= 0) PutU32(p, v);
        return p;
    }

    public int WriteU24(uint v)
    {
        int p = AllocateSize(3, false);
        if (p >= 0) PutU24(p, v);
        return p;
    }

    /// <summary>Writes a <paramref name="width"/>-byte (2, 3 or 4) unsigned value at <paramref name="pos"/>.</summary>
    public void PutW(int pos, int width, uint v)
    {
        switch (width)
        {
            case 4: PutU32(pos, v); break;
            case 3: PutU24(pos, v); break;
            default: PutU16(pos, v); break;
        }
    }

    public uint GetW(int pos, int width) => width switch { 4 => GetU32(pos), 3 => GetU24(pos), _ => GetU16(pos) };

    /// <summary>Allocates and writes a <paramref name="width"/>-byte value (truncated, as C++'s assignment to HBUINTn).</summary>
    public int WriteW(int width, uint v)
    {
        int p = AllocateSize(width, false);
        if (p >= 0) PutW(p, width, v);
        return p;
    }

    /// <summary>check_assign into a <paramref name="width"/>-byte unsigned field.</summary>
    public bool CheckAssignW(int pos, int width, long v, SerializeError e) => width switch
    {
        4 => CheckAssignU32(pos, v, e),
        3 => CheckAssignU24(pos, v, e),
        _ => CheckAssignU16(pos, v, e),
    };

    public int WriteU8(uint v)
    {
        int p = AllocateSize(1, false);
        if (p >= 0) Buf[p] = (byte)v;
        return p;
    }

    /// <summary>check_assign into a u16 field: writes and flags overflow.</summary>
    public bool CheckAssignU16(int pos, long v, SerializeError e)
    {
        PutU16(pos, (uint)v);
        return CheckEqual((ushort)v, v, e);
    }

    public bool CheckAssignI16(int pos, long v, SerializeError e)
    {
        PutI16(pos, (int)v);
        return CheckEqual((short)v, v, e);
    }

    public bool CheckAssignU32(int pos, long v, SerializeError e)
    {
        PutU32(pos, (uint)v);
        return CheckEqual((uint)v, v, e);
    }

    public bool CheckAssignU24(int pos, long v, SerializeError e)
    {
        PutU24(pos, (uint)v);
        return CheckEqual(v & 0xFFFFFF, v, e);
    }

    // ---- output ----

    public byte[] CopyBytes()
    {
        int a = HeadPos - Start, b = End - TailPos;
        byte[] r = new byte[a + b];
        System.Buffer.BlockCopy(Buf, Start, r, 0, a);
        System.Buffer.BlockCopy(Buf, TailPos, r, a, b);
        return r;
    }

    // ---- dedup ----

    private int ComputeHash(SerializeObject obj)
    {
        HashCode h = default;
        h.AddBytes(Buf.AsSpan(obj.Head, Math.Min(128, obj.Tail - obj.Head)));
        foreach (SerializeLink l in obj.RealLinks)
        {
            h.Add(l.Position);
            h.Add(l.ObjIdx);
        }
        return h.ToHashCode();
    }

    private sealed class ObjectComparer(Serializer s) : IEqualityComparer<SerializeObject>
    {
        public bool Equals(SerializeObject? a, SerializeObject? b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a is null || b is null) return false;
            if (a.Tail - a.Head != b.Tail - b.Head || a.RealLinks.Count != b.RealLinks.Count) return false;
            if (!s.Buf.AsSpan(a.Head, a.Tail - a.Head).SequenceEqual(s.Buf.AsSpan(b.Head, b.Tail - b.Head))) return false;
            for (int i = 0; i < a.RealLinks.Count; i++)
            {
                SerializeLink x = a.RealLinks[i], y = b.RealLinks[i];
                if (x.Width != y.Width || x.IsSigned != y.IsSigned || x.Whence != y.Whence || x.Bias != y.Bias || x.Position != y.Position || x.ObjIdx != y.ObjIdx) return false;
            }
            return true;
        }

        public int GetHashCode(SerializeObject obj) => obj.HashV;
    }
}
