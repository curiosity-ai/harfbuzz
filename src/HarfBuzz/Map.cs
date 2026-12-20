// Port of hb-map.h / hb-map.cc (hb_map_t: uint32 → uint32 hash map).
using System.Collections;

namespace HarfBuzz;

/// <summary>
/// A map from 32-bit integers to 32-bit integers (<c>hb_map_t</c>). <see cref="Invalid"/> is the value
/// <see cref="Get"/> returns for a missing key. Not thread-safe for writes.
/// </summary>
public sealed class Map : IEnumerable<KeyValuePair<uint, uint>>, IEquatable<Map>
{
    /// <summary><c>HB_MAP_VALUE_INVALID</c>.</summary>
    public const uint Invalid = uint.MaxValue;

    private readonly Dictionary<uint, uint> _items = [];

    public Map() { }

    /// <summary><c>hb_map_copy</c>.</summary>
    public Map Copy()
    {
        var m = new Map();
        m.Update(this);
        return m;
    }

    /// <summary><c>hb_map_clear</c>.</summary>
    public void Clear() => _items.Clear();

    /// <summary><c>hb_map_is_empty</c>.</summary>
    public bool IsEmpty => _items.Count == 0;

    /// <summary><c>hb_map_get_population</c>.</summary>
    public int Population => _items.Count;

    /// <summary><c>hb_map_set</c>.</summary>
    public void Set(uint key, uint value) => _items[key] = value;

    /// <summary>The value of <paramref name="key"/>, or <see cref="Invalid"/> (<c>hb_map_get</c>).</summary>
    public uint Get(uint key) => _items.TryGetValue(key, out uint v) ? v : Invalid;

    /// <summary>The value of <paramref name="key"/> when present.</summary>
    public bool TryGetValue(uint key, out uint value) => _items.TryGetValue(key, out value);

    /// <summary><c>hb_map_has</c>.</summary>
    public bool Has(uint key) => _items.ContainsKey(key);

    /// <summary><c>hb_map_del</c>.</summary>
    public void Remove(uint key) => _items.Remove(key);

    /// <summary>Sets every entry of <paramref name="other"/> in this map (<c>hb_map_update</c>).</summary>
    public void Update(Map other)
    {
        if (ReferenceEquals(other, this))
        {
            return;
        }
        foreach (KeyValuePair<uint, uint> kv in other._items)
        {
            _items[kv.Key] = kv.Value;
        }
    }

    /// <summary><c>hb_map_is_equal</c>.</summary>
    public bool IsEqual(Map other)
    {
        if (other._items.Count != _items.Count)
        {
            return false;
        }
        foreach (KeyValuePair<uint, uint> kv in _items)
        {
            if (!other._items.TryGetValue(kv.Key, out uint v) || v != kv.Value)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>An order-independent hash of the entries (<c>hb_map_hash</c>).</summary>
    public uint Hash()
    {
        uint h = 0;
        foreach (KeyValuePair<uint, uint> kv in _items)
        {
            h ^= (kv.Key * 31u) + (kv.Value * 2654435761u);
        }
        return h;
    }

    /// <summary>
    /// Iterates the entries (<c>hb_map_next</c>): start with <paramref name="index"/> -1; returns false
    /// after the last entry. Modifying the map invalidates the iteration.
    /// </summary>
    public bool Next(ref int index, out uint key, out uint value)
    {
        int i = 0;
        foreach (KeyValuePair<uint, uint> kv in _items)
        {
            if (i++ > index)
            {
                index = i - 1;
                key = kv.Key;
                value = kv.Value;
                return true;
            }
        }
        index = -1;
        key = value = Invalid;
        return false;
    }

    /// <summary>Adds every key to <paramref name="keys"/> (<c>hb_map_keys</c>).</summary>
    public void Keys(Set keys)
    {
        foreach (uint k in _items.Keys)
        {
            keys.Add(k);
        }
    }

    /// <summary>Adds every value to <paramref name="values"/> (<c>hb_map_values</c>).</summary>
    public void Values(Set values)
    {
        foreach (uint v in _items.Values)
        {
            values.Add(v);
        }
    }

    public bool Equals(Map? other) => other is not null && IsEqual(other);

    public override bool Equals(object? obj) => obj is Map m && IsEqual(m);

    public override int GetHashCode() => (int)Hash();

    public IEnumerator<KeyValuePair<uint, uint>> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
