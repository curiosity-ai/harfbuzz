// Port of hb-subset-serialize.h / hb-subset-serialize.cc: repacks a caller-built object graph.
using System.Runtime.InteropServices;

namespace HarfBuzz.Subset;

/// <summary><c>hb_subset_serialize_link_t</c>: an offset field of <paramref name="Width"/> bytes at
/// <paramref name="Position"/> in its object, pointing at object <paramref name="ObjIdx"/>.</summary>
/// <remarks>Object indices count from 1 (index 0 is the nil object), as in HarfBuzz.</remarks>
public readonly record struct SubsetSerializeLink(uint Width, uint Position, uint ObjIdx);

/// <summary><c>hb_subset_serialize_object_t</c>: one object of the graph to serialize.</summary>
public sealed class SubsetSerializeObject
{
    /// <summary>The object's bytes. Table specific optimizations may rewrite them in place, as HarfBuzz does.</summary>
    public Memory<byte> Data { get; init; }

    /// <summary>The object's offset fields.</summary>
    public IReadOnlyList<SubsetSerializeLink> RealLinks { get; init; } = [];

    /// <summary>Objects that must be packed after this one (only <see cref="SubsetSerializeLink.ObjIdx"/> is used).</summary>
    public IReadOnlyList<SubsetSerializeLink> VirtualLinks { get; init; } = [];
}

public static class SubsetSerialize
{
    /// <summary>
    /// <c>hb_subset_serialize_or_fail</c>: repacks the object graph (the last object is the root) to eliminate
    /// offset overflows and serializes it, or returns <see langword="null"/>. Table specific optimizations
    /// (extension promotion and subtable splitting in GSUB/GPOS) follow <paramref name="tableTag"/>;
    /// a zero tag (<c>HB_TAG_NONE</c>) disables them.
    /// </summary>
    public static byte[]? SerializeOrFail(Tag tableTag, IReadOnlyList<SubsetSerializeObject> objects)
    {
        ArgumentNullException.ThrowIfNull(objects);
        return Repacker.ResolveOverflows(() => Repacker.Graph.Create(objects.Count + 1, i => i == 0 ? null : ToVertex(objects[i - 1])),
            tableTag.Value, 20, true);
    }

    private static Repacker.Vertex ToVertex(SubsetSerializeObject o)
    {
        // Share the caller's buffer when the object is a prefix of it (HarfBuzz works on the caller's memory).
        Memory<byte> data = o.Data;
        byte[] bytes = MemoryMarshal.TryGetArray<byte>(data, out ArraySegment<byte> seg) && seg.Offset == 0 && seg.Array is not null
            ? seg.Array
            : data.ToArray();
        Repacker.Vertex v = new() { Data = bytes, Size = data.Length };
        foreach (SubsetSerializeLink l in o.RealLinks) v.RealLinks.Add(ToLink(l));
        foreach (SubsetSerializeLink l in o.VirtualLinks) v.VirtualLinks.Add(new SerializeLink { ObjIdx = (int)l.ObjIdx });
        return v;
    }

    private static SerializeLink ToLink(SubsetSerializeLink l) => new()
    {
        Width = l.Width > byte.MaxValue ? byte.MaxValue : (byte)l.Width,
        Position = l.Position > int.MaxValue ? -1 : (int)l.Position,
        ObjIdx = l.ObjIdx > int.MaxValue ? -1 : (int)l.ObjIdx,
    };
}
