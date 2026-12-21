// Port of the subset() methods of hb-ot-head-table.hh, hb-ot-maxp-table.hh, hb-ot-hmtx-table.hh
// (with hhea/vhea), hb-ot-os2-table.hh, hb-ot-post-table.hh / hb-ot-post-table-v2subset.hh,
// OT/name/name.hh and hb-ot-hdmx-table.hh.
using HarfBuzz.OT;
using HarfBuzz.OT.Var;

namespace HarfBuzz.Subset.Tables;

internal static class BasicTables
{
    // ---- head ----

    public static bool HeadSubset(SubsetContext c)
    {
        ReadOnlySpan<byte> src = c.Plan.Source.Head;
        if (src.Length < 54) return false;
        Serializer s = c.Serializer;
        int p = s.Embed(src[..54]);
        if (p < 0) return false;
        if (c.Plan.HasNormalizedCoords)
        {
            HeadMaxpInfo i = c.Plan.HeadMaxpInfo;
            if (!s.CheckAssignI16(p + 36, i.XMin, SerializeError.IntOverflow)) return false;
            if (!s.CheckAssignI16(p + 40, i.XMax, SerializeError.IntOverflow)) return false;
            if (!s.CheckAssignI16(p + 38, i.YMin, SerializeError.IntOverflow)) return false;
            if (!s.CheckAssignI16(p + 42, i.YMax, SerializeError.IntOverflow)) return false;
        }
        return true;
    }

    // ---- maxp ----

    public static bool MaxpSanitize(ReadOnlySpan<byte> t, int glyphBytes)
    {
        int min = 4 + glyphBytes;
        if (t.Length < min) return false;
        uint version = R.U32(t, 0);
        if (version >> 16 == 1) return t.Length >= min + 26;
        return version == 0x00005000;
    }

    public static bool MaxpSubset(SubsetContext c)
    {
        bool big = c.TableTag == OtTags.T("MAXP");
        int glyphBytes = big ? 3 : 2;
        ReadOnlySpan<byte> src = c.Source.Span;
        if (!MaxpSanitize(src, glyphBytes)) return false;
        Serializer s = c.Serializer;
        int p = s.Embed(src[..(4 + glyphBytes)]);
        if (p < 0) return false;
        uint num = Math.Min(c.Plan.NumOutputGlyphs, (1u << (8 * glyphBytes)) - 1);
        if (big) s.PutU24(p + 4, num); else s.PutU16(p + 4, num);
        if (R.U16(src, 0) == 1)
        {
            int v1 = s.Embed(src.Slice(4 + glyphBytes, 26));
            if (v1 < 0) return false;
            if ((c.Plan.Flags & SubsetFlags.NoHinting) != 0)
            {
                s.PutU16(v1 + 8, 1); // maxZones
                s.PutU16(v1 + 10, 0); // maxTwilightPoints
                s.PutU16(v1 + 12, 0); // maxStorage
                s.PutU16(v1 + 14, 0); // maxFunctionDefs
                s.PutU16(v1 + 16, 0); // maxInstructionDefs
                s.PutU16(v1 + 18, 0); // maxStackElements
                s.PutU16(v1 + 20, 0); // maxSizeOfInstructions
            }
            if (c.Plan.HasNormalizedCoords)
            {
                HeadMaxpInfo i = c.Plan.HeadMaxpInfo;
                s.PutU16(v1, i.MaxPoints);
                s.PutU16(v1 + 2, i.MaxContours);
                s.PutU16(v1 + 4, i.MaxCompositePoints);
                s.PutU16(v1 + 6, i.MaxCompositeContours);
                s.PutU16(v1 + 22, i.MaxComponentElements);
                s.PutU16(v1 + 24, i.MaxComponentDepth);
            }
        }
        return true;
    }

    // ---- hmtx / vmtx ----

    /// <summary><c>hmtxvmtx::accelerator_t</c> (unscaled, without variations).</summary>
    internal sealed class MtxAccelerator
    {
        private readonly byte[] _table;
        private readonly uint _numLongMetrics, _numBearings, _numAdvances;
        private readonly uint _defaultAdvance;

        public MtxAccelerator(Face face, uint tableTag, uint headerTag, bool horizontal)
        {
            ReadOnlySpan<byte> hea = face.Table(headerTag);
            bool big = IsUpperHea(headerTag);
            uint numLong = HeaSanitize(hea, big) ? big ? R.U32(hea, 34) : R.U16(hea, 34) : 0u;
            _table = face.Table(tableTag).ToArray();
            _defaultAdvance = horizontal ? (uint)face.Upem / 2 : (uint)face.Upem;
            uint len = (uint)_table.Length;
            if ((len & 1) != 0) len--;
            _numLongMetrics = numLong;
            if (_numLongMetrics > len / 4) _numLongMetrics = len / 4;
            len -= _numLongMetrics * 4;
            _numBearings = (uint)face.GlyphCount;
            if (_numBearings < _numLongMetrics) _numBearings = _numLongMetrics;
            if ((_numBearings - _numLongMetrics) * 2 > len) _numBearings = _numLongMetrics + (len / 2);
            len -= (_numBearings - _numLongMetrics) * 2;
            if (_numLongMetrics == 0) _numBearings = _numLongMetrics = 0;
            _numAdvances = _numBearings + (len / 2);
        }

        public int GetLeadingBearing(uint glyph)
        {
            if (glyph < _numLongMetrics) return R.I16(_table, (int)(glyph * 4) + 2);
            if (glyph >= _numBearings) return 0;
            return R.I16(_table, (int)(_numLongMetrics * 4) + (int)((glyph - _numLongMetrics) * 2));
        }

        public uint GetAdvance(uint glyph)
        {
            if (glyph < _numBearings) return R.U16(_table, (int)(Math.Min(glyph, _numLongMetrics - 1) * 4));
            if (_numAdvances == 0) return _defaultAdvance;
            return 0;
        }
    }

    /// <summary><c>_hea::sanitize</c>: HHEA/VHEA (MediumTypes) have a 32-bit numberOfLongMetrics.</summary>
    internal static bool HeaSanitize(ReadOnlySpan<byte> t, bool big = false) => t.Length >= (big ? 38 : 36) && R.U16(t, 0) == 1;

    private static bool IsUpperHea(uint tag) => tag == OtTags.T("HHEA") || tag == OtTags.T("VHEA");

    public static bool HmtxSubset(SubsetContext c) => MtxSubset(c, true);

    public static bool VmtxSubset(SubsetContext c) => MtxSubset(c, false);

    private static bool MtxSubset(SubsetContext c, bool horizontal)
    {
        SubsetPlan plan = c.Plan;
        uint tableTag = c.TableTag;
        bool big = tableTag == OtTags.T("HMTX") || tableTag == OtTags.T("VMTX");
        uint headerTag = horizontal ? (big ? OtTags.T("HHEA") : OtTags.Hhea) : (big ? OtTags.T("VHEA") : OtTags.Vhea);
        MtxAccelerator mtx = new(plan.Source, tableTag, headerTag, horizontal);
        Dictionary<uint, (uint Advance, int Lsb)> mtxMap = horizontal ? plan.HmtxMap : plan.VmtxMap;

        uint longMetricCountMax = big ? 0xFFFFFFFFu : 0xFFFFu;
        uint numLongMetrics = Math.Min(plan.NumOutputGlyphs, longMetricCountMax);
        uint lastAdvance = NewGidAdvance(plan, mtxMap, numLongMetrics - 1, mtx);
        while (numLongMetrics > 1 && lastAdvance == NewGidAdvance(plan, mtxMap, numLongMetrics - 2, mtx))
            numLongMetrics--;

        Serializer s = c.Serializer;
        uint total = plan.NumOutputGlyphs;
        int longPos = s.AllocateSize(numLongMetrics * 4L);
        int shortPos = s.AllocateSize((total - numLongMetrics) * 2L);
        if (longPos < 0 || shortPos < 0) return false;
        shortPos -= (int)numLongMetrics * 2;
        foreach ((uint gid, uint oldGid) in plan.NewToOldGidList)
        {
            (uint adv, int sb) = mtxMap.TryGetValue(gid, out var v) ? v : (mtx.GetAdvance(oldGid), mtx.GetLeadingBearing(oldGid));
            if (gid < numLongMetrics)
            {
                s.PutU16(longPos + (int)(gid * 4), adv);
                s.PutI16(longPos + (int)(gid * 4) + 2, sb);
            }
            else s.PutI16(shortPos + (int)(gid * 2), sb);
        }
        if (s.InError) return false;
        return UpdateHeader(c, headerTag, horizontal, numLongMetrics, mtxMap, horizontal ? plan.BoundsWidthVec : plan.BoundsHeightVec);
    }

    private static uint NewGidAdvance(SubsetPlan plan, Dictionary<uint, (uint Advance, int Lsb)> mtxMap, uint newGid, MtxAccelerator mtx)
    {
        if (mtxMap.Count == 0)
            return plan.OldGidForNewGid(newGid, out uint old) ? mtx.GetAdvance(old) : 0u;
        return mtxMap.TryGetValue(newGid, out var v) ? v.Advance : 0u;
    }

    private static bool UpdateHeader(SubsetContext c, uint headerTag, bool horizontal, uint numLongMetrics,
        Dictionary<uint, (uint Advance, int Lsb)> mtxMap, uint[] boundsVec)
    {
        SubsetPlan plan = c.Plan;
        ReadOnlySpan<byte> src = plan.Source.Table(headerTag);
        bool big = IsUpperHea(headerTag);
        if (!HeaSanitize(src, big)) return false;
        byte[] t = src.ToArray();
        if (big)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(t.AsSpan(34), numLongMetrics);
        }
        else
        {
            PutU16(t, 34, numLongMetrics);
            if ((ushort)numLongMetrics != numLongMetrics) c.Serializer.Err(SerializeError.IntOverflow);
        }

        if (plan.HasNormalizedCoords)
        {
            SubsetMvar mvar = new(plan.Source);
            int[] coords = plan.NormalizedCoords;
            if (horizontal)
            {
                AddMvarVar(t, 18, mvar, "hcrs", coords);
                AddMvarVar(t, 20, mvar, "hcrn", coords);
                AddMvarVar(t, 22, mvar, "hcof", coords);
            }
            else
            {
                AddMvarVar(t, 18, mvar, "vcrs", coords);
                AddMvarVar(t, 20, mvar, "vcrn", coords);
                AddMvarVar(t, 22, mvar, "vcof", coords);
            }
            bool empty = true;
            int minLsb = 0x7FFF, minRsb = 0x7FFF, maxExtent = -0x7FFF;
            uint maxAdv = 0;
            foreach (KeyValuePair<uint, (uint Advance, int Lsb)> kv in mtxMap)
            {
                uint gid = kv.Key;
                uint adv = kv.Value.Advance;
                int lsb = kv.Value.Lsb;
                maxAdv = Math.Max(maxAdv, adv);
                if (boundsVec[gid] != 0xFFFFFFFF)
                {
                    empty = false;
                    uint bw = boundsVec[gid];
                    int rsb = (int)(adv - (uint)lsb - bw);
                    int extent = (int)((uint)lsb + bw);
                    minLsb = Math.Min(minLsb, lsb);
                    minRsb = Math.Min(minRsb, rsb);
                    maxExtent = Math.Max(maxExtent, extent);
                }
            }
            PutU16(t, 10, maxAdv);
            if (!empty)
            {
                PutU16(t, 12, (uint)minLsb);
                PutU16(t, 14, (uint)minRsb);
                PutU16(t, 16, (uint)maxExtent);
            }
            if (horizontal)
            {
                ReadOnlySpan<byte> os2 = plan.Source.Table(OtTags.Os2);
                if (os2.Length >= 78 && R.I16(t, 4) == R.I16(os2, 68) && R.I16(t, 6) == R.I16(os2, 70) && R.I16(t, 8) == R.I16(os2, 72))
                {
                    PutU16(t, 4, (uint)ClampInt(HbMath.RoundF(R.I16(os2, 68) + mvar.GetVar(OtTags.T("hasc"), coords))));
                    PutU16(t, 6, (uint)ClampInt(HbMath.RoundF(R.I16(os2, 70) + mvar.GetVar(OtTags.T("hdsc"), coords))));
                    PutU16(t, 8, (uint)ClampInt(HbMath.RoundF(R.I16(os2, 72) + mvar.GetVar(OtTags.T("hlgp"), coords))));
                }
            }
        }
        return plan.AddTable(headerTag, t);
    }

    internal static int ClampInt(float v) => float.IsNaN(v) ? 0 : v >= int.MaxValue ? int.MaxValue : v <= int.MinValue ? int.MinValue : (int)v;

    /// <summary><c>HB_ADD_MVAR_VAR</c>: adds the MVAR delta to an FWORD/UFWORD field.</summary>
    internal static void AddMvarVar(byte[] t, int offset, SubsetMvar mvar, string tag, int[] coords)
    {
        int v = (short)((t[offset] << 8) | t[offset + 1]);
        int r = v + (int)HbMath.RoundF(mvar.GetVar(OtTags.T(tag), coords));
        PutU16(t, offset, (uint)r);
    }

    internal static void PutU16(byte[] b, int o, uint v)
    {
        b[o] = (byte)(v >> 8);
        b[o + 1] = (byte)v;
    }

    // ---- OS/2 ----

    private static int Os2Size(ReadOnlySpan<byte> t)
    {
        int version = R.U16(t, 0);
        int size = 78;
        if (version >= 1) size += 8;
        if (version >= 2) size += 10;
        if (version >= 5) size += 4;
        return size;
    }

    public static bool Os2Subset(SubsetContext c)
    {
        ReadOnlySpan<byte> src = c.Source.Span;
        int size = Os2Size(src);
        if (src.Length < size) return false;
        Serializer s = c.Serializer;
        int p = s.Embed(src[..size]);
        if (p < 0) return false;
        SubsetPlan plan = c.Plan;
        if (plan.HasNormalizedCoords)
        {
            SubsetMvar mvar = new(plan.Source);
            int[] coords = plan.NormalizedCoords;
            byte[] tmp = s.Span(p, size).ToArray();
            AddMvarVar(tmp, 68, mvar, "hasc", coords);
            AddMvarVar(tmp, 70, mvar, "hdsc", coords);
            AddMvarVar(tmp, 72, mvar, "hlgp", coords);
            AddMvarVar(tmp, 74, mvar, "hcla", coords);
            AddMvarVar(tmp, 76, mvar, "hcld", coords);
            AddMvarVar(tmp, 10, mvar, "sbxs", coords);
            AddMvarVar(tmp, 12, mvar, "sbys", coords);
            AddMvarVar(tmp, 14, mvar, "sbxo", coords);
            AddMvarVar(tmp, 16, mvar, "sbyo", coords);
            AddMvarVar(tmp, 18, mvar, "spxs", coords);
            AddMvarVar(tmp, 20, mvar, "spys", coords);
            AddMvarVar(tmp, 22, mvar, "spxo", coords);
            AddMvarVar(tmp, 24, mvar, "spyo", coords);
            AddMvarVar(tmp, 26, mvar, "strs", coords);
            AddMvarVar(tmp, 28, mvar, "stro", coords);
            if (R.U16(tmp, 0) >= 2)
            {
                AddMvarVar(tmp, 86, mvar, "xhgt", coords);
                AddMvarVar(tmp, 88, mvar, "cpht", coords);
            }
            tmp.CopyTo(s.Span(p, size));
            uint avg = CalcAvgCharWidth(plan.HmtxMap);
            if (!s.CheckAssignI16(p + 2, avg, SerializeError.IntOverflow)) return false;
        }

        if (plan.UserAxesLocation.TryGetValue(OtTags.T("wght"), out AxisRange wght))
        {
            uint weightClass = (uint)HbMath.RoundF(Math.Clamp((float)wght.Middle, 1.0f, 1000.0f));
            s.PutU16(p + 4, weightClass);
        }
        if (plan.UserAxesLocation.TryGetValue(OtTags.T("wdth"), out AxisRange wdth))
        {
            uint widthClass = (uint)HbMath.RoundF(MapWdthToWidthClass((float)wdth.Middle));
            s.PutU16(p + 6, widthClass);
        }
        s.PutU16(p + 64, Math.Min(0xFFFFu, plan.Os2MinCmapCodepoint));
        s.PutU16(p + 66, Math.Min(0xFFFFu, plan.Os2MaxCmapCodepoint));

        if ((plan.Flags & SubsetFlags.NoPruneUnicodeRanges) != 0) return true;

        Span<uint> newBits = stackalloc uint[4];
        newBits.Clear();
        foreach (uint cp in plan.Unicodes)
        {
            uint bit = Os2UnicodeRanges.GetBit(cp);
            if (bit < 128) newBits[(int)(bit / 32)] |= 1u << (int)(bit % 32);
            if (cp >= 0x10000 && cp <= 0x110000) newBits[1] |= 1u << 25;
        }
        for (int i = 0; i < 4; i++)
        {
            int o = p + 42 + (i * 4);
            s.PutU32(o, s.GetU32(o) & newBits[i]);
        }
        return true;
    }

    private static uint CalcAvgCharWidth(Dictionary<uint, (uint Advance, int Lsb)> hmtxMap)
    {
        uint num = 0, total = 0;
        foreach ((uint adv, int _) in hmtxMap.Values)
        {
            if (adv != 0)
            {
                total += adv;
                num++;
            }
        }
        return num != 0 ? (uint)HbMath.RoundF((double)total / num) : 0u;
    }

    private static float MapWdthToWidthClass(float width)
    {
        if (width < 50) return 1.0f;
        if (width > 200) return 9.0f;
        float ratio = (width - 50) / 12.5f;
        int a = (int)MathF.Floor(ratio);
        int b = (int)MathF.Ceiling(ratio);
        if (b <= 6)
        {
            if (a == b) return a + 1.0f;
        }
        else if (b == 7)
        {
            a = 6;
            b = 8;
        }
        else if (b == 8)
        {
            if (a == b) return 8.0f;
            a = 6;
        }
        else
        {
            if (a == b && a == 12) return 9.0f;
            b = 12;
            a = 8;
        }
        float va = 50 + (a * 12.5f);
        float vb = 50 + (b * 12.5f);
        float ret = a + ((width - va) / (vb - va));
        if (a <= 6) ret += 1.0f;
        return ret;
    }

    // ---- post ----

    private static ReadOnlySpan<byte> FindGlyphName(ReadOnlySpan<byte> t, List<int> indexToOffset, int pool, uint glyph)
    {
        uint version = R.U32(t, 0);
        if (version == 0x00010000)
        {
            return glyph < StaticTables.MacGlyphNames.Length ? Latin1(StaticTables.MacGlyphNames[glyph]) : default;
        }
        if (version != 0x00020000) return default;
        uint numIndices = R.U16(t, 32);
        if (glyph >= numIndices) return default;
        uint index = R.U16(t, 34 + (int)(glyph * 2));
        if (index < StaticTables.MacGlyphNames.Length) return Latin1(StaticTables.MacGlyphNames[index]);
        index -= (uint)StaticTables.MacGlyphNames.Length;
        if (index >= indexToOffset.Count) return default;
        int at = pool + indexToOffset[(int)index];
        int len = t[at];
        return t.Slice(at + 1, len);
    }

    private static readonly Dictionary<string, byte[]> s_latin1 = [];

    private static byte[] Latin1(string s)
    {
        lock (s_latin1)
        {
            if (!s_latin1.TryGetValue(s, out byte[]? b))
            {
                b = System.Text.Encoding.Latin1.GetBytes(s);
                s_latin1[s] = b;
            }
            return b;
        }
    }

    private static bool PostSanitize(ReadOnlySpan<byte> t)
    {
        if (t.Length < 32) return false;
        uint v = R.U32(t, 0);
        if (v == 0x00010000 || v == 0x00030000) return true;
        if (v == 0x00020000) return t.Length >= 34 && R.Has(t, 34, R.U16(t, 32) * 2L);
        return false;
    }

    public static bool PostSubset(SubsetContext c)
    {
        ReadOnlySpan<byte> t = c.Source.Span;
        if (!PostSanitize(t)) return false;
        SubsetPlan plan = c.Plan;
        Serializer s = c.Serializer;
        bool glyphNames = (plan.Flags & SubsetFlags.GlyphNames) != 0;
        int p = s.AllocateSize(32);
        if (p < 0) return false;
        t[..32].CopyTo(s.Span(p, 32));
        if (!glyphNames) s.PutU16(p, 3);

        if (plan.HasNormalizedCoords)
        {
            SubsetMvar mvar = new(plan.Source);
            byte[] tmp = s.Span(p, 32).ToArray();
            AddMvarVar(tmp, 10, mvar, "unds", plan.NormalizedCoords);
            AddMvarVar(tmp, 8, mvar, "undo", plan.NormalizedCoords);
            tmp.CopyTo(s.Span(p, 32));
        }

        if (plan.UserAxesLocation.TryGetValue(OtTags.T("slnt"), out AxisRange slnt))
        {
            float italicAngle = Math.Max(-90f, Math.Min((float)slnt.Middle, 90f));
            if ((int)s.GetU32(p + 4) / 65536f != italicAngle)
                s.PutI32(p + 4, (int)HbMath.RoundF(italicAngle * 65536.0f));
        }

        if (glyphNames && R.U16(t, 0) == 2) return PostV2Subset(c, p);
        return true;
    }

    private static bool PostV2Subset(SubsetContext c, int postPos)
    {
        ReadOnlySpan<byte> t = c.Source.Span;
        SubsetPlan plan = c.Plan;
        uint numGlyphs = plan.NumOutputGlyphs;
        Dictionary<uint, uint> oldNewIndexMap = [], oldGidNewIndexMap = [];
        uint i = 0;
        int numIndices = R.U16(t, 32);
        int pool = 34 + (numIndices * 2);
        List<int> indexToOffset = [];
        for (int d = pool; indexToOffset.Count < 65535 && d < t.Length && d + t[d] < t.Length; d += 1 + t[d])
            indexToOffset.Add(d - pool);

        Dictionary<string, uint> nameToNewIndex = new(StringComparer.Ordinal);
        foreach ((_, uint oldGid) in plan.NewToOldGidList)
        {
            uint oldIndex = R.U16(t, 34 + (int)(oldGid * 2));
            uint newIndex;
            if (oldIndex <= 257) newIndex = oldIndex;
            else if (oldNewIndexMap.TryGetValue(oldIndex, out uint ni)) newIndex = ni;
            else
            {
                string name = System.Text.Encoding.Latin1.GetString(FindGlyphName(t, indexToOffset, pool, oldGid));
                if (!nameToNewIndex.TryGetValue(name, out newIndex))
                {
                    int standard = Array.IndexOf(StaticTables.MacGlyphNames, name);
                    if (standard == -1)
                    {
                        newIndex = 258 + i;
                        i++;
                    }
                    else newIndex = (uint)standard;
                    nameToNewIndex[name] = newIndex;
                }
                oldNewIndexMap[oldIndex] = newIndex;
            }
            oldGidNewIndexMap[oldGid] = newIndex;
        }

        Serializer s = c.Serializer;
        int arr = s.WriteU16(numGlyphs);
        if (arr < 0) return false;
        List<(uint Gid, uint Index)> items = new((int)numGlyphs);
        for (uint newGid = 0; newGid < numGlyphs; newGid++)
        {
            if (plan.ReverseGlyphMap.TryGetValue(newGid, out uint oldGid))
                items.Add((oldGid, oldGidNewIndexMap.TryGetValue(oldGid, out uint ni) ? ni : Set.Invalid));
            else items.Add((newGid, 0));
        }
        int idx = s.AllocateSize(numGlyphs * 2L, false);
        if (idx < 0) return false;
        for (int k = 0; k < items.Count; k++) s.PutU16(idx + (k * 2), items[k].Index);
        Set copied = new();
        foreach ((uint gid, uint newIndex) in items)
        {
            if (newIndex < 258) continue;
            if (copied.Contains(newIndex)) continue;
            copied.Add(newIndex);
            ReadOnlySpan<byte> name = FindGlyphName(t, indexToOffset, pool, gid);
            int o = s.AllocateSize(name.Length + 1);
            if (o < 0) return false;
            s.PutU8(o, (uint)name.Length);
            name.CopyTo(s.Span(o + 1, name.Length));
        }
        _ = postPos;
        return true;
    }

    // ---- name ----

    private static bool NameSanitize(ReadOnlySpan<byte> t)
    {
        if (t.Length < 6) return false;
        int format = R.U16(t, 0);
        if (format is not (0 or 1)) return false;
        int count = R.U16(t, 2);
        int stringOffset = R.U16(t, 4);
        return R.Has(t, 6, count * 12L) && stringOffset <= t.Length;
    }

    private static bool IsUnicode(ushort p, ushort e) => p == 0 || (p == 3 && (e == 0 || e == 1 || e == 10));

    public static bool NameSubset(SubsetContext c)
    {
        ReadOnlySpan<byte> t = c.Source.Span;
        if (!NameSanitize(t)) return false;
        SubsetPlan plan = c.Plan;
        int count = R.U16(t, 2);
        int stringOffset = R.U16(t, 4);
        bool hasOverrides = plan.NameTableOverrides.Count > 0;
        List<(ushort P, ushort E, ushort L, ushort N, ushort Len, ushort Off, byte[]? Override)> records = [];
        HashSet<(ushort, ushort, ushort, ushort)> retained = [];
        for (int i = 0; i < count; i++)
        {
            int r = 6 + (i * 12);
            ushort p = R.U16(t, r), e = R.U16(t, r + 2), l = R.U16(t, r + 4), n = R.U16(t, r + 6), len = R.U16(t, r + 8), off = R.U16(t, r + 10);
            if (!plan.NameIds.Contains(n)) continue;
            if (!plan.NameLanguages.Contains(l)) continue;
            if ((plan.Flags & SubsetFlags.NameLegacy) == 0 && !IsUnicode(p, e)) continue;
            byte[]? ov = null;
            if (hasOverrides && plan.NameTableOverrides.TryGetValue((p, e, l, n), out byte[]? o))
            {
                if (o.Length == 0) continue;
                ov = o;
            }
            records.Add((p, e, l, n, len, off, ov));
            retained.Add((p, e, l, n));
        }
        if (hasOverrides)
        {
            foreach (var kv in plan.NameTableOverrides)
            {
                if (kv.Value.Length == 0 || retained.Contains(kv.Key)) continue;
                records.Add((kv.Key.Item1, kv.Key.Item2, kv.Key.Item3, kv.Key.Item4, 0, 0, kv.Value));
            }
        }

        Serializer s = c.Serializer;
        int root = s.AllocateSize(6);
        if (root < 0) return false;
        s.PutU16(root, 0);
        if (!s.CheckAssignU16(root + 2, records.Count, SerializeError.IntOverflow)) return false;

        // records.qsort (): stable, by platform, encoding, language, name id, length.
        List<int> order = [.. Enumerable.Range(0, records.Count)];
        order.Sort((x, y) =>
        {
            var a = records[x];
            var b = records[y];
            int d = a.P - b.P;
            if (d == 0) d = a.E - b.E;
            if (d == 0) d = a.L - b.L;
            if (d == 0) d = a.N - b.N;
            if (d == 0) d = a.Len - b.Len;
            return d != 0 ? d : x.CompareTo(y);
        });

        ReadOnlySpan<byte> pool = R.From(t, stringOffset);
        foreach (int k in order)
        {
            var rec = records[k];
            Serializer.Snapshot snap = s.TakeSnapshot();
            int o = s.AllocateSize(12, false);
            if (o < 0) break;
            s.PutU16(o, rec.P);
            s.PutU16(o + 2, rec.E);
            s.PutU16(o + 4, rec.L);
            s.PutU16(o + 6, rec.N);
            s.PutU16(o + 8, rec.Len);
            s.PutU16(o + 10, 0);
            byte[] bytes;
            if (rec.Override is { } ov)
            {
                if (rec.P != 1)
                {
                    bytes = Utf8ToUtf16Be(ov);
                    if (bytes.Length == 0 || !s.CheckAssignU16(o + 8, bytes.Length, SerializeError.IntOverflow))
                    {
                        s.Revert(snap);
                        continue;
                    }
                }
                else
                {
                    bytes = ov;
                    if (!s.CheckAssignU16(o + 8, bytes.Length, SerializeError.IntOverflow))
                    {
                        s.Revert(snap);
                        continue;
                    }
                }
            }
            else
            {
                bytes = R.Slice(pool, rec.Off, rec.Len).ToArray();
            }
            s.Push();
            s.Embed(bytes);
            s.AddLink16(o + 10, s.PopPack(), Whence.Tail);
        }
        if (s.RanOutOfRoom) return false;
        s.PutU16(root + 4, (uint)s.Length);
        return true;
    }

    private static byte[] Utf8ToUtf16Be(byte[] utf8)
    {
        string str = System.Text.Encoding.UTF8.GetString(utf8);
        return System.Text.Encoding.BigEndianUnicode.GetBytes(str);
    }

    // ---- hdmx ----

    public static bool HdmxSubset(SubsetContext c)
    {
        ReadOnlySpan<byte> t = c.Source.Span;
        if (t.Length < 8) return false;
        uint numRecords = R.U16(t, 2);
        uint sizeDeviceRecord = R.U32(t, 4);
        if (sizeDeviceRecord < 2 || !R.Has(t, 8, (long)numRecords * sizeDeviceRecord)) return false;
        uint numInputGlyphs = sizeDeviceRecord - 2;
        SubsetPlan plan = c.Plan;
        uint numGlyphs = plan.NumOutputGlyphs;
        Serializer s = c.Serializer;
        int root = s.AllocateSize(8);
        if (root < 0) return false;
        s.PutU16(root, R.U16(t, 0));
        s.PutU16(root + 2, numRecords);
        uint recSize = (numGlyphs + 2 + 3) & ~3u;
        s.PutU32(root + 4, recSize);
        for (uint r = 0; r < numRecords; r++)
        {
            int rec = 8 + (int)(r * sizeDeviceRecord);
            int o = s.AllocateSize(recSize);
            if (o < 0) return false;
            s.PutU8(o, R.U8(t, rec));
            uint max = 0;
            foreach ((uint newGid, uint oldGid) in plan.NewToOldGidList)
            {
                uint w = oldGid < numInputGlyphs ? R.U8(t, rec + 2 + (int)oldGid) : 0u;
                max = Math.Max(max, w);
                s.PutU8(o + 2 + (int)newGid, w);
            }
            s.PutU8(o + 1, max);
        }
        return s.Successful;
    }
}

/// <summary>MVAR deltas at the plan's normalized coordinates (<c>MVAR::get_var</c>).</summary>
internal readonly struct SubsetMvar(Face face)
{
    // face->table.MVAR: the sanitized table.
    private readonly byte[] _t = face.SanitizedTable(OtTags.Mvar).ToArray();

    public float GetVar(uint tag, int[] coords)
    {
        ReadOnlySpan<byte> t = _t;
        if (R.U16(t, 0) != 1) return 0;
        int recordSize = R.U16(t, 6);
        int count = R.U16(t, 8);
        int store = R.U16(t, 10);
        if (recordSize < 8) return 0;
        int lo = 0, hi = count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            int rec = 12 + (mid * recordSize);
            uint tg = R.U32(t, rec);
            if (tg < tag) lo = mid + 1;
            else if (tg > tag) hi = mid - 1;
            else return ItemVariationStore.GetDelta(t, store, R.U16(t, rec + 4), R.U16(t, rec + 6), coords);
        }
        return 0;
    }
}
