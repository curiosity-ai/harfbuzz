// Port of src/test-repacker.cc: the repacker's graph operations and overflow resolution, on object
// graphs built with the serializer. Graphs are compared as upstream does (normalized, structurally
// from the root), and, where upstream asks, as serialized bytes.
using System.Text;
using HarfBuzz.Subset;
using HarfBuzz.Subset.Layout;
using Xunit;
using Graph = HarfBuzz.Subset.Repacker.Graph;

namespace HarfBuzz.Tests.Upstream.Subset;

#pragma warning disable IDE1006 // upstream names

public sealed class RepackerTests
{
    private sealed class Ctx(int size)
    {
        public readonly Serializer S = new(new byte[size], size);

        public void start_serialize() => S.StartSerialize();

        public void end_serialize() => S.EndSerialize();

        public void push() => S.Push();

        public int pop_pack(bool share = true) => S.PopPack(share);

        public void add_virtual_link(int id) => S.AddVirtualLink(id);

        public int last_added_child_index() => S.LastAddedChildIndex();

        public void repack_last(int id) => S.RepackLast(id);

        public bool offset_overflow() => S.OffsetOverflow;

        public byte[] copy_bytes() => S.CopyBytes();
    }

    private const uint Invalid = 0xFFFFFFFF;

    private static uint Tag(string s) => ((uint)s[0] << 24) | ((uint)s[1] << 16) | ((uint)s[2] << 8) | s[3];

    private static byte[] Str(int n, char ch)
    {
        byte[] r = new byte[n];
        Array.Fill(r, (byte)ch);
        return r;
    }

    /// <summary>A C string literal as the bytes upstream copies (with its terminating NUL, zero padded).</summary>
    private static byte[] Bytes(string s, int len)
    {
        byte[] r = new byte[Math.Max(len, s.Length + 1)];
        Encoding.Latin1.GetBytes(s).CopyTo(r, 0);
        return r;
    }

    private static ushort U16(byte[] d, int o) => (ushort)((d[o] << 8) | d[o + 1]);

    private static ushort U16(Repacker.Vertex v, int o) => U16(v.Data, o);

    private static Graph G(Ctx c) => Graph.Create(c.S.ObjectGraph, c.S.Buf);

    private static void extend(byte[] value, int len, Ctx c)
    {
        int p = c.S.AllocateSize(len);
        if (p < 0) return;
        value.AsSpan(0, len).CopyTo(c.S.Span(p, len));
    }

    private static void extend(string value, int len, Ctx c) => extend(Bytes(value, len), len, c);

    private static void start_object(byte[] tag, int len, Ctx c)
    {
        c.push();
        extend(tag, len, c);
    }

    private static void start_object(string tag, int len, Ctx c) => start_object(Bytes(tag, len), len, c);

    private static int add_object(byte[] tag, int len, Ctx c, bool shared = false)
    {
        start_object(tag, len, c);
        return c.pop_pack(shared);
    }

    private static int add_object(string tag, int len, Ctx c, bool shared = false) => add_object(Bytes(tag, len), len, c, shared);

    private static void add_offset(int id, Ctx c)
    {
        int p = c.S.AllocateSize(2);
        if (p < 0) return;
        c.S.AddLink(p, 2, id);
    }

    private static void add_24_offset(int id, Ctx c)
    {
        int p = c.S.AllocateSize(3);
        if (p < 0) return;
        c.S.AddLink(p, 3, id);
    }

    private static void add_wide_offset(int id, Ctx c)
    {
        int p = c.S.AllocateSize(4);
        if (p < 0) return;
        c.S.AddLink(p, 4, id);
    }

    private static void add_virtual_offset(int id, Ctx c) => c.add_virtual_link(id);

    private static void add_gsubgpos_header(int lookup_list, Ctx c)
    {
        byte[] header = [0, 1, 0, 0, 0, 0, 0, 0];
        start_object(header, 8, c);
        add_offset(lookup_list, c);
        c.pop_pack(false);
    }

    private static void add_gsubgpos_header_1_2(int lookup_list, Ctx c)
    {
        byte[] header = [0, 1, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        start_object(header, header.Length, c);
        add_wide_offset(lookup_list, c);
        c.pop_pack(false);
    }

    private static int add_lookup_list(ReadOnlySpan<int> lookups, int count, Ctx c)
    {
        start_object([0, (byte)count], 2, c);
        for (int i = 0; i < count; i++) add_offset(lookups[i], c);
        return c.pop_pack(false);
    }

    private static int add_lookup_list(int lookup, int count, Ctx c) => add_lookup_list([lookup], count, c);

    private static int add_lookup_list_1_2(ReadOnlySpan<int> lookups, int count, Ctx c)
    {
        start_object([0, (byte)count], 2, c);
        for (int i = 0; i < count; i++) add_wide_offset(lookups[i], c);
        return c.pop_pack(false);
    }

    private static void start_lookup(int type, int num_subtables, Ctx c)
    {
        byte[] lookup = [0, (byte)type, 0, 2, 0, (byte)num_subtables];
        start_object(lookup, 6, c);
    }

    private static int finish_lookup(Ctx c)
    {
        extend(new byte[2], 2, c);
        return c.pop_pack(false);
    }

    private static int add_extension(int child, int type, Ctx c)
    {
        byte[] ext = [0, 1, 0, (byte)type];
        start_object(ext, 4, c);
        add_wide_offset(child, c);
        return c.pop_pack(false);
    }

    // Adds coverage table for [start, end]
    private static int add_coverage(int start, int end, Ctx c, bool shared = false)
    {
        if (end - start == 0)
        {
            byte[] coverage = [0, 1, 0, 1, (byte)(start >> 8), (byte)start];
            return add_object(coverage, 6, c, shared);
        }
        if (end - start == 1)
        {
            byte[] coverage = [0, 1, 0, 2, (byte)(start >> 8), (byte)start, (byte)(end >> 8), (byte)end];
            return add_object(coverage, 8, c, shared);
        }
        byte[] cov = [0, 2, 0, 1, (byte)(start >> 8), (byte)start, (byte)(end >> 8), (byte)end, 0, 0];
        return add_object(cov, 10, c, shared);
    }

    private static int add_coverage(List<uint> glyphs, Ctx c)
    {
        c.push();
        LayoutSubset.CoverageSerialize(c.S, glyphs);
        return c.pop_pack(false);
    }

    // Adds a class that maps glyphs from [start_glyph, end_glyph) to classes 1...n
    private static int add_class_def(int start_glyph, int end_glyph, Ctx c)
    {
        int count = end_glyph - start_glyph;
        byte[] header = [0, 1, (byte)(start_glyph >> 8), (byte)start_glyph, (byte)(count >> 8), (byte)count];
        start_object(header, 6, c);
        for (int i = 1; i <= count; i++) extend([(byte)(i >> 8), (byte)i], 2, c);
        return c.pop_pack(false);
    }

    private static int add_pair_pos_1(ReadOnlySpan<int> pair_sets, int count, int coverage, Ctx c)
    {
        start_object([0, 1], 2, c);
        add_offset(coverage, c);
        extend([0, 0, 0, 0, 0, (byte)count], 6, c);
        for (int i = 0; i < count; i++) add_offset(pair_sets[i], c);
        return c.pop_pack(false);
    }

    private static void add_liga_set_header(int liga_count, Ctx c) =>
        start_object([(byte)(liga_count >> 8), (byte)liga_count], 2, c);

    private static void add_liga_header(int coverage, int liga_set_count, Ctx c)
    {
        start_object([0, 1], 2, c);
        add_offset(coverage, c);
        extend([(byte)(liga_set_count >> 8), (byte)liga_set_count], 2, c);
    }

    private static int add_pair_pos_2(int starting_class, int coverage, int class_def_1, int class_def_1_count,
        int class_def_2, int class_def_2_count, int[]? device_tables, int device_start, Ctx c)
    {
        start_object([0, 2], 2, c);
        add_offset(coverage, c);
        byte format1 = 0x01 | 0x02 | 0x08;
        byte format2 = 0x04;
        if (device_tables is not null) format2 |= 0x20;
        extend([0, format1, 0, format2], 4, c);
        add_offset(class_def_1, c);
        add_offset(class_def_2, c);
        extend([(byte)(class_def_1_count >> 8), (byte)class_def_1_count, (byte)(class_def_2_count >> 8), (byte)class_def_2_count], 4, c);
        int device_index = device_start;
        for (int i = 0; i < class_def_1_count; i++)
        {
            for (int j = 0; j < class_def_2_count; j++)
            {
                for (int k = 0; k < 4; k++) extend([(byte)(i + starting_class), (byte)(i + starting_class)], 2, c);
                if (device_tables is not null) add_offset(device_tables[device_index++], c);
            }
        }
        return c.pop_pack(false);
    }

    private static int add_mark_base_pos_1(int mark_coverage, int base_coverage, int mark_array, int base_array, int class_count, Ctx c)
    {
        start_object([0, 1], 2, c);
        add_offset(mark_coverage, c);
        add_offset(base_coverage, c);
        extend([(byte)(class_count >> 8), (byte)class_count], 2, c);
        add_offset(mark_array, c);
        add_offset(base_array, c);
        return c.pop_pack(false);
    }

    private sealed class MarkBasePosBuffers
    {
        private readonly int mark_count, class_count, base_count, table_count;
        private readonly int[] base_anchors, mark_anchors;
        private readonly byte[] anchor_buffers, class_buffer;

        public MarkBasePosBuffers(int mark_count, int class_count, int base_count, int table_count, Ctx c)
        {
            this.mark_count = mark_count;
            this.class_count = class_count;
            this.base_count = base_count;
            this.table_count = table_count;
            base_anchors = new int[class_count * base_count];
            mark_anchors = new int[mark_count];
            anchor_buffers = new byte[(class_count * base_count) + 100];
            class_buffer = new byte[class_count * 2];
            for (int i = 0; i < anchor_buffers.Length / 2; i++)
            {
                anchor_buffers[2 * i] = (byte)(i >> 8);
                anchor_buffers[(2 * i) + 1] = (byte)i;
            }
            for (int i = 0; i < class_count * base_count; i++)
            {
                base_anchors[i] = add_object(anchor_buffers[i..], 100, c);
                if (i < class_count)
                {
                    class_buffer[i * 2] = (byte)(i >> 8);
                    class_buffer[(i * 2) + 1] = (byte)i;
                }
            }
            for (int i = 0; i < mark_count; i++) mark_anchors[i] = add_object(anchor_buffers[i..], 4, c);
        }

        public int create_mark_base_pos_1(int table_index, Ctx c)
        {
            int class_per_table = class_count / table_count;
            int mark_per_class = mark_count / class_count;
            int start_class = class_per_table * table_index;
            int end_class = (class_per_table * (table_index + 1)) - 1;

            // baseArray
            start_object([(byte)(base_count >> 8), (byte)base_count], 2, c);
            for (int @base = 0; @base < base_count; @base++)
            {
                for (int klass = start_class; klass <= end_class; klass++) add_offset(base_anchors[(@base * class_count) + klass], c);
            }
            int base_array = c.pop_pack(false);

            // markArray
            int num_marks = class_per_table * mark_per_class;
            start_object([(byte)(num_marks >> 8), (byte)num_marks], 2, c);
            for (int mark = 0; mark < mark_count; mark++)
            {
                int klass = mark % class_count;
                if (klass < start_class || klass > end_class) continue;
                klass -= start_class;
                extend(class_buffer[(2 * klass)..], 2, c);
                add_offset(mark_anchors[mark], c);
            }
            int mark_array = c.pop_pack(false);

            // markCoverage
            List<uint> it = [];
            for (int mark = 0; mark < mark_count; mark++)
            {
                int klass = mark % class_count;
                if (klass >= class_per_table * table_index && klass < class_per_table * (table_index + 1)) it.Add((uint)mark);
            }
            int mark_coverage = add_coverage(it, c);

            // baseCoverage
            int base_coverage = add_coverage(10, 10 + base_count - 1, c);

            return add_mark_base_pos_1(mark_coverage, base_coverage, mark_array, base_array, class_per_table, c);
        }
    }

    private static void run_resolve_overflow_test(string name, Ctx overflowing, Ctx expected, int num_iterations = 0,
        bool recalculate_extensions = false, uint tag = 0x47535542 /* GSUB */, bool check_binary_equivalence = false)
    {
        Graph graph = G(overflowing);
        Graph expected_graph = G(expected);
        if (expected_graph.WillOverflow())
        {
            Assert.False(check_binary_equivalence, "when binary equivalence checking is enabled, the expected graph cannot overflow.");
            expected_graph.AssignSpaces();
            expected_graph.SortShortestDistance();
        }

        // Check that overflow resolution succeeds
        Assert.True(overflowing.offset_overflow(), name);
        Repacker.ResolveGraphOverflows(tag, num_iterations, recalculate_extensions, graph);

        // Check the graphs can be serialized.
        byte[]? out1 = graph.Serialize();
        Assert.NotNull(out1);
        byte[]? out2 = expected_graph.Serialize();
        Assert.NotNull(out2);
        if (check_binary_equivalence) Assert.Equal(out2, out1);

        // Check the graphs are equivalent
        graph.Normalize();
        expected_graph.Normalize();
        Assert.True(graph.StructurallyEquals(expected_graph), name);
    }

    private static void populate_serializer_simple (Ctx c)
    {
      c.start_serialize ();
    
      int obj_1 = add_object ("ghi", 3, c);
      int obj_2 = add_object ("def", 3, c);
    
      start_object ("abc", 3, c);
      add_offset (obj_2, c);
      add_offset (obj_1, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_virtual (Ctx c, bool with_overflow)
    {
      byte[] large_string = Str (50000, 'a');
      c.start_serialize ();
    
      int obj_4, obj_5;
      if (with_overflow) {
        obj_5 = add_object("55555", 5, c);
        obj_4 = add_object(large_string, 50000, c);
      } else {
        obj_4 = add_object(large_string, 50000, c);
        obj_5 = add_object("55555", 5, c);
      }
    
      start_object(large_string, 20000, c);
      add_offset(obj_5, c);
      int obj_3 = c.pop_pack(false);
    
      start_object("2", 2, c);
      add_virtual_offset(obj_5, c);
      int obj_2 = c.pop_pack(false);
    
      // obj 1
      start_object("1", 1, c);
      add_offset(obj_2, c);
      add_offset(obj_3, c);
      add_offset(obj_4, c);
      c.pop_pack(false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_overflow (Ctx c)
    {
      byte[] large_string = Str (50000, 'a');
      c.start_serialize ();
    
      int obj_1 = add_object (large_string, 10000, c);
      int obj_2 = add_object (large_string, 20000, c);
      int obj_3 = add_object (large_string, 50000, c);
    
      start_object ("abc", 3, c);
      add_offset (obj_3, c);
      add_offset (obj_2, c);
      add_offset (obj_1, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_priority_overflow (Ctx c)
    {
      byte[] large_string = Str (50000, 'a');
      c.start_serialize ();
    
      int obj_e = add_object ("e", 1, c);
      int obj_d = add_object ("d", 1, c);
    
      start_object (large_string, 50000, c);
      add_offset (obj_e, c);
      int obj_c = c.pop_pack (false);
    
      start_object (large_string, 20000, c);
      add_offset (obj_d, c);
      int obj_b = c.pop_pack (false);
    
      start_object ("a", 1, c);
      add_offset (obj_b, c);
      add_offset (obj_c, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_priority_overflow_expected (Ctx c)
    {
      byte[] large_string = Str (50000, 'a');
      c.start_serialize ();
    
      int obj_e = add_object ("e", 1, c);
    
      start_object (large_string, 50000, c);
      add_offset (obj_e, c);
      int obj_c = c.pop_pack (false);
    
      int obj_d = add_object ("d", 1, c);
    
      start_object (large_string, 20000, c);
      add_offset (obj_d, c);
      int obj_b = c.pop_pack (false);
    
      start_object ("a", 1, c);
      add_offset (obj_b, c);
      add_offset (obj_c, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    
    private static void
    populate_serializer_with_dedup_overflow (Ctx c)
    {
      byte[] large_string = Str (70000, 'a');
      c.start_serialize ();
    
      int obj_1 = add_object ("def", 3, c);
    
      start_object (large_string, 60000, c);
      add_offset (obj_1, c);
      int obj_2 = c.pop_pack (false);
    
      start_object (large_string, 10000, c);
      add_offset (obj_2, c);
      add_offset (obj_1, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_multiple_dedup_overflow (Ctx c)
    {
      byte[] large_string = Str (70000, 'a');
      c.start_serialize ();
    
      int leaf = add_object("def", 3, c);
    
      int num_mid_nodes = 20;
      int[] mid_nodes = new int[num_mid_nodes];
      for (int i = 0; i < num_mid_nodes; i++) {
        start_object(large_string, 10000 + i, c);
        add_offset(leaf, c);
        mid_nodes[i] = c.pop_pack(false);
      }
    
      start_object("abc", 3, c);
      for (int i = 0; i < num_mid_nodes; i++) {
        add_wide_offset(mid_nodes[i], c);
      }
      c.pop_pack(false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_unresolvable_priority_overflow (Ctx c)
    {
      // One parent larger than 64kb with thousands of distinct leaf children, a few of which
      // are shared with a small parent that packs before it. No 16 bit offset from the large
      // parent can reach past it, so this can't be packed; but it shouldn't take long to find
      // that out.
      byte[] large_string = Str (70000, 'a');
      c.start_serialize ();
    
      int num_leaves = 10000;
      int num_shared = 40;
      List<int> leaves = [];
      for (int i = 0; i < num_leaves; i++) {
        byte[] leaf = [(byte) 'l', (byte) (i >> 8), (byte) i];
        leaves.Add (add_object (leaf, 3, c));
      }
    
      start_object ("s", 1, c);
      for (int i = 0; i < num_shared; i++)
        add_offset (leaves[i], c);
      int small_parent = c.pop_pack (false);
    
      start_object (large_string, 70000, c);
      for (int i = 0; i < num_leaves; i++)
        add_offset (leaves[i], c);
      int large_parent = c.pop_pack (false);
    
      start_object ("r", 1, c);
      add_offset (small_parent, c);
      add_offset (large_parent, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_isolation_overflow (Ctx c)
    {
      byte[] large_string = Str (70000, 'a');
      c.start_serialize ();
    
      int obj_4 = add_object ("4", 1, c);
    
      start_object (large_string, 60000, c);
      add_offset (obj_4, c);
      int obj_3 = c.pop_pack (false);
    
      start_object (large_string, 10000, c);
      add_offset (obj_4, c);
      int obj_2 = c.pop_pack (false);
    
      start_object ("1", 1, c);
      add_wide_offset (obj_3, c);
      add_offset (obj_2, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_isolation_overflow_complex (Ctx c)
    {
      byte[] large_string = Str (70000, 'a');
      c.start_serialize ();
    
      int obj_f = add_object ("f", 1, c);
    
      start_object ("e", 1, c);
      add_offset (obj_f, c);
      int obj_e = c.pop_pack (false);
    
      start_object ("c", 1, c);
      add_offset (obj_e, c);
      int obj_c = c.pop_pack (false);
    
      start_object ("d", 1, c);
      add_offset (obj_e, c);
      int obj_d = c.pop_pack (false);
    
      start_object (large_string, 60000, c);
      add_offset (obj_d, c);
      int obj_h = c.pop_pack (false);
    
      start_object (large_string, 60000, c);
      add_offset (obj_c, c);
      add_offset (obj_h, c);
      int obj_b = c.pop_pack (false);
    
      start_object (large_string, 10000, c);
      add_offset (obj_d, c);
      int obj_g = c.pop_pack (false);
    
      start_object (large_string, 11000, c);
      add_offset (obj_d, c);
      int obj_i = c.pop_pack (false);
    
      start_object ("a", 1, c);
      add_wide_offset (obj_b, c);
      add_offset (obj_g, c);
      add_offset (obj_i, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_isolation_overflow_complex_expected (Ctx c)
    {
      byte[] large_string = Str (70000, 'a');
      c.start_serialize ();
    
    
      // space 1
    
      int obj_f_prime = add_object ("f", 1, c);
    
      start_object ("e", 1, c);
      add_offset (obj_f_prime, c);
      int obj_e_prime = c.pop_pack (false);
    
      start_object ("d", 1, c);
      add_offset (obj_e_prime, c);
      int obj_d_prime = c.pop_pack (false);
    
      start_object (large_string, 60000, c);
      add_offset (obj_d_prime, c);
      int obj_h = c.pop_pack (false);
    
      start_object ("c", 1, c);
      add_offset (obj_e_prime, c);
      int obj_c = c.pop_pack (false);
    
      start_object (large_string, 60000, c);
      add_offset (obj_c, c);
      add_offset (obj_h, c);
      int obj_b = c.pop_pack (false);
    
      // space 0
    
      int obj_f = add_object ("f", 1, c);
    
      start_object ("e", 1, c);
      add_offset (obj_f, c);
      int obj_e = c.pop_pack (false);
    
    
      start_object ("d", 1, c);
      add_offset (obj_e, c);
      int obj_d = c.pop_pack (false);
    
      start_object (large_string, 11000, c);
      add_offset (obj_d, c);
      int obj_i = c.pop_pack (false);
    
      start_object (large_string, 10000, c);
      add_offset (obj_d, c);
      int obj_g = c.pop_pack (false);
    
      start_object ("a", 1, c);
      add_wide_offset (obj_b, c);
      add_offset (obj_g, c);
      add_offset (obj_i, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_isolation_overflow_spaces (Ctx c)
    {
      byte[] large_string = Str (70000, 'a');
      c.start_serialize ();
    
      int obj_d = add_object ("f", 1, c);
      int obj_e = add_object ("f", 1, c);
    
      start_object (large_string, 60000, c);
      add_offset (obj_d, c);
      int obj_b = c.pop_pack ();
    
      start_object (large_string, 60000, c);
      add_offset (obj_e, c);
      int obj_c = c.pop_pack ();
    
    
      start_object ("a", 1, c);
      add_wide_offset (obj_b, c);
      add_wide_offset (obj_c, c);
      c.pop_pack ();
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_repack_last (Ctx c, bool with_overflow)
    {
      byte[] large_string = Str (70000, 'c');
      c.start_serialize ();
      c.push();
    
      // Obj E
      int obj_e_1 = 0, obj_e_2;
      if (with_overflow) {
        obj_e_1 = add_object("a", 1, c);
        obj_e_2 = obj_e_1;
      } else {
        obj_e_2 = add_object("a", 1, c);
      }
    
      // Obj D
      c.push();
      add_offset(obj_e_2, c);
      extend(large_string, 30000, c);
      int obj_d = c.pop_pack(false);
    
      add_offset(obj_d, c);
      Assert.True (c.last_added_child_index() == obj_d);
    
      if (!with_overflow) {
        obj_e_1 = add_object("a", 1, c);
      }
    
      // Obj C
      c.push();
      add_offset(obj_e_1, c);
      extend(large_string, 40000, c);
      int obj_c = c.pop_pack(false);
    
      add_offset(obj_c, c);
    
      // Obj B
      int obj_b = add_object("b", 1, c);
      add_offset(obj_b, c);
    
      // Obj A
      c.repack_last(obj_d);
      c.pop_pack(false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_spaces (Ctx c, bool with_overflow)
    {
      byte[] large_string = Str (70000, 'a');
      c.start_serialize ();
    
      int obj_i = 0;
    
      if (with_overflow)
        obj_i = add_object ("i", 1, c);
    
      // Space 2
      int obj_h = add_object ("h", 1, c);
    
      start_object (large_string, 30000, c);
      add_offset (obj_h, c);
      int obj_e = c.pop_pack (false);
    
      start_object ("b", 1, c);
      add_offset (obj_e, c);
      int obj_b = c.pop_pack (false);
    
      // Space 1
      if (!with_overflow)
        obj_i = add_object ("i", 1, c);
    
      start_object (large_string, 30000, c);
      add_offset (obj_i, c);
      int obj_g = c.pop_pack (false);
    
      start_object (large_string, 30000, c);
      add_offset (obj_i, c);
      int obj_f = c.pop_pack (false);
    
      start_object ("d", 1, c);
      add_offset (obj_g, c);
      int obj_d = c.pop_pack (false);
    
      start_object ("c", 1, c);
      add_offset (obj_f, c);
      int obj_c = c.pop_pack (false);
    
      start_object ("a", 1, c);
      add_wide_offset (obj_b, c);
      add_wide_offset (obj_c, c);
      add_wide_offset (obj_d, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_spaces_16bit_connection (Ctx c)
    {
      byte[] large_string = Str (70000, 'a');
      c.start_serialize ();
    
      int obj_g = add_object ("g", 1, c);
      int obj_h = add_object ("h", 1, c);
    
      start_object (large_string, 40000, c);
      add_offset (obj_g, c);
      int obj_e = c.pop_pack (false);
    
      start_object (large_string, 40000, c);
      add_offset (obj_h, c);
      int obj_f = c.pop_pack (false);
    
      start_object ("c", 1, c);
      add_offset (obj_e, c);
      int obj_c = c.pop_pack (false);
    
      start_object ("d", 1, c);
      add_offset (obj_f, c);
      int obj_d = c.pop_pack (false);
    
      start_object ("b", 1, c);
      add_offset (obj_e, c);
      add_offset (obj_h, c);
      int obj_b = c.pop_pack (false);
    
      start_object ("a", 1, c);
      add_offset (obj_b, c);
      add_wide_offset (obj_c, c);
      add_wide_offset (obj_d, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_spaces_16bit_connection_expected (Ctx c)
    {
      byte[] large_string = Str (70000, 'a');
      c.start_serialize ();
    
      int obj_g_prime = add_object ("g", 1, c);
    
      start_object (large_string, 40000, c);
      add_offset (obj_g_prime, c);
      int obj_e_prime = c.pop_pack (false);
    
      start_object ("c", 1, c);
      add_offset (obj_e_prime, c);
      int obj_c = c.pop_pack (false);
    
      int obj_h_prime = add_object ("h", 1, c);
    
      start_object (large_string, 40000, c);
      add_offset (obj_h_prime, c);
      int obj_f = c.pop_pack (false);
    
      start_object ("d", 1, c);
      add_offset (obj_f, c);
      int obj_d = c.pop_pack (false);
    
      int obj_g = add_object ("g", 1, c);
    
      start_object (large_string, 40000, c);
      add_offset (obj_g, c);
      int obj_e = c.pop_pack (false);
    
      int obj_h = add_object ("h", 1, c);
    
      start_object ("b", 1, c);
      add_offset (obj_e, c);
      add_offset (obj_h, c);
      int obj_b = c.pop_pack (false);
    
      start_object ("a", 1, c);
      add_offset (obj_b, c);
      add_wide_offset (obj_c, c);
      add_wide_offset (obj_d, c);
      c.pop_pack (false);
    
      c.end_serialize ();
    }
    
    private static void
    populate_serializer_short_and_wide_subgraph_root (Ctx c)
    {
      byte[] large_string = Str (70000, 'a');
      c.start_serialize ();
    
      int obj_e = add_object ("e", 1, c);
    
      start_object (large_string, 40000, c);
      add_offset (obj_e, c);
      int obj_c = c.pop_pack (false);
    
      start_object (large_string, 40000, c);
      add_offset (obj_c, c);
      int obj_d = c.pop_pack (false);
    
      start_object ("b", 1, c);
      add_offset (obj_c, c);
      add_offset (obj_e, c);
      int obj_b = c.pop_pack (false);
    
      start_object ("a", 1, c);
      add_offset (obj_b, c);
      add_wide_offset (obj_c, c);
      add_wide_offset (obj_d, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_short_and_wide_subgraph_root_expected (Ctx c)
    {
      byte[] large_string = Str (70000, 'a');
      c.start_serialize ();
    
      int obj_e_prime = add_object ("e", 1, c);
    
      start_object (large_string, 40000, c);
      add_offset (obj_e_prime, c);
      int obj_c_prime = c.pop_pack (false);
    
      start_object (large_string, 40000, c);
      add_offset (obj_c_prime, c);
      int obj_d = c.pop_pack (false);
    
      int obj_e = add_object ("e", 1, c);
    
      start_object (large_string, 40000, c);
      add_offset (obj_e, c);
      int obj_c = c.pop_pack (false);
    
    
      start_object ("b", 1, c);
      add_offset (obj_c, c);
      add_offset (obj_e, c);
      int obj_b = c.pop_pack (false);
    
      start_object ("a", 1, c);
      add_offset (obj_b, c);
      add_wide_offset (obj_c_prime, c);
      add_wide_offset (obj_d, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_split_spaces (Ctx c)
    {
      // Overflow needs to be resolved by splitting the single space
      byte[] large_string = Str (70000, 'a');
      c.start_serialize ();
    
      int obj_f = add_object ("f", 1, c);
    
      start_object (large_string, 40000, c);
      add_offset (obj_f, c);
      int obj_d = c.pop_pack (false);
    
      start_object (large_string, 40000, c);
      add_offset (obj_f, c);
      int obj_e = c.pop_pack (false);
    
      start_object ("b", 1, c);
      add_offset (obj_d, c);
      int obj_b = c.pop_pack (false);
    
      start_object ("c", 1, c);
      add_offset (obj_e, c);
      int obj_c = c.pop_pack (false);
    
      start_object ("a", 1, c);
      add_wide_offset (obj_b, c);
      add_wide_offset (obj_c, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_split_spaces_2 (Ctx c)
    {
      // Overflow needs to be resolved by splitting the single space
      byte[] large_string = Str (70000, 'a');
      c.start_serialize ();
    
      int obj_f = add_object ("f", 1, c);
    
      start_object (large_string, 40000, c);
      add_offset (obj_f, c);
      int obj_d = c.pop_pack (false);
    
      start_object (large_string, 40000, c);
      add_offset (obj_f, c);
      int obj_e = c.pop_pack (false);
    
      start_object ("b", 1, c);
      add_offset (obj_d, c);
      int obj_b = c.pop_pack (false);
    
      start_object ("c", 1, c);
      add_offset (obj_e, c);
      int obj_c = c.pop_pack (false);
    
      start_object ("a", 1, c);
      add_offset (obj_b, c);
      add_wide_offset (obj_b, c);
      add_wide_offset (obj_c, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_split_spaces_expected (Ctx c)
    {
      // Overflow needs to be resolved by splitting the single space
    
      byte[] large_string = Str (70000, 'a');
      c.start_serialize ();
    
      int obj_f_prime = add_object ("f", 1, c);
    
      start_object (large_string, 40000, c);
      add_offset (obj_f_prime, c);
      int obj_d = c.pop_pack (false);
    
      start_object ("b", 1, c);
      add_offset (obj_d, c);
      int obj_b = c.pop_pack (false);
    
      int obj_f = add_object ("f", 1, c);
    
      start_object (large_string, 40000, c);
      add_offset (obj_f, c);
      int obj_e = c.pop_pack (false);
    
      start_object ("c", 1, c);
      add_offset (obj_e, c);
      int obj_c = c.pop_pack (false);
    
      start_object ("a", 1, c);
      add_wide_offset (obj_b, c);
      add_wide_offset (obj_c, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_split_spaces_expected_2 (Ctx c)
    {
      // Overflow needs to be resolved by splitting the single space
    
      byte[] large_string = Str (70000, 'a');
      c.start_serialize ();
    
      // Space 2
    
      int obj_f_double_prime = add_object ("f", 1, c);
    
      start_object (large_string, 40000, c);
      add_offset (obj_f_double_prime, c);
      int obj_d_prime = c.pop_pack (false);
    
      start_object ("b", 1, c);
      add_offset (obj_d_prime, c);
      int obj_b_prime = c.pop_pack (false);
    
      // Space 1
    
      int obj_f_prime = add_object ("f", 1, c);
    
      start_object (large_string, 40000, c);
      add_offset (obj_f_prime, c);
      int obj_e = c.pop_pack (false);
    
      start_object ("c", 1, c);
      add_offset (obj_e, c);
      int obj_c = c.pop_pack (false);
    
      // Space 0
    
      int obj_f = add_object ("f", 1, c);
    
      start_object (large_string, 40000, c);
      add_offset (obj_f, c);
      int obj_d = c.pop_pack (false);
    
      start_object ("b", 1, c);
      add_offset (obj_d, c);
      int obj_b = c.pop_pack (false);
    
      // Root
      start_object ("a", 1, c);
      add_offset (obj_b, c);
      add_wide_offset (obj_b_prime, c);
      add_wide_offset (obj_c, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_complex_2 (Ctx c)
    {
      c.start_serialize ();
    
      int obj_5 = add_object ("mn", 2, c);
    
      int obj_4 = add_object ("jkl", 3, c);
    
      start_object ("ghi", 3, c);
      add_offset (obj_4, c);
      int obj_3 = c.pop_pack (false);
    
      start_object ("def", 3, c);
      add_offset (obj_3, c);
      int obj_2 = c.pop_pack (false);
    
      start_object ("abc", 3, c);
      add_offset (obj_2, c);
      add_offset (obj_4, c);
      add_offset (obj_5, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_complex_3 (Ctx c)
    {
      c.start_serialize ();
    
      int obj_6 = add_object ("opqrst", 6, c);
    
      int obj_5 = add_object ("mn", 2, c);
    
      start_object ("jkl", 3, c);
      add_offset (obj_6, c);
      int obj_4 = c.pop_pack (false);
    
      start_object ("ghi", 3, c);
      add_offset (obj_4, c);
      int obj_3 = c.pop_pack (false);
    
      start_object ("def", 3, c);
      add_offset (obj_3, c);
      int obj_2 = c.pop_pack (false);
    
      start_object ("abc", 3, c);
      add_offset (obj_2, c);
      add_offset (obj_4, c);
      add_offset (obj_5, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_virtual_link (Ctx c)
    {
      c.start_serialize ();
    
      int obj_d = add_object ("d", 1, c);
    
      start_object ("b", 1, c);
      add_offset (obj_d, c);
      int obj_b = c.pop_pack (false);
    
      start_object ("e", 1, c);
      add_virtual_offset (obj_b, c);
      int obj_e = c.pop_pack (false);
    
      start_object ("c", 1, c);
      add_offset (obj_e, c);
      int obj_c = c.pop_pack (false);
    
      start_object ("a", 1, c);
      add_offset (obj_b, c);
      add_offset (obj_c, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_24_and_32_bit_offsets (Ctx c)
    {
      byte[] large_string = Str (60000, 'a');
      c.start_serialize ();
    
      int obj_f = add_object ("f", 1, c);
      int obj_g = add_object ("g", 1, c);
      int obj_j = add_object ("j", 1, c);
      int obj_k = add_object ("k", 1, c);
    
      start_object (large_string, 40000, c);
      add_offset (obj_f, c);
      int obj_c = c.pop_pack (false);
    
      start_object (large_string, 40000, c);
      add_offset (obj_g, c);
      int obj_d = c.pop_pack (false);
    
      start_object (large_string, 40000, c);
      add_offset (obj_j, c);
      int obj_h = c.pop_pack (false);
    
      start_object (large_string, 40000, c);
      add_offset (obj_k, c);
      int obj_i = c.pop_pack (false);
    
      start_object ("e", 1, c);
      add_wide_offset (obj_h, c);
      add_wide_offset (obj_i, c);
      int obj_e = c.pop_pack (false);
    
      start_object ("b", 1, c);
      add_24_offset (obj_c, c);
      add_24_offset (obj_d, c);
      add_24_offset (obj_e, c);
      int obj_b = c.pop_pack (false);
    
      start_object ("a", 1, c);
      add_24_offset (obj_b, c);
      c.pop_pack (false);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_extension_promotion (Ctx c,
                                                  int num_extensions = 0,
                                                  bool shared_subtables = false,
                                                  bool version_1_2 = false)
    {
      int num_lookups = 5;
      int num_subtables = num_lookups * 2;
      int[] lookups = new int[num_lookups];
      int[] subtables = new int[num_subtables];
      int[] extensions = new int[num_subtables];
    
      byte[] large_string = Str (60000, 'a');
      c.start_serialize ();
    
    
      for (int i = num_subtables - 1; i >= 0; i--)
        subtables[i] = add_object(large_string, 15000 + i, c);
    
      for (int i = num_subtables - 1;
           i >= (num_lookups - num_extensions) * 2;
           i--)
      {
        extensions[i] = add_extension (subtables[i], 5, c);
      }
    
      for (int i = num_lookups - 1; i >= 0; i--)
      {
        bool is_ext = (i >= (num_lookups - num_extensions));
    
        start_lookup (is_ext ? (byte) 7 : (byte) 5,
                      shared_subtables && i > 2 ? 3 : 2,
                      c);
    
        if (is_ext) {
          if (shared_subtables && i > 2) {
            add_offset (extensions[i * 2 - 1], c);
          }
          add_offset (extensions[i * 2], c);
          add_offset (extensions[i * 2 + 1], c);
        } else {
          if (shared_subtables && i > 2) {
            add_offset (subtables[i * 2 - 1], c);
          }
          add_offset (subtables[i * 2], c);
          add_offset (subtables[i * 2 + 1], c);
        }
    
        lookups[i] = finish_lookup (c);
      }
    
      int lookup_list = version_1_2
                             ? add_lookup_list_1_2 (lookups, num_lookups, c)
                             : add_lookup_list (lookups, num_lookups, c);
    
      if (version_1_2)
        add_gsubgpos_header_1_2 (lookup_list, c);
      else
        add_gsubgpos_header (lookup_list, c);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_large_pair_pos_1 (int num_pair_pos_1, int num_pair_set, Ctx c,
                                               bool as_extension = false)
    {
      byte[] large_string = Str (60000, 'a');
      c.start_serialize ();
    
      int total_pair_set = num_pair_pos_1 * num_pair_set;
      int[] pair_set = new int[total_pair_set];
      int[] coverage = new int[num_pair_pos_1];
      int[] pair_pos_1 = new int[num_pair_pos_1];
    
      for (int i = num_pair_pos_1 - 1; i >= 0; i--)
      {
        for (int j = (i + 1) * num_pair_set - 1; j >= i * num_pair_set; j--)
          pair_set[j] = add_object (large_string, 30000 + j, c);
    
        coverage[i] = add_coverage (i * num_pair_set,
                                    (i + 1) * num_pair_set - 1, c);
    
        pair_pos_1[i] = add_pair_pos_1 (pair_set.AsSpan(i * num_pair_set),
                                        num_pair_set,
                                        coverage[i],
                                        c);
      }
    
      int pair_pos_2 = add_object (large_string, 200, c);
    
      if (as_extension) {
        pair_pos_2 = add_extension (pair_pos_2, 2, c);
        for (int i = num_pair_pos_1 - 1; i >= 0; i--)
          pair_pos_1[i] = add_extension (pair_pos_1[i], 2, c);
      }
    
      start_lookup (as_extension ? 9 : 2, 1 + num_pair_pos_1, c);
    
      for (int i = 0; i < num_pair_pos_1; i++)
        add_offset (pair_pos_1[i], c);
      add_offset (pair_pos_2, c);
    
      int lookup = finish_lookup (c);
    
      int lookup_list = add_lookup_list (lookup, 1, c);
    
      add_gsubgpos_header (lookup_list, c);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_large_pair_pos_2 (int num_pair_pos_2, int num_class_1, int num_class_2, Ctx c,
                                               bool as_extension = false,
                                               bool with_device_tables = false,
                                               bool extra_table = true)
    {
      byte[] large_string = Str (100000, 'a');
      c.start_serialize ();
    
      int[] coverage = new int[num_pair_pos_2];
      int[] class_def_1 = new int[num_pair_pos_2];
      int[] class_def_2 = new int[num_pair_pos_2];
      int[] pair_pos_2 = new int[num_pair_pos_2];
    
      int[] device_tables = new int[num_pair_pos_2 * num_class_1 * num_class_2];
    
      // Total glyphs = num_class_1 * num_pair_pos_2
      for (int i = num_pair_pos_2 - 1; i >= 0; i--)
      {
        int start_glyph = 5 + i * num_class_1;
        if (num_class_2 >= num_class_1)
        {
          class_def_2[i] = add_class_def (11,
                                          10 + num_class_2, c);
          class_def_1[i] = add_class_def (start_glyph + 1,
                                          start_glyph + num_class_1,
                                          c);
        } else {
          class_def_1[i] = add_class_def (start_glyph + 1,
                                          start_glyph + num_class_1,
                                          c);
          class_def_2[i] = add_class_def (11,
                                          10 + num_class_2, c);
        }
    
        coverage[i] = add_coverage (start_glyph,
                                    start_glyph + num_class_1 - 1,
                                    c);
    
        if (with_device_tables)
        {
          for(int j = (i + 1) * num_class_1 * num_class_2 - 1;
              j >= i * num_class_1 * num_class_2;
              j--)
          {
            byte[] table = [
              (byte) ((j >> 8) & 0xFF),
              (byte) (j & 0xFF),
            ];
            device_tables[j] = add_object (table, 2, c);
          }
        }
    
        pair_pos_2[i] = add_pair_pos_2 (1 + i * num_class_1,
                                        coverage[i],
                                        class_def_1[i], num_class_1,
                                        class_def_2[i], num_class_2,
                                        with_device_tables ? device_tables : null,
                                    i * num_class_1 * num_class_2,
                                        c);
      }
    
    
      int pair_pos_1 = 0;
      if (extra_table) pair_pos_1 = add_object (large_string, 100000, c);
    
      if (as_extension) {
        for (int i = num_pair_pos_2 - 1; i >= 0; i--)
          pair_pos_2[i] = add_extension (pair_pos_2[i], 2, c);
    
        if (extra_table)
          pair_pos_1 = add_extension (pair_pos_1, 2, c);
      }
    
      start_lookup (as_extension ? 9 : 2, 1 + num_pair_pos_2, c);
    
      if (extra_table)
        add_offset (pair_pos_1, c);
    
      for (int i = 0; i < num_pair_pos_2; i++)
        add_offset (pair_pos_2[i], c);
    
      int lookup = finish_lookup (c);
    
      int lookup_list = add_lookup_list (lookup, 1, c);
    
      add_gsubgpos_header (lookup_list, c);
    
      c.end_serialize();
    
    }
    
    private static void
    populate_serializer_with_large_mark_base_pos_1 (int mark_count, int class_count, int base_count, int table_count, Ctx c)
    {
      c.start_serialize ();
    
      MarkBasePosBuffers buffers = new (mark_count, class_count, base_count, table_count, c);
    
      int[] mark_base_pos = new int[table_count];
      for (int i = 0; i < table_count; i++)
        mark_base_pos[i] = buffers.create_mark_base_pos_1 (i, c);
    
      for (int i = 0; i < table_count; i++)
        mark_base_pos[i] = add_extension (mark_base_pos[i], 4, c);
    
      start_lookup (9, table_count, c);
    
      for (int i = 0; i < table_count; i++)
        add_offset (mark_base_pos[i], c);
    
      int lookup = finish_lookup (c);
    
      int lookup_list = add_lookup_list (lookup, 1, c);
    
      add_gsubgpos_header (lookup_list, c);
    
      c.end_serialize();
    }
    
    private static void populate_serializer_with_large_ligsubst (int LigSubstCount, int LigaSetCount, int LigaPerSetCount, int LigaSize, Ctx c,
                                                        bool sequential_liga_sets,
                                                        bool shared,
                                                        Span<int> liga_subst_id,
                                                        bool unique_lig_str = false)
    {
      char ch = 'a';
    
      int[] liga = new int[LigaSetCount * LigaPerSetCount];
      int[] liga_set = new int[LigaSetCount];
      for (int l = 0; l < LigSubstCount; l++) {
        int coverage_start = 0;
        int coverage_end = LigaSetCount - 1;
        if (sequential_liga_sets) {
          coverage_start = l * LigaSetCount;
          coverage_end = (l + 1) * LigaSetCount - 1;
        }
        int coverage = add_coverage(coverage_start, coverage_end, c, shared);
    
        for (int i = 0; i < LigaSetCount; i++) {
          for (int j = 0; j < LigaPerSetCount; j++)
          {
            byte[] large_string = Str (100000, ch);
            start_object (large_string, LigaSize, c);
            if (unique_lig_str)
              ch = (char) (ch + 1);
            add_virtual_offset(coverage, c);
            liga[i * LigaPerSetCount + j] = c.pop_pack (shared);
          }
    
          add_liga_set_header(LigaPerSetCount, c);
          add_virtual_offset(coverage, c);
          for (int j = 0; j < LigaPerSetCount; j++)
          {
            add_offset(liga[i * LigaPerSetCount + j], c);
          }
    
          liga_set[i] = c.pop_pack(shared);
        }
    
        add_liga_header(coverage, LigaSetCount, c);
        for (int i = 0; i < LigaSetCount; i++)
        {
          add_offset(liga_set[i], c);
        }
    
        liga_subst_id[l] = c.pop_pack(shared);
      }
    
      for (int l = 0; l < LigSubstCount; l++) {
        liga_subst_id[l] = add_extension(liga_subst_id[l], 4, c);
      }
    }
    
    private static void
    populate_serializer_with_large_liga (int liga_subst_count, int liga_set_count, int liga_per_set_count, int liga_size, Ctx c, bool sequential_liga_sets)
    {
      c.start_serialize ();
    
      int[] liga_subst = new int[liga_subst_count];
      populate_serializer_with_large_ligsubst (liga_subst_count, liga_set_count, liga_per_set_count, liga_size, c, sequential_liga_sets, false, liga_subst);
    
      start_lookup (7, liga_subst_count, c);
      for (int l = 0; l < liga_subst_count; l++) {
        add_offset(liga_subst[l], c);
      }
    
      int lookup = finish_lookup (c);
    
      int lookup_list = add_lookup_list (lookup, 1, c);
    
      add_gsubgpos_header (lookup_list, c);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_large_liga_overlapping_clone_result (Ctx c)
    {
      byte[] large_string = Str (100000, 'a');
      c.start_serialize ();
    
      int liga_size = 30000;
    
      int[] liga = new int[6];
      int[] liga_subst = new int[3];
      int[] liga_set = new int[2];
    
      // LigaSubst 3
      int coverage = add_coverage(1, 1, c);
      for (int i = 1; i >= 0; i--) {
        start_object (large_string, liga_size, c);
        add_virtual_offset(coverage, c);
        liga[i] = c.pop_pack (false);
      }
    
      add_liga_set_header(2, c);
      add_virtual_offset(coverage, c);
      for (int i = 0; i < 2; i++)
        add_offset(liga[i], c);
      liga_set[0] = c.pop_pack(false);
    
      add_liga_header(coverage, 1, c);
      add_offset(liga_set[0], c);
      liga_subst[2] = c.pop_pack(false);
    
      // LigaSubst 2
      coverage = add_coverage(0, 1, c);
      for (int i = 1; i >= 0; i--) {
        start_object (large_string, liga_size, c);
        add_virtual_offset(coverage, c);
        liga[i] = c.pop_pack (false);
      }
    
      add_liga_set_header(1, c);
      add_virtual_offset(coverage, c);
      add_offset(liga[1], c);
      liga_set[1] = c.pop_pack(false);
    
      add_liga_set_header(1, c);
      add_virtual_offset(coverage, c);
      add_offset(liga[0], c);
      liga_set[0] = c.pop_pack(false);
    
      add_liga_header(coverage, 2, c);
      add_offset(liga_set[0], c);
      add_offset(liga_set[1], c);
      liga_subst[1] = c.pop_pack(false);
    
      // LigaSubst 1
      coverage = add_coverage(0, 0, c);
      for (int i = 1; i >= 0; i--) {
        start_object (large_string, liga_size, c);
        add_virtual_offset(coverage, c);
        liga[i] = c.pop_pack (false);
      }
    
      add_liga_set_header(2, c);
      add_virtual_offset(coverage, c);
      for (int i = 0; i < 2; i++)
        add_offset(liga[i], c);
      liga_set[0] = c.pop_pack(false);
    
      add_liga_header(coverage, 1, c);
      add_offset(liga_set[0], c);
      liga_subst[0] = c.pop_pack(false);
    
      for (int l = 2; l >= 0; l--) {
        liga_subst[l] = add_extension(liga_subst[l], 4, c);
      }
    
      start_lookup (7, 3, c);
      for (int l = 0; l < 3; l++) {
        add_offset(liga_subst[l], c);
      }
    
      int lookup = finish_lookup (c);
    
      int lookup_list = add_lookup_list (lookup, 1, c);
    
      add_gsubgpos_header (lookup_list, c);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_liga_shared_liga_set (Ctx c)
    {
      // One LigatureSubst whose two coverage entries point at the same LigatureSet,
      // as produced by the subsetter when two first glyphs have identical ligature lists.
      byte[] large_string = Str (100000, 'a');
      c.start_serialize ();
    
      int liga_size = 30000;
    
      int[] liga = new int[3];
    
      int coverage = add_coverage(0, 1, c);
      for (int i = 2; i >= 0; i--) {
        start_object (large_string, liga_size, c);
        add_virtual_offset(coverage, c);
        liga[i] = c.pop_pack (false);
      }
    
      add_liga_set_header(3, c);
      add_virtual_offset(coverage, c);
      for (int i = 0; i < 3; i++)
        add_offset(liga[i], c);
      int liga_set = c.pop_pack(false);
    
      add_liga_header(coverage, 2, c);
      add_offset(liga_set, c);
      add_offset(liga_set, c);
      int liga_subst = c.pop_pack(false);
    
      liga_subst = add_extension(liga_subst, 4, c);
    
      start_lookup (7, 1, c);
      add_offset(liga_subst, c);
    
      int lookup = finish_lookup (c);
    
      int lookup_list = add_lookup_list (lookup, 1, c);
    
      add_gsubgpos_header (lookup_list, c);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_liga_shared_liga_set_result (Ctx c)
    {
      // Ligatures are numbered per coverage entry, [0, 3) for glyph 0 and [3, 6) for
      // glyph 1, and the split points are at 2 and 4. Both glyphs must keep all three
      // ligatures across the resulting subtables.
      byte[] large_string = Str (100000, 'a');
      c.start_serialize ();
    
      int liga_size = 30000;
    
      int[] liga = new int[3];
      int[] liga_subst = new int[3];
      int[] liga_set = new int[2];
    
      // LigaSubst 3: glyph 1, ligas 1 and 2
      int coverage = add_coverage(1, 1, c);
      for (int i = 2; i >= 1; i--) {
        start_object (large_string, liga_size, c);
        add_virtual_offset(coverage, c);
        liga[i] = c.pop_pack (false);
      }
    
      add_liga_set_header(2, c);
      add_virtual_offset(coverage, c);
      for (int i = 1; i < 3; i++)
        add_offset(liga[i], c);
      liga_set[0] = c.pop_pack(false);
    
      add_liga_header(coverage, 1, c);
      add_offset(liga_set[0], c);
      liga_subst[2] = c.pop_pack(false);
    
      // LigaSubst 2: glyph 0 liga 2, glyph 1 liga 0
      coverage = add_coverage(0, 1, c);
      start_object (large_string, liga_size, c);
      add_virtual_offset(coverage, c);
      liga[0] = c.pop_pack (false);
    
      add_liga_set_header(1, c);
      add_virtual_offset(coverage, c);
      add_offset(liga[0], c);
      liga_set[1] = c.pop_pack(false);
    
      add_liga_set_header(1, c);
      add_virtual_offset(coverage, c);
      add_offset(liga[2], c);
      liga_set[0] = c.pop_pack(false);
    
      add_liga_header(coverage, 2, c);
      add_offset(liga_set[0], c);
      add_offset(liga_set[1], c);
      liga_subst[1] = c.pop_pack(false);
    
      // LigaSubst 1: glyph 0, ligas 0 and 1
      coverage = add_coverage(0, 0, c);
    
      add_liga_set_header(2, c);
      add_virtual_offset(coverage, c);
      for (int i = 0; i < 2; i++)
        add_offset(liga[i], c);
      liga_set[0] = c.pop_pack(false);
    
      add_liga_header(coverage, 1, c);
      add_offset(liga_set[0], c);
      liga_subst[0] = c.pop_pack(false);
    
      for (int l = 2; l >= 0; l--) {
        liga_subst[l] = add_extension(liga_subst[l], 4, c);
      }
    
      start_lookup (7, 3, c);
      for (int l = 0; l < 3; l++) {
        add_offset(liga_subst[l], c);
      }
    
      int lookup = finish_lookup (c);
    
      int lookup_list = add_lookup_list (lookup, 1, c);
    
      add_gsubgpos_header (lookup_list, c);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_large_liga_null_offsets (Ctx c, bool split)
    {
      byte[] large_string = Str (100000, 'a');
      c.start_serialize ();
    
      int liga_size = 30000;
      byte[] null_offsets = new byte[6];
    
      int[] liga = new int[3];
      int[] liga_subst = new int[2];
      int[] liga_set = new int[2];
      int liga_subst_count = split ? 2 : 1;
      int coverage;
    
      if (split) {
        // LigaSubst 2
        coverage = add_coverage(1, 1, c);
        start_object (large_string, liga_size, c);
        add_virtual_offset(coverage, c);
        liga[2] = c.pop_pack (false);
    
        add_liga_set_header(1, c);
        add_virtual_offset(coverage, c);
        add_offset(liga[2], c);
        liga_set[0] = c.pop_pack(false);
    
        add_liga_header(coverage, 1, c);
        add_offset(liga_set[0], c);
        liga_subst[1] = c.pop_pack(false);
      }
    
      // LigaSubst 1
      coverage = add_coverage(0, 1, c);
      for (int i = split ? 1 : 2; i >= 0; i--) {
        start_object (large_string, liga_size, c);
        add_virtual_offset(coverage, c);
        liga[i] = c.pop_pack (false);
      }
    
      add_liga_set_header(split ? 1 : 2, c);
      add_virtual_offset(coverage, c);
      add_offset(liga[1], c);
      if (!split)
        add_offset(liga[2], c);
      liga_set[1] = c.pop_pack(false);
    
      // One liga followed by three null offsets.
      add_liga_set_header(4, c);
      add_virtual_offset(coverage, c);
      add_offset(liga[0], c);
      extend(null_offsets, 6, c);
      liga_set[0] = c.pop_pack(false);
    
      add_liga_header(coverage, 2, c);
      add_offset(liga_set[0], c);
      add_offset(liga_set[1], c);
      liga_subst[0] = c.pop_pack(false);
    
      for (int l = liga_subst_count - 1; l >= 0; l--) {
        liga_subst[l] = add_extension(liga_subst[l], 4, c);
      }
    
      start_lookup (7, liga_subst_count, c);
      for (int l = 0; l < liga_subst_count; l++) {
        add_offset(liga_subst[l], c);
      }
    
      int lookup = finish_lookup (c);
    
      int lookup_list = add_lookup_list (lookup, 1, c);
    
      add_gsubgpos_header (lookup_list, c);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_shared_large_liga (int liga_subst_count, int liga_set_count, int liga_per_set_count, int liga_size, Ctx c, bool sequential_liga_sets)
    {
      c.start_serialize ();
    
      int[] lookups = new int[2];
      // Lookup
      // LigSubst: shared with another Lookup table, needs splitting
      int[] liga_subst_idx = new int[liga_subst_count];
      populate_serializer_with_large_ligsubst (liga_subst_count, liga_set_count, liga_per_set_count, liga_size, c, sequential_liga_sets, true, liga_subst_idx, true);
    
      start_lookup (7, liga_subst_count, c);
      for (int l = 0; l < liga_subst_count; l++) {
        add_offset(liga_subst_idx[l], c);
      }
    
      lookups[0] = finish_lookup (c);
    
      // Lookup with 2 LigSubst tables
      int[] liga_subst = new int[liga_subst_count + 1];
      // LigSubst: small one, not shared, no split
      populate_serializer_with_large_ligsubst (1, 1, 1, 10, c, sequential_liga_sets, false, liga_subst);
    
      // LigSubst: shared, needs splitting
      populate_serializer_with_large_ligsubst (liga_subst_count, liga_set_count, liga_per_set_count, liga_size, c, sequential_liga_sets, true, liga_subst.AsSpan(1), true);
    
      start_lookup (7, liga_subst_count + 1, c);
      for (int l = 0; l <= liga_subst_count; l++) {
        add_offset(liga_subst[l], c);
      }
    
      lookups[1] = finish_lookup (c);
    
      int lookup_list = add_lookup_list (lookups, 2, c);
      add_gsubgpos_header (lookup_list, c);
    
      c.end_serialize();
    }
    
    private static void
    populate_serializer_with_liga_shared_coverage (int liga_subst_count, int liga_set_count, int liga_per_set_count, int liga_size, Ctx c)
    {
      c.start_serialize ();
    
      int[] liga_subst = new int[liga_subst_count + 1];
      // LigSubst: small one, no split, coverage shared
      populate_serializer_with_large_ligsubst (1, 6, 2, 10, c, true, true, liga_subst, true);
    
      // LigSubst: shared coverage, needs splitting
      populate_serializer_with_large_ligsubst (liga_subst_count, liga_set_count, liga_per_set_count, liga_size, c, true, true, liga_subst.AsSpan(1), true);
    
      start_lookup (7, liga_subst_count + 1, c);
      for (int l = 0; l <= liga_subst_count; l++) {
        add_offset(liga_subst[l], c);
      }
    
      int lookup = finish_lookup (c);
    
      int lookup_list = add_lookup_list (lookup, 1, c);
      add_gsubgpos_header (lookup_list, c);
    
      c.end_serialize();
    }
    
    
    
    
    
    
    
    
    
    
    
    
    
    [Fact]
    public void test_resolve_overflows_via_space_assignment ()
    {
      int buffer_size = 160000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_spaces (c, true);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_spaces (e, false);
    
      run_resolve_overflow_test ("test_resolve_overflows_via_space_assignment",
                                 c,
                                 e);
    
    }
    
    
    [Fact]
    public void test_resolve_overflows_via_isolation_with_recursive_duplication ()
    {
      int buffer_size = 160000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_isolation_overflow_complex (c);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_isolation_overflow_complex_expected (e);
    
      run_resolve_overflow_test ("test_resolve_overflows_via_isolation_with_recursive_duplication",
                                 c,
                                 e);
    }
    
    [Fact]
    public void test_resolve_overflows_via_isolating_16bit_space ()
    {
      int buffer_size = 160000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_spaces_16bit_connection (c);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_spaces_16bit_connection_expected (e);
    
      run_resolve_overflow_test ("test_resolve_overflows_via_isolating_16bit_space",
                                 c,
                                 e);
    
    }
    
    [Fact]
    public void test_resolve_overflows_via_isolating_16bit_space_2 ()
    {
      int buffer_size = 160000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_short_and_wide_subgraph_root (c);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_short_and_wide_subgraph_root_expected (e);
    
      run_resolve_overflow_test ("test_resolve_overflows_via_isolating_16bit_space_2",
                                 c,
                                 e);
    
    }
    
    
    
    [Fact]
    public void test_resolve_with_extension_promotion ()
    {
      int buffer_size = 200000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_extension_promotion (c);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_extension_promotion (e, 3);
    
      run_resolve_overflow_test ("test_resolve_with_extension_promotion",
                                 c,
                                 e,
                                 20,
                                 true);
    }
    
    [Fact]
    public void test_resolve_with_shared_extension_promotion ()
    {
      int buffer_size = 200000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_extension_promotion (c, 0, true);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_extension_promotion (e, 3, true);
    
      run_resolve_overflow_test ("test_resolve_with_extension_promotion",
                                 c,
                                 e,
                                 20,
                                 true);
    }
    
    [Fact]
    public void test_resolve_with_extension_promotion_1_2 ()
    {
      int buffer_size = 200000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_extension_promotion (c, 0, false, true);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_extension_promotion (e, 3, false, true);
    
      run_resolve_overflow_test ("test_resolve_with_extension_promotion_1_2",
                                 c,
                                 e,
                                 20,
                                 true);
    }
    
    
    [Fact]
    public void test_resolve_with_basic_pair_pos_1_split ()
    {
      int buffer_size = 200000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_large_pair_pos_1 (1, 4, c);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_large_pair_pos_1 (2, 2, e, true);
    
      run_resolve_overflow_test ("test_resolve_with_basic_pair_pos_1_split",
                                 c,
                                 e,
                                 20,
                                 true,
                                 Tag("GPOS"));
    }
    
    [Fact]
    public void test_resolve_with_extension_pair_pos_1_split ()
    {
      int buffer_size = 200000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_large_pair_pos_1 (1, 4, c, true);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_large_pair_pos_1 (2, 2, e, true);
    
      run_resolve_overflow_test ("test_resolve_with_extension_pair_pos_1_split",
                                 c,
                                 e,
                                 20,
                                 true,
                                 Tag("GPOS"));
    }
    
    
    [Fact]
    public void test_resolve_with_basic_pair_pos_2_split ()
    {
      int buffer_size = 300000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_large_pair_pos_2 (1, 4, 3000, c);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_large_pair_pos_2 (2, 2, 3000, e, true);
    
      run_resolve_overflow_test ("test_resolve_with_basic_pair_pos_2_split",
                                 c,
                                 e,
                                 20,
                                 true,
                                 Tag("GPOS"));
    }
    
    [Fact]
    public void test_resolve_with_close_to_limit_pair_pos_2_split ()
    {
      int buffer_size = 300000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_large_pair_pos_2 (1, 1636, 10, c, true, false, false);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_large_pair_pos_2 (2, 818, 10, e, true, false, false);
    
      run_resolve_overflow_test ("test_resolve_with_close_to_limit_pair_pos_2_split",
                                 c,
                                 e,
                                 20,
                                 true,
                                 Tag("GPOS"));
    }
    
    [Fact]
    public void test_resolve_with_pair_pos_2_split_with_device_tables ()
    {
      int buffer_size = 300000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_large_pair_pos_2 (1, 4, 2000, c, false, true);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_large_pair_pos_2 (2, 2, 2000, e, true, true);
    
      run_resolve_overflow_test ("test_resolve_with_pair_pos_2_split_with_device_tables",
                                 c,
                                 e,
                                 20,
                                 true,
                                 Tag("GPOS"));
    }
    
    [Fact]
    public void test_resolve_with_basic_mark_base_pos_1_split ()
    {
      int buffer_size = 200000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_large_mark_base_pos_1 (40, 10, 110, 1, c);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_large_mark_base_pos_1 (40, 10, 110, 2, e);
    
      run_resolve_overflow_test ("test_resolve_with_basic_mark_base_pos_1_split",
                                 c,
                                 e,
                                 20,
                                 true,
                                 Tag("GPOS"));
    }
    
    [Fact]
    public void test_resolve_with_basic_liga_split ()
    {
      int buffer_size = 200000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_large_liga (1, 1, 2, 40000, c, false);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_large_liga (2, 1, 1, 40000, e, false);
    
      run_resolve_overflow_test ("test_resolve_with_basic_liga_split",
                                 c,
                                 e,
                                 20,
                                 true,
                                 Tag("GSUB"));
    }
    
    [Fact]
    public void test_resolve_with_liga_split_move ()
    {
      int buffer_size = 400000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_large_liga (1, 6, 2, 16000, c, true);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_large_liga (3, 2, 2, 16000, e, true);
    
      run_resolve_overflow_test ("test_resolve_with_liga_split_move",
                                 c,
                                 e,
                                 20,
                                 true,
                                 Tag("GSUB"));
    }
    
    [Fact]
    public void test_resolve_with_liga_split_overlapping_clone ()
    {
      int buffer_size = 400000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_large_liga (1, 2, 3, 30000, c, true);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_large_liga_overlapping_clone_result (e);
    
      run_resolve_overflow_test ("test_resolve_with_liga_split_overlapping_clone",
                                 c,
                                 e,
                                 20,
                                 true,
                                 Tag("GSUB"));
    }
    
    [Fact]
    public void test_resolve_with_liga_split_null_offsets ()
    {
      int buffer_size = 400000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_large_liga_null_offsets(c, false);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_large_liga_null_offsets(e, true);
    
      run_resolve_overflow_test ("test_resolve_with_liga_split_null_offsets",
                                 c,
                                 e,
                                 20,
                                 true,
                                 Tag("GSUB"));
    }
    
    [Fact]
    public void test_resolve_with_liga_split_shared_liga_set ()
    {
      int buffer_size = 400000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_liga_shared_liga_set (c);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_liga_shared_liga_set_result (e);
    
      run_resolve_overflow_test ("test_resolve_with_liga_split_shared_liga_set",
                                 c,
                                 e,
                                 20,
                                 true,
                                 Tag("GSUB"));
    }
    
    
    
    
    [Fact]
    public void test_resolve_with_liga_split_shared_table ()
    {
      int buffer_size = 400000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_shared_large_liga (1, 6, 2, 16000, c, true);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_shared_large_liga (3, 2, 2, 16000, e, true);
    
      run_resolve_overflow_test ("test_resolve_with_liga_split_shared_table",
                                 c,
                                 e,
                                 20,
                                 true,
                                 Tag("GSUB"));
    }
    
    [Fact]
    public void test_resolve_with_liga_split_shared_coverage ()
    {
      int buffer_size = 400000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_liga_shared_coverage (1, 6, 2, 16000, c);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_liga_shared_coverage (3, 2, 2, 16000, e);
    
      run_resolve_overflow_test ("test_resolve_with_liga_split_shared_coverage",
                                 c,
                                 e,
                                 20,
                                 true,
                                 Tag("GSUB"));
    }
    
    [Fact]
    public void test_resolve_overflows_via_splitting_spaces ()
    {
      int buffer_size = 160000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_split_spaces (c);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_split_spaces_expected (e);
    
      run_resolve_overflow_test ("test_resolve_overflows_via_splitting_spaces",
                                 c,
                                 e,
                                 1);
    
    
    }
    
    [Fact]
    public void test_resolve_overflows_via_splitting_spaces_2 ()
    {
      int buffer_size = 160000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_split_spaces_2 (c);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_split_spaces_expected_2 (e);
    
      run_resolve_overflow_test ("test_resolve_overflows_via_splitting_spaces_2",
                                 c,
                                 e,
                                 1);
    }
    
    [Fact]
    public void test_resolve_overflows_via_priority ()
    {
      int buffer_size = 160000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_priority_overflow (c);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_priority_overflow_expected (e);
    
      run_resolve_overflow_test ("test_resolve_overflows_via_priority",
                                 c,
                                 e,
                                 3);
    }
    
    
    
    
    
    [Fact]
    public void test_repack_last ()
    {
      int buffer_size = 200000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_with_repack_last (c, true);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_with_repack_last (e, false);
    
      run_resolve_overflow_test ("test_repack_last",
                                 c,
                                 e,
                                 20,
                                 false,
                                 Tag("abcd"),
                                 true);
    
    }
    
    [Fact]
    public void test_dont_duplicate_virtual ()
    {
      int buffer_size = 200000;
      Ctx c = new ((int) buffer_size);
      populate_serializer_virtual (c, true);
    
      Ctx e = new ((int) buffer_size);
      populate_serializer_virtual (e, false);
    
      run_resolve_overflow_test ("test_dont_duplicate_virtual",
                                 c,
                                 e,
                                 20,
                                 false,
                                 Tag("abcd"),
                                 true);
    
    }
    
    
    
    
    
    
    
    
    
    
    
    
    
    // TODO(garretrieger): update will_overflow tests to check the overflows array.
    // TODO(garretrieger): add tests for priority raising.
    
    // ---- tests on the graph itself ----

    private static uint U(int id) => (uint)id;

    private static Dictionary<int, uint> PosMap(Graph g, uint node) => g.Vertices[(int)node].PositionToIndexMap();

    private static Repacker.GsubGposContext Context(string tag, Graph g)
    {
        Repacker.GsubGposContext? context = Repacker.GsubGposContext.Create(Tag(tag), g);
        Assert.NotNull(context);
        return context;
    }

    [Fact]
    public void test_sort_shortest()
    {
        Ctx a = new(100), e = new(100);
        populate_serializer_complex_2(a);
        Graph graph = G(a);
        graph.SortShortestDistance();
        graph.Normalize();

        e.start_serialize();
        int jkl = add_object("jkl", 3, e);
        start_object("ghi", 3, e);
        add_offset(jkl, e);
        int ghi = e.pop_pack(false);
        start_object("def", 3, e);
        add_offset(ghi, e);
        int def = e.pop_pack(false);
        int mn = add_object("mn", 2, e);
        start_object("abc", 3, e);
        add_offset(def, e);
        add_offset(jkl, e);
        add_offset(mn, e);
        e.pop_pack(false);
        e.end_serialize();

        Graph expected = G(e);
        expected.Normalize();
        Assert.True(expected.StructurallyEquals(graph));
    }

    [Fact]
    public void test_unshare_children()
    {
        Ctx c = new(200);
        c.start_serialize();
        int coverage = add_object("coverage", 8, c);
        start_object("child", 5, c);
        for (int i = 0; i < 3; i++) add_virtual_offset(coverage, c);
        int child = c.pop_pack(false);
        start_object("", 0, c);
        add_offset(child, c);
        int other_parent = c.pop_pack(false);
        start_object("", 0, c);
        add_offset(child, c); // excluded prefix link
        add_offset(child, c);
        add_offset(child, c);
        add_offset(other_parent, c);
        c.pop_pack(false);
        c.end_serialize();

        Graph graph = G(c);
        uint parent = graph.RootIdx;
        Dictionary<int, uint> before = PosMap(graph, parent);
        uint childIdx = before[0];
        uint otherParent = before[6];
        uint coverageIdx = (uint)graph.Vertices[(int)childIdx].VirtualLinks[0].ObjIdx;
        Assert.Equal(3u, graph.Vertices[(int)coverageIdx].IncomingEdges);

        // Also exercise unsorted links: prefix aliases must be protected regardless of their position in the link vector.
        List<SerializeLink> links = graph.Vertices[(int)parent].RealLinks;
        (links[0], links[2]) = (links[2], links[0]);
        graph.UnshareDuplicateChildren(parent, 2);
        Dictionary<int, uint> after = PosMap(graph, parent);
        Assert.Equal(childIdx, after[0]);
        Assert.Equal(childIdx, (uint)graph.Vertices[(int)otherParent].RealLinks[0].ObjIdx);
        for (int pos = 2; pos <= 4; pos += 2)
        {
            uint clone = after[pos];
            Assert.NotEqual(childIdx, clone);
            Assert.NotSame(graph.Vertices[(int)childIdx].Data, graph.Vertices[(int)clone].Data);
            Assert.Equal(1u, graph.Vertices[(int)clone].IncomingEdges);
            Assert.Single(graph.Vertices[(int)clone].VirtualLinks);
        }
        Assert.NotEqual(after[2], after[4]);
        Assert.Single(graph.Vertices[(int)childIdx].VirtualLinks);
        Assert.Equal(3u, graph.Vertices[(int)coverageIdx].IncomingEdges);
        graph.IsFullyConnected();
    }

    [Fact]
    public void test_duplicate_leaf()
    {
        Ctx a = new(100), e = new(100);
        populate_serializer_complex_2(a);
        Graph graph = G(a);
        Assert.NotEqual(Invalid, graph.Duplicate(4, 1, false));
        graph.Normalize();

        e.start_serialize();
        int mn = add_object("mn", 2, e);
        int jkl_2 = add_object("jkl", 3, e);
        start_object("ghi", 3, e);
        add_offset(jkl_2, e);
        int ghi = e.pop_pack(false);
        start_object("def", 3, e);
        add_offset(ghi, e);
        int def = e.pop_pack(false);
        int jkl_1 = add_object("jkl", 3, e);
        start_object("abc", 3, e);
        add_offset(def, e);
        add_offset(jkl_1, e);
        add_offset(mn, e);
        e.pop_pack(false);

        Graph expected = G(e);
        expected.Normalize();
        Assert.True(expected.StructurallyEquals(graph));
    }

    private static void AssertObject(Graph g, int index, string head, params int[] links)
    {
        Repacker.Vertex v = g.Vertices[index];
        Assert.Equal(head, Encoding.Latin1.GetString(v.Data, 0, head.Length));
        Assert.Equal(links, v.RealLinks.Select(static l => l.ObjIdx));
    }

    [Fact]
    public void test_duplicate_interior()
    {
        Ctx c = new(100);
        populate_serializer_complex_3(c);
        Graph graph = G(c);
        Assert.NotEqual(Invalid, graph.Duplicate(3, 2, false));

        AssertObject(graph, 6, "jkl", 0);
        AssertObject(graph, 5, "abc", 4, 2, 1);
        AssertObject(graph, 4, "def", 3);
        AssertObject(graph, 3, "ghi", 6);
        AssertObject(graph, 2, "jkl", 0);
        AssertObject(graph, 1, "mn");
        AssertObject(graph, 0, "opqrst");
    }

    [Fact]
    public void test_serialize()
    {
        Ctx c1 = new(100);
        populate_serializer_simple(c1);
        byte[] expected = c1.copy_bytes();
        Graph graph = G(c1);
        byte[]? actual = graph.Serialize();
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void test_will_overflow_1()
    {
        Ctx c = new(100);
        populate_serializer_complex_2(c);
        Assert.False(G(c).WillOverflow());
    }

    [Fact]
    public void test_will_overflow_2()
    {
        Ctx c = new(160000);
        populate_serializer_with_overflow(c);
        Assert.True(G(c).WillOverflow());
    }

    [Fact]
    public void test_will_overflow_3()
    {
        Ctx c = new(160000);
        populate_serializer_with_dedup_overflow(c);
        Assert.True(G(c).WillOverflow());
    }

    [Fact]
    public void test_will_overflow_records()
    {
        Ctx c = new(160000);
        byte[] large_string = Str(70000, 'a');
        c.start_serialize();
        int obj_leaf = add_object("d", 1, c);
        int obj_large = add_object(large_string, 70000, c);
        start_object("c", 1, c);
        add_offset(obj_leaf, c);
        add_offset(obj_leaf, c);
        int obj_c = c.pop_pack(false);
        start_object("b", 1, c);
        add_offset(obj_leaf, c);
        add_offset(obj_leaf, c);
        int obj_b = c.pop_pack(false);
        start_object("a", 1, c);
        add_offset(obj_b, c);
        add_offset(obj_c, c);
        add_offset(obj_large, c);
        c.pop_pack(false);
        c.end_serialize();

        Graph graph = G(c);
        // One record per overflowing (parent, child) pair, even if linked more than once.
        List<(uint Parent, uint Child)> overflows = [];
        Assert.True(graph.WillOverflow(overflows));
        Assert.Equal(2, overflows.Count);
        Assert.NotEqual(overflows[0].Parent, overflows[1].Parent);
        Assert.Equal(overflows[0].Child, overflows[1].Child);
    }

    private static byte[]? hb_resolve_overflows(Ctx c, uint tag, int max_rounds = 32) =>
        Repacker.ResolveOverflows(c.S.ObjectGraph, c.S.Buf, tag, max_rounds);

    [Fact]
    public void test_resolve_overflows_via_sort()
    {
        Ctx c = new(160000);
        populate_serializer_with_overflow(c);
        byte[]? result = hb_resolve_overflows(c, 0);
        Assert.NotNull(result);
        Assert.Equal(80000 + 3 + (3 * 2), result.Length);
    }

    [Fact]
    public void test_resolve_overflows_via_duplication()
    {
        Ctx c = new(160000);
        populate_serializer_with_dedup_overflow(c);
        byte[]? result = hb_resolve_overflows(c, 0);
        Assert.NotNull(result);
        Assert.Equal(10000 + (2 * 2) + 60000 + 2 + (3 * 2), result.Length);
    }

    [Fact]
    public void test_resolve_overflows_via_multiple_duplications()
    {
        Ctx c = new(300000);
        populate_serializer_with_multiple_dedup_overflow(c);
        Assert.NotNull(hb_resolve_overflows(c, 0, 5));
    }

    [Fact]
    public void test_resolve_overflows_via_isolation()
    {
        Ctx c = new(160000);
        populate_serializer_with_isolation_overflow(c);
        Assert.True(c.offset_overflow());
        byte[]? result = hb_resolve_overflows(c, Tag("GSUB"), 0);
        Assert.NotNull(result);
        Assert.Equal(1 + 10000 + 60000 + 1 + 1 + 4 + (3 * 2), result.Length);
    }

    [Fact]
    public void test_resolve_overflows_via_isolation_spaces()
    {
        Ctx c = new(160000);
        populate_serializer_with_isolation_overflow_spaces(c);
        Assert.True(c.offset_overflow());
        byte[]? result = hb_resolve_overflows(c, Tag("GSUB"), 0);
        Assert.NotNull(result);
        int expected_length = 3 + (2 * 60000); // objects
        expected_length += (2 * 4) + (2 * 2); // links
        Assert.Equal(expected_length, result.Length);
    }

    [Fact]
    public void test_resolve_mixed_overflows_via_isolation_spaces()
    {
        Ctx c = new(200000);
        populate_serializer_with_24_and_32_bit_offsets(c);
        Assert.True(c.offset_overflow());
        byte[]? result = hb_resolve_overflows(c, Tag("GSUB"), 0);
        Assert.NotNull(result);
        int expected_length = 7 + (4 * 40000);
        expected_length += (2 * 4) + (4 * 3) + (4 * 2);
        Assert.Equal(expected_length, result.Length);
    }

    [Fact]
    public void test_resolve_with_repeated_extension_promotion()
    {
        Ctx c = new(1000);
        c.start_serialize();
        int subtable = add_object("subt", 4, c);
        start_lookup(5, 2, c);
        add_offset(subtable, c);
        add_offset(subtable, c);
        int lookup = finish_lookup(c);
        int lookup_list = add_lookup_list(lookup, 1, c);
        add_gsubgpos_header(lookup_list, c);
        c.end_serialize();

        Graph graph = G(c);
        Repacker.GsubGposContext context = Context("GSUB", graph);
        Assert.Single(context.Lookups);
        uint lookup_index = context.Lookups.Min;
        context.MakeExtension(lookup_index);

        Repacker.Vertex lookup_vertex = graph.Vertices[(int)lookup_index];
        Assert.Equal(2, lookup_vertex.RealLinks.Count);
        uint extension_index = (uint)lookup_vertex.RealLinks[0].ObjIdx;
        Assert.Equal(extension_index, (uint)lookup_vertex.RealLinks[1].ObjIdx);

        uint promoted_subtable = graph.IndexForOffsetChecked(extension_index, 4);
        Assert.Equal(4, graph.Vertices[(int)promoted_subtable].TableSize);
        graph.UpdateParents();
        Assert.Equal(2u, graph.Vertices[(int)extension_index].IncomingEdges);
        Assert.Equal(1u, graph.Vertices[(int)promoted_subtable].IncomingEdges);
        Assert.NotNull(graph.Serialize());
    }

    private static void populate_serializer_with_shared_pair_pos_1(int num_pair_set, int num_shared, Ctx c)
    {
        c.start_serialize();
        int[] pair_set = new int[num_shared];
        for (int i = num_shared - 1; i >= 0; i--)
        {
            byte[] pair_set_table = [0, 1, 0, (byte)i];
            pair_set[i] = add_object(pair_set_table, 4, c);
        }
        int coverage = add_coverage(0, num_pair_set - 1, c);
        start_object([0, 1], 2, c);
        add_offset(coverage, c);
        extend([0, 0, 0, 0, (byte)(num_pair_set >> 8), (byte)num_pair_set], 6, c);
        for (int i = 0; i < num_pair_set; i++) add_offset(pair_set[i % num_shared], c);
        int pair_pos_1 = c.pop_pack(false);
        start_lookup(2, 1, c);
        add_offset(pair_pos_1, c);
        int lookup = finish_lookup(c);
        int lookup_list = add_lookup_list(lookup, 1, c);
        add_gsubgpos_header(lookup_list, c);
        c.end_serialize();
    }

    [Fact]
    public void test_resolve_with_shared_pair_set_pair_pos_1_split()
    {
        // A PairPosFormat1 whose offset array alone is over the 16 bit limit, so it has to be split, and whose
        // PairSets are all shared. Splitting must keep the PairSets in order and must not be quadratic.
        const int num_pair_set = 40000;
        const int num_shared = 4;
        Ctx c = new(200000);
        populate_serializer_with_shared_pair_pos_1(num_pair_set, num_shared, c);

        Graph graph = G(c);
        Repacker.GsubGposContext context = Context("GPOS", graph);
        Assert.Single(context.Lookups);
        uint lookup_index = context.Lookups.Min;
        Repacker.SplitSubtablesIfNeeded(context, lookup_index);

        Repacker.Vertex lookup_vertex = graph.Vertices[(int)lookup_index];
        int subtable_count = U16(lookup_vertex, 4);
        Assert.True(subtable_count > 1);
        Assert.Equal(subtable_count, lookup_vertex.RealLinks.Count);
        Dictionary<int, uint> subtables = lookup_vertex.PositionToIndexMap();

        int pair_set_count = 0;
        for (int i = 0; i < subtable_count; i++)
        {
            Assert.True(subtables.TryGetValue(6 + (2 * i), out uint subtable_index));
            Repacker.Vertex subtable_vertex = graph.Vertices[(int)subtable_index];
            Assert.True(subtable_vertex.TableSize >= 10);
            Assert.Equal(1, U16(subtable_vertex, 0)); // format
            int count = U16(subtable_vertex, 8); // pairSetCount
            Assert.True(count > 0);
            Assert.Equal(10 + (2 * count), subtable_vertex.TableSize);
            Assert.Equal(count + 1, subtable_vertex.RealLinks.Count); // coverage + one link per PairSet
            Dictionary<int, uint> pair_sets = subtable_vertex.PositionToIndexMap();
            Assert.True(pair_sets.ContainsKey(2)); // coverage
            for (int j = 0; j < count; j++)
            {
                Assert.True(pair_sets.TryGetValue(10 + (2 * j), out uint ps));
                Repacker.Vertex pair_set = graph.Vertices[(int)ps];
                Assert.Equal(4, pair_set.TableSize);
                Assert.Equal((byte)((pair_set_count + j) % num_shared), pair_set.Data[3]);
            }
            pair_set_count += count;
        }
        Assert.Equal(num_pair_set, pair_set_count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void test_resolve_with_liga_split_shared_run(bool large_first)
    {
        // A large ligature forces a split before or after a run of small sets. Two alternating shared sets check
        // both unsharing and the order of cached ids when moving the run or shrinking the retained subtable.
        const int num_sets = 4000;
        Ctx c = new(200000);
        c.start_serialize();
        int coverage = add_coverage(0, num_sets, c);
        byte[] large_liga = Str(65520, 'a');
        start_object(large_liga, large_liga.Length, c);
        add_virtual_offset(coverage, c);
        int liga = c.pop_pack(false);
        add_liga_set_header(1, c);
        add_offset(liga, c);
        add_virtual_offset(coverage, c);
        int first_set = c.pop_pack(false);

        int[] shared_sets = new int[2];
        for (int i = 0; i < 2; i++)
        {
            byte[] ligature = [0, (byte)(i + 1), 0, 2, 0, 3];
            start_object(ligature, ligature.Length, c);
            add_virtual_offset(coverage, c);
            liga = c.pop_pack(false);
            add_liga_set_header(1, c);
            add_offset(liga, c);
            add_virtual_offset(coverage, c);
            add_virtual_offset(coverage, c); // redundant constraints from serializer dedup
            add_virtual_offset(coverage, c);
            shared_sets[i] = c.pop_pack(false);
        }

        add_liga_header(coverage, num_sets + 1, c);
        if (large_first) add_offset(first_set, c);
        for (int i = 0; i < num_sets; i++) add_offset(shared_sets[i % 2], c);
        if (!large_first) add_offset(first_set, c);
        int subtable = c.pop_pack(false);
        start_lookup(4, 1, c);
        add_offset(subtable, c);
        int lookup = finish_lookup(c);
        int lookup_list = add_lookup_list(lookup, 1, c);
        add_gsubgpos_header(lookup_list, c);
        c.end_serialize();

        Graph graph = G(c);
        Repacker.GsubGposContext context = Context("GSUB", graph);
        uint lookup_id = context.Lookups.Min;
        Repacker.SplitSubtablesIfNeeded(context, lookup_id);

        Dictionary<int, uint> subtables = PosMap(graph, lookup_id);
        Assert.Equal(2, subtables.Count);
        Repacker.Vertex large = graph.Vertices[(int)subtables[large_first ? 6 : 8]];
        Assert.Equal(1, U16(large, 4));
        uint moved_id = subtables[large_first ? 8 : 6];
        Assert.Equal(num_sets, U16(graph.Vertices[(int)moved_id], 4));
        Dictionary<int, uint> sets = PosMap(graph, moved_id);
        Assert.Equal(num_sets + 1, sets.Count); // includes coverage
        HashSet<uint> unique_sets = [];
        for (int i = 0; i < num_sets; i++)
        {
            uint set_id = sets[6 + (2 * i)];
            unique_sets.Add(set_id);
            Assert.Single(graph.Vertices[(int)set_id].VirtualLinks);
            Repacker.Vertex set = graph.Vertices[(int)set_id];
            Assert.Equal(1, U16(set, 0));
            uint liga_id = graph.IndexForOffsetChecked(set_id, 2);
            Assert.Equal((byte)((i % 2) + 1), graph.Vertices[(int)liga_id].Data[1]);
        }
        Assert.Equal(num_sets, unique_sets.Count);
        graph.IsFullyConnected();
    }

    [Theory]
    [InlineData(512)]
    public void test_liga_split_many_ranges(int num_sets)
    {
        // A compact graph with one shared large ligature requires one output subtable per coverage entry.
        Ctx c = new(100000 + (2 * num_sets));
        c.start_serialize();
        int coverage = add_coverage(0, num_sets - 1, c);
        byte[] large = Str(65520, 'a');
        start_object(large, large.Length, c);
        add_virtual_offset(coverage, c);
        int liga = c.pop_pack(false);
        add_liga_set_header(1, c);
        add_offset(liga, c);
        add_virtual_offset(coverage, c);
        int set = c.pop_pack(false);
        add_liga_header(coverage, num_sets, c);
        for (int i = 0; i < num_sets; i++) add_offset(set, c);
        int subtable = c.pop_pack(false);
        start_lookup(4, 1, c);
        add_offset(subtable, c);
        int lookup = finish_lookup(c);
        int lookup_list = add_lookup_list(lookup, 1, c);
        add_gsubgpos_header(lookup_list, c);
        c.end_serialize();

        Graph graph = G(c);
        Repacker.GsubGposContext context = Context("GSUB", graph);
        uint lookup_id = context.Lookups.Min;
        Repacker.SplitSubtablesIfNeeded(context, lookup_id);
        Dictionary<int, uint> subtables = PosMap(graph, lookup_id);
        Assert.Equal(num_sets, subtables.Count);
        for (int i = 0; i < num_sets; i++)
        {
            uint id = subtables[6 + (2 * i)];
            Repacker.Vertex obj = graph.Vertices[(int)id];
            Assert.Equal(8, obj.TableSize);
            Assert.Equal(1, U16(obj, 4));
            Repacker.Vertex cov = graph.Vertices[(int)graph.IndexForOffsetChecked(id, 2)];
            // A one-glyph coverage holding glyph i.
            Assert.Equal(1, U16(cov, 0));
            Assert.Equal(1, U16(cov, 2));
            Assert.Equal(i, U16(cov, 4));
            uint setIdx = graph.IndexForOffsetChecked(id, 6);
            Assert.Equal(1, U16(graph.Vertices[(int)setIdx], 0));
            uint liga_id = graph.IndexForOffsetChecked(setIdx, 2);
            Assert.Equal(large.Length, graph.Vertices[(int)liga_id].TableSize);
        }
        graph.IsFullyConnected();
    }

    [Fact]
    public void test_liga_split_link_order()
    {
        // Two three-ligature sets split across the first two ranges. Moving the remainder of the second set swaps
        // the last small-set link forward, before the subsequent run of small sets is moved to the final range.
        const int num_small = 100;
        Ctx c = new(100000);
        c.start_serialize();
        int coverage = add_coverage(0, num_small + 1, c);
        byte[] large = Str(30000, 'a');
        int liga = add_object(large, large.Length, c);
        add_liga_set_header(3, c);
        for (int i = 0; i < 3; i++) add_offset(liga, c);
        int large_set = c.pop_pack(false);
        liga = add_object("small!", 6, c);
        add_liga_set_header(1, c);
        add_offset(liga, c);
        int small_set = c.pop_pack(false);
        add_liga_header(coverage, num_small + 2, c);
        add_offset(large_set, c);
        add_offset(large_set, c);
        for (int i = 0; i < num_small; i++) add_offset(small_set, c);
        int subtable = c.pop_pack(false);
        start_lookup(4, 1, c);
        add_offset(subtable, c);
        int lookup = finish_lookup(c);
        int lookup_list = add_lookup_list(lookup, 1, c);
        add_gsubgpos_header(lookup_list, c);
        c.end_serialize();

        Graph graph = G(c);
        Repacker.GsubGposContext context = Context("GSUB", graph);
        uint lookup_id = context.Lookups.Min;
        Repacker.SplitSubtablesIfNeeded(context, lookup_id);
        Dictionary<int, uint> subtables = PosMap(graph, lookup_id);
        Assert.Equal(3, subtables.Count);
        int total_ligas = 0;
        for (int i = 0; i < 3; i++)
        {
            Repacker.Vertex obj = graph.Vertices[(int)subtables[6 + (2 * i)]];
            int last_pos = 0;
            foreach (SerializeLink l in obj.RealLinks)
            {
                Assert.True(l.Position >= last_pos);
                last_pos = l.Position;
                if (l.Position >= 6) total_ligas += U16(graph.Vertices[l.ObjIdx], 0);
            }
        }
        Assert.Equal(6 + num_small, total_ligas);
        graph.IsFullyConnected();
    }

    [Fact]
    public void test_unresolvable_priority_overflow()
    {
        Ctx c = new(300000);
        populate_serializer_with_unresolvable_priority_overflow(c);
        // Once every child of the large parent is at max priority further overflows from it must not re-walk all of
        // its links, in every round.
        Assert.Null(hb_resolve_overflows(c, 0));
    }

    [Fact]
    public void test_virtual_link()
    {
        Ctx c = new(100);
        populate_serializer_virtual_link(c);
        byte[]? result = hb_resolve_overflows(c, 0);
        Assert.NotNull(result);
        Assert.Equal(5 + (4 * 2), result.Length);
        Assert.Equal((byte)'a', result[0]);
        Assert.Equal((byte)'c', result[5]);
        Assert.Equal((byte)'e', result[8]);
        Assert.Equal((byte)'b', result[9]);
        Assert.Equal((byte)'d', result[12]);
    }

    [Fact]
    public void test_shared_node_with_virtual_links()
    {
        Ctx c = new(100);
        c.start_serialize();
        int obj_b = add_object("b", 1, c);
        int obj_c = add_object("c", 1, c);
        start_object("d", 1, c);
        add_virtual_offset(obj_b, c);
        int obj_d_1 = c.pop_pack();
        start_object("d", 1, c);
        add_virtual_offset(obj_c, c);
        int obj_d_2 = c.pop_pack();
        Assert.Equal(obj_d_1, obj_d_2);
        start_object("a", 1, c);
        add_offset(obj_b, c);
        add_offset(obj_c, c);
        add_offset(obj_d_1, c);
        add_offset(obj_d_2, c);
        c.pop_pack();
        c.end_serialize();

        SerializeObject d = c.S.ObjectGraph[obj_d_1]!;
        Assert.Equal(2, d.VirtualLinks.Count);
        Assert.Equal(obj_b, d.VirtualLinks[0].ObjIdx);
        Assert.Equal(obj_c, d.VirtualLinks[1].ObjIdx);
    }

    [Fact]
    public void test_deep_graph_traversal()
    {
        Ctx c = new(1000000);
        c.start_serialize();
        int prev = add_object("leaf", 4, c);
        for (int i = 0; i < 2000; i++)
        {
            start_object("node", 4, c);
            add_offset(prev, c);
            prev = c.pop_pack(false);
        }
        c.end_serialize();

        Graph graph = G(c);
        Set visited_set = new();
        graph.FindSubgraph(graph.RootIdx, visited_set);
        Assert.Equal(2001u, visited_set.Population);

        Set size_set = new();
        Assert.Equal(4 + (2000 * 6), graph.FindSubgraphSize(graph.RootIdx, size_set));

        Dictionary<uint, uint> map = new() { [graph.RootIdx] = 1 };
        graph.FindSubgraph(graph.RootIdx, map);
        Assert.Equal(2001, map.Count);

        graph.AssignSpaces();

        Dictionary<uint, uint> index_map = [];
        graph.DuplicateSubgraph(graph.RootIdx, index_map);
        Assert.Equal(2001, index_map.Count);
    }

    [Fact]
    public void test_duplicate_subgraph_vertex_limit()
    {
        Ctx c = new(100);
        c.start_serialize();
        int leaf = add_object("leaf", 4, c);
        start_object("root", 4, c);
        add_offset(leaf, c);
        c.pop_pack(false);
        c.end_serialize();

        Graph graph = G(c);
        while (graph.Vertices.Count < Repacker.MaxVertices - 1) graph.NewNode([]);
        // There's only room left for one of the two nodes, the failure must be reported.
        Assert.Throws<Repacker.RepackException>(() => graph.DuplicateSubgraph(graph.RootIdx, []));
    }

    [Fact]
    public void test_resolve_shared_overflow_vertex_limit()
    {
        Ctx c = new(100);
        c.start_serialize();
        int leaf = add_object("leaf", 4, c);
        start_object("a", 4, c);
        add_offset(leaf, c);
        int a = c.pop_pack(false);
        start_object("b", 4, c);
        add_offset(leaf, c);
        int b = c.pop_pack(false);
        start_object("root", 4, c);
        add_offset(a, c);
        add_offset(b, c);
        c.pop_pack(false);
        c.end_serialize();

        Graph graph = G(c);
        while (graph.Vertices.Count < Repacker.MaxVertices) graph.NewNode([]);

        // 'a' (1) is not shared so it can't be duplicated, other resolution options may be tried.
        List<(uint Parent, uint Child)> overflows = [(3, 1)];
        Assert.False(Repacker.ResolveSharedOverflow(overflows, 0, graph));

        // 'leaf' (0) is shared by 'a' (1) and 'b' (2), but there's no room left to duplicate it.
        overflows = [(1, 0)];
        Assert.Throws<Repacker.RepackException>(() => Repacker.ResolveSharedOverflow(overflows, 0, graph));
    }

    [Fact]
    public void test_32bit_roots_traversal()
    {
        Ctx c = new(1000);
        c.start_serialize();
        int leaf1 = add_object("l1", 2, c);
        int leaf2 = add_object("l2", 2, c);
        start_object("mid", 3, c);
        add_wide_offset(leaf1, c);
        int mid = c.pop_pack(false);
        start_object("root", 4, c);
        add_offset(mid, c);
        add_wide_offset(leaf2, c);
        c.pop_pack(false);
        c.end_serialize();

        Graph graph = G(c);
        Set roots = new();
        graph.Find32BitRoots(graph.RootIdx, roots);
        Assert.True(roots.Has(U(leaf1 - 1)));
        Assert.True(roots.Has(U(leaf2 - 1)));
        Assert.False(roots.Has(U(mid - 1)));
        Assert.Equal(2u, roots.Population);

        // root -16-> a, root -32-> a, a -32-> b: b is not a top level 32 bit root.
        Ctx c2 = new(1000);
        c2.start_serialize();
        int bb = add_object("b", 1, c2);
        start_object("a", 1, c2);
        add_wide_offset(bb, c2);
        int aa = c2.pop_pack(false);
        start_object("r", 1, c2);
        add_offset(aa, c2);
        add_wide_offset(aa, c2);
        c2.pop_pack(false);
        c2.end_serialize();

        Graph graph2 = G(c2);
        Set roots2 = new();
        graph2.Find32BitRoots(graph2.RootIdx, roots2);
        Assert.Equal(1u, roots2.Population);
        Assert.True(roots2.Has(U(aa - 1)));
        Assert.False(roots2.Has(U(bb - 1)));
    }

    [Fact]
    public void test_isolate_subgraph_shared_wide_parents()
    {
        const int num_parents = 3;
        const int num_leaves = 3;
        Ctx c = new(1000);
        c.start_serialize();
        int[] leaves = new int[num_leaves];
        for (int i = 0; i < num_leaves; i++) leaves[i] = add_object("leaf", 4, c);
        int[] parents = new int[num_parents];
        for (int i = 0; i < num_parents; i++)
        {
            start_object("parent", 6, c);
            for (int j = 0; j < num_leaves; j++) add_wide_offset(leaves[j], c);
            parents[i] = c.pop_pack(false);
        }
        start_object("root", 4, c);
        for (int i = 0; i < num_parents; i++) add_offset(parents[i], c);
        add_offset(leaves[0], c);
        c.pop_pack(false);
        c.end_serialize();

        Graph graph = G(c);
        int num_vertices = graph.Vertices.Count;
        Assert.Equal(1 + num_parents + num_leaves, num_vertices);

        Set roots = new();
        for (int i = 0; i < num_leaves; i++) roots.Add(U(leaves[i] - 1));

        // leaves[0] has an incoming 16 bit edge from root, so it's duplicated.
        Assert.True(graph.IsolateSubgraph(roots));
        Assert.Equal(num_vertices + 1, graph.Vertices.Count);
        Assert.Equal((uint)num_leaves, roots.Population);
        Assert.False(roots.Has(U(leaves[0] - 1)));
        Assert.True(roots.Has(U(num_vertices)));
        for (int i = 1; i < num_leaves; i++) Assert.True(roots.Has(U(leaves[i] - 1)));

        graph.UpdateParents();
        Assert.Equal(1u, graph.Vertices[leaves[0] - 1].IncomingEdges);
        Assert.Equal((uint)num_parents, graph.Vertices[num_vertices].IncomingEdges);
        for (int i = 1; i < num_leaves; i++) Assert.Equal((uint)num_parents, graph.Vertices[leaves[i] - 1].IncomingEdges);

        // Now that all incoming edges to the roots are 32 bit, nothing is left to isolate.
        Assert.False(graph.IsolateSubgraph(roots));
        Assert.Equal(num_vertices + 1, graph.Vertices.Count);
    }

    [Fact]
    public void test_subgraph_searches_skip_virtual_links()
    {
        Ctx c = new(1000);
        c.start_serialize();
        int ext = add_object("ext", 3, c);
        int cov1 = add_object("cv1", 3, c);
        start_object("cv2", 3, c);
        add_wide_offset(ext, c);
        int cov2 = c.pop_pack(false);
        start_object("lig", 3, c);
        add_virtual_offset(cov1, c);
        add_virtual_offset(cov2, c);
        int lig = c.pop_pack(false);
        start_object("s1", 2, c);
        add_offset(cov1, c);
        add_offset(lig, c);
        int s1 = c.pop_pack(false);
        start_object("s2", 2, c);
        add_offset(cov2, c);
        add_offset(lig, c);
        c.pop_pack(false);
        start_object("root", 4, c);
        add_wide_offset(s1, c);
        add_wide_offset(s1 + 1, c);
        c.pop_pack(false);
        c.end_serialize();

        Graph graph = G(c);
        Assert.Equal(2, graph.Vertices[lig - 1].VirtualLinks.Count);

        Set roots = new();
        graph.Find32BitRoots(U(s1 - 1), roots);
        Assert.True(roots.IsEmpty);

        Set visited = new();
        long size = graph.FindSubgraphSize(U(s1 - 1), visited);
        Assert.Equal(graph.Vertices[s1 - 1].TableSize + graph.Vertices[cov1 - 1].TableSize + graph.Vertices[lig - 1].TableSize, size);
        Assert.Equal(3u, visited.Population);
        Assert.False(visited.Has(U(cov2 - 1)));
    }

    [Fact]
    public void test_invalid_link_objidx()
    {
        Ctx c = new(100);
        populate_serializer_complex_2(c);
        Graph graph = G(c);
        // Poison a link to point to (unsigned) -1: sorting must fail, without out of bounds access.
        List<SerializeLink> links = graph.Vertices[(int)graph.RootIdx].RealLinks;
        SerializeLink l = links[0];
        l.ObjIdx = -1;
        links[0] = l;
        Assert.Throws<Repacker.RepackException>(graph.SortShortestDistance);
    }

    [Fact]
    public void test_invalid_link_add_and_move()
    {
        Ctx c = new(100);
        populate_serializer_complex_2(c);
        Graph graph = G(c);
        // add_link with out-of-bounds child
        Assert.Throws<Repacker.RepackException>(() => graph.AddLink(0, 0, Invalid));
        // move_child with non-existent offset
        Assert.Throws<Repacker.RepackException>(() => graph.MoveChild(0, -1, 1, -1));
    }

    [Fact]
    public void test_anchor_matrix_sanitize_size_overflow()
    {
        // 2 * 46341 * 46341 wraps around to 9266 in 32-bit arithmetic.
        const int count = 46341;
        byte[] buffer = new byte[2 + (2 * count)];
        buffer[0] = count >> 8;
        buffer[1] = count & 0xFF;
        Repacker.Vertex vertex = new();
        vertex.SetBuffer(buffer);
        Assert.True(Repacker.AnchorMatrixSanitize(vertex, 1));
        Assert.False(Repacker.AnchorMatrixSanitize(vertex, 2));
        Assert.False(Repacker.AnchorMatrixSanitize(vertex, count));

        buffer[0] = buffer[1] = 0;
        Assert.True(Repacker.AnchorMatrixSanitize(vertex, count));
        vertex.Truncate(2 - 1);
        Assert.False(Repacker.AnchorMatrixSanitize(vertex, count));
    }

    [Fact]
    public void test_pair_pos_format_2_sanitize_size_overflow()
    {
        // 32769 * 65535 * 4 wraps around to 131068 in 32-bit arithmetic.
        const int min_size = 16;
        byte[] buffer = new byte[min_size + 131068];
        static void Put(byte[] b, int o, int v)
        {
            b[o] = (byte)(v >> 8);
            b[o + 1] = (byte)v;
        }
        Put(buffer, 0, 2);
        Put(buffer, 4, 1);
        Put(buffer, 6, 1);
        Put(buffer, 12, 32769);
        Put(buffer, 14, 65535);
        Repacker.Vertex vertex = new();
        vertex.SetBuffer(buffer);
        Assert.False(Repacker.PairPosFormat2Sanitize(vertex));

        Put(buffer, 12, 3);
        Put(buffer, 14, 2);
        vertex.Truncate(min_size + (3 * 2 * 4));
        Assert.True(Repacker.PairPosFormat2Sanitize(vertex));
        vertex.Truncate(vertex.Size - 1);
        Assert.False(Repacker.PairPosFormat2Sanitize(vertex));

        Put(buffer, 12, 0);
        vertex.Truncate(min_size);
        Assert.True(Repacker.PairPosFormat2Sanitize(vertex));
        vertex.Truncate(vertex.Size - 1);
        Assert.False(Repacker.PairPosFormat2Sanitize(vertex));
    }

    [Fact]
    public void test_liga_split_invalid_array_links()
    {
        // These positions fit the vertices and do not overlap other links, but they do not represent Offset16
        // array elements. Reject before mutation.
        for (int variant = 0; variant < 4; variant++)
        {
            Ctx c = new(200);
            c.start_serialize();
            int coverage = add_coverage(0, 0, c);
            int liga = add_object("ligature", 8, c);
            add_liga_set_header(1, c);
            add_offset(liga, c);
            extend("x", 1, c); // room for a misaligned or widened link
            int set = c.pop_pack(false);
            add_liga_header(coverage, 1, c);
            add_offset(set, c);
            extend("x", 1, c);
            int subtable = c.pop_pack(false);
            start_lookup(4, 1, c);
            add_offset(subtable, c);
            int lookup = finish_lookup(c);
            int lookup_list = add_lookup_list(lookup, 1, c);
            add_gsubgpos_header(lookup_list, c);
            c.end_serialize();

            // Modify serializer indices before graph creation removes the nil node.
            List<SerializeLink> links = c.S.ObjectGraph[variant < 2 ? subtable : set]!.RealLinks;
            SerializeLink link = links[^1];
            if (variant % 2 == 0) link.Position++;
            else link.Width++;
            links[^1] = link;

            Graph graph = G(c);
            Repacker.GsubGposContext context = Context("GSUB", graph);
            uint lookup_id = context.Lookups.Min;
            Assert.Throws<Repacker.RepackException>(() => Repacker.SplitSubtablesIfNeeded(context, lookup_id));
        }
    }

    [Fact]
    public void test_invalid_link_position()
    {
        Ctx c = new(100);
        populate_serializer_simple(c);
        Graph graph = G(c);
        // Poison a link position so that position + width wraps around: serialization must reject it.
        List<SerializeLink> links = graph.Vertices[(int)graph.RootIdx].RealLinks;
        SerializeLink l = links[0];
        l.Position = -1;
        links[0] = l;
        Assert.Null(graph.Serialize());

        // The same poisoned link must be rejected when building the graph.
        List<SerializeLink> source = c.S.ObjectGraph[^1]!.RealLinks;
        SerializeLink s = source[0];
        s.Position = -1;
        source[0] = s;
        Assert.Throws<Repacker.RepackException>(() => G(c));
    }
}
