// Port of test/api/test-set.c (first pass by scripts/port-api-test.py).
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class SetTests
{
    /* Unit tests for hb-set.h */


    private static void test_empty(Set s){
      uint next;
      g_assert_cmpint (hb_set_get_population (s), "==", 0);
      g_assert_cmpint (hb_set_get_min (s), "==", HB_SET_VALUE_INVALID);
      g_assert_cmpint (hb_set_get_max (s), "==", HB_SET_VALUE_INVALID);
      g_assert_true (!hb_set_has (s, 13));
      next = 53043;
      g_assert_true (!hb_set_next (s, ref next));
      g_assert_cmpint (next, "==", HB_SET_VALUE_INVALID);
      next = 07734;
      g_assert_true (!hb_set_previous (s, ref next));
      g_assert_cmpint (next, "==", HB_SET_VALUE_INVALID);
      g_assert_true (hb_set_is_empty (s));
    }

    private static void test_not_empty(Set s){
      uint next;
      g_assert_cmpint (hb_set_get_population (s), "!=", 0);
      g_assert_cmpint (hb_set_get_min (s), "!=", HB_SET_VALUE_INVALID);
      g_assert_cmpint (hb_set_get_max (s), "!=", HB_SET_VALUE_INVALID);
      next = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (s, ref next));
      g_assert_cmpint (next, "!=", HB_SET_VALUE_INVALID);
      next = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_previous (s, ref next));
      g_assert_cmpint (next, "!=", HB_SET_VALUE_INVALID);
    }

    [Fact]
        public void test_set_basic(){
      Set s = hb_set_create ();

      test_empty (s);
      hb_set_add (s, 13);
      test_not_empty (s);

      hb_set_clear (s);
      test_empty (s);

      hb_set_add (s, 33000);
      test_not_empty (s);
      hb_set_clear (s);

      hb_set_add_range (s, 10, 29);
      test_not_empty (s);
      g_assert_true (hb_set_has (s, 13));
      g_assert_cmpint (hb_set_get_population (s), "==", 20);
      g_assert_cmpint (hb_set_get_min (s), "==", 10);
      g_assert_cmpint (hb_set_get_max (s), "==", 29);

      test_not_empty (s);
      g_assert_true (hb_set_has (s, 13));
      g_assert_cmpint (hb_set_get_population (s), "==", 20);
      g_assert_cmpint (hb_set_get_min (s), "==", 10);
      g_assert_cmpint (hb_set_get_max (s), "==", 29);

      hb_set_del_range (s, 10, 18);
      test_not_empty (s);
      g_assert_true (!hb_set_has (s, 13));

      hb_set_add_range (s, 200, 800);
      test_not_empty (s);
      g_assert_true (!hb_set_has (s, 100));
      g_assert_true (!hb_set_has (s, 199));
      g_assert_true (hb_set_has (s, 200));
      g_assert_true (hb_set_has (s, 201));
      g_assert_true (hb_set_has (s, 243));
      g_assert_true (hb_set_has (s, 254));
      g_assert_true (hb_set_has (s, 255));
      g_assert_true (hb_set_has (s, 256));
      g_assert_true (hb_set_has (s, 257));
      g_assert_true (hb_set_has (s, 511));
      g_assert_true (hb_set_has (s, 512));
      g_assert_true (hb_set_has (s, 600));
      g_assert_true (hb_set_has (s, 767));
      g_assert_true (hb_set_has (s, 768));
      g_assert_true (hb_set_has (s, 769));
      g_assert_true (hb_set_has (s, 782));
      g_assert_true (hb_set_has (s, 798));
      g_assert_true (hb_set_has (s, 799));
      g_assert_true (hb_set_has (s, 800));
      g_assert_true (!hb_set_has (s, 801));
      g_assert_true (!hb_set_has (s, 802));

      hb_set_del (s, 800);
      g_assert_true (!hb_set_has (s, 800));

      g_assert_cmpint (hb_set_get_max (s), "==", 799);

      hb_set_del_range (s, 0, 799);
      g_assert_cmpint (hb_set_get_max (s), "==", HB_SET_VALUE_INVALID);

      hb_set_destroy (s);
    }


    // static inline void
    // print_set (Set s)
    // {
    //   uint next;
    //   printf ("{");
    //   for (next = HB_SET_VALUE_INVALID; hb_set_next (s, ref next); )
    //     printf ("%d, ", next);
    //   printf ("}\n");
    // }

    [Fact]
        public void test_set_intersect_empty(){
      Set  a = hb_set_create ();
      hb_set_add (a, 3585);
      hb_set_add (a, 21333);
      hb_set_add (a, 24405);

      Set  b = hb_set_create();
      hb_set_add (b, 21483);
      hb_set_add (b, 24064);

      hb_set_intersect (a, b);
      g_assert_true (hb_set_is_empty (a));

      hb_set_destroy (a);
      hb_set_destroy (b);


      a = hb_set_create ();
      hb_set_add (a, 16777216);

      b = hb_set_create();
      hb_set_add (b, 0);

      hb_set_intersect (a, b);
      g_assert_true (hb_set_is_empty (a));

      hb_set_destroy (a);
      hb_set_destroy (b);
    }

    [Fact]
        public void test_set_intersect_page_reduction(){
      Set  a = hb_set_create ();
      hb_set_add (a, 3585);
      hb_set_add (a, 21333);
      hb_set_add (a, 24405);

      Set  b = hb_set_create();
      hb_set_add (b, 3585);
      hb_set_add (b, 24405);

      hb_set_intersect(a, b);
      g_assert_true (hb_set_is_equal (a, b));

      hb_set_destroy (a);
      hb_set_destroy (b);
    }

    [Fact]
        public void test_set_union(){
      Set  a = hb_set_create();
      hb_set_add (a, 3585);
      hb_set_add (a, 21333);
      hb_set_add (a, 24405);

      Set  b = hb_set_create();
      hb_set_add (b, 21483);
      hb_set_add (b, 24064);

      Set  u = hb_set_create ();
      hb_set_add (u, 3585);
      hb_set_add (u, 21333);
      hb_set_add (u, 21483);
      hb_set_add (u, 24064);
      hb_set_add (u, 24405);

      hb_set_union(b, a);
      g_assert_true (hb_set_is_equal (u, b));

      hb_set_destroy (a);
      hb_set_destroy (b);
      hb_set_destroy (u);
    }

    [Fact]
        public void test_set_subsets(){
      Set s = hb_set_create ();
      Set l = hb_set_create ();

      hb_set_add (l, 0x0FFFF);
      hb_set_add (s, 0x1FFFF);
      g_assert_true (!hb_set_is_subset (s, l));
      hb_set_clear (s);

      hb_set_add (s, 0x0FFF0);
      g_assert_true (!hb_set_is_subset (s, l));
      hb_set_clear (s);

      hb_set_add (s, 0x0AFFF);
      g_assert_true (!hb_set_is_subset (s, l));

      hb_set_clear (s);
      g_assert_true (hb_set_is_subset (s, l));

      hb_set_clear (l);
      g_assert_true (hb_set_is_subset (s, l));

      hb_set_add (s, 0x1FFFF);
      g_assert_true (!hb_set_is_subset (s, l));
      hb_set_clear (s);

      hb_set_add (s, 0xFF);
      hb_set_add (s, 0x1FFFF);
      hb_set_add (s, 0x2FFFF);

      hb_set_add (l, 0xFF);
      hb_set_add (l, 0x1FFFF);
      hb_set_add (l, 0x2FFFF);

      g_assert_true (hb_set_is_subset (s, l));
      hb_set_del (l, 0xFF);
      g_assert_true (!hb_set_is_subset (s, l));
      hb_set_add (l, 0xFF);

      hb_set_del (l, 0x2FFFF);
      g_assert_true (!hb_set_is_subset (s, l));
      hb_set_add (l, 0x2FFFF);

      hb_set_del (l, 0x1FFFF);
      g_assert_true (!hb_set_is_subset (s, l));

      hb_set_destroy (s);
      hb_set_destroy (l);
    }

    [Fact]
        public void test_set_subsets_empty_pages(){
      Set s = hb_set_create ();
      Set l = hb_set_create ();
      hb_set_add (s, 0x00F);
      hb_set_add (s, 0xFFF);
      hb_set_del (s, 0x00F);

      hb_set_add (l, 0xFFF);

      g_assert_true (hb_set_is_subset (s, l));
      g_assert_true (hb_set_is_subset (l, s));

      hb_set_destroy (s);
      hb_set_destroy (l);

      s = hb_set_create ();
      l = hb_set_create ();
      hb_set_add (s, 0xFFF);
      hb_set_add (s, 0x00F);
      hb_set_del (s, 0xFFF);

      hb_set_add (l, 0x00F);

      g_assert_true (hb_set_is_subset (s, l));
      g_assert_true (hb_set_is_subset (l, s));

      hb_set_destroy (s);
      hb_set_destroy (l);
    }

    [Fact]
        public void test_set_subsets_inverted(){
      Set s = hb_set_create ();
      Set l = hb_set_create ();

      hb_set_add (s, 1);
      hb_set_add (l, 1);
      hb_set_invert (l);

      // s contains {1}.
      // l contains everything except {1}.
      // s should not be a subset of l.
      g_assert_true (!hb_set_is_subset (s, l));

      hb_set_clear (s);
      hb_set_add (s, 2);
      // s contains {2}.
      // l contains everything except {1}.
      // s should be a subset of l.
      g_assert_true (hb_set_is_subset (s, l));

      hb_set_invert (s);
      // s contains everything except {2}.
      // l contains everything except {1}.
      // s is not a subset of l.
      g_assert_true (!hb_set_is_subset (s, l));

      hb_set_clear (s);
      hb_set_add (s, 1);
      hb_set_add (s, 2);
      hb_set_invert (s);
      // s contains everything except {1, 2}.
      // l contains everything except {1}.
      // s should be a subset of l.
      g_assert_true (hb_set_is_subset (s, l));

      hb_set_clear (s);
      hb_set_clear (l);
      hb_set_invert(s);
      hb_set_add (l, 0);
      hb_set_add (l, 1);
      hb_set_add (l, 2);
      // s contains everything except
      // l contains {0, 1, 2}.
      // s should not be a subset of l.
      g_assert_true (!hb_set_is_subset (s, l));

      hb_set_destroy (s);
      hb_set_destroy (l);
    }

    [Fact]
        public void test_set_algebra(){
      Set s = hb_set_create ();
      Set o = hb_set_create ();
      Set o2 = hb_set_create ();

      hb_set_add (o, 13);
      hb_set_add (o, 19);

      hb_set_add (o2, 0x660E);

      test_empty (s);
      g_assert_true (!hb_set_is_equal (s, o));
      g_assert_true (hb_set_is_subset (s, o));
      g_assert_true (!hb_set_is_subset (o, s));
      hb_set_set (s, o);
      g_assert_true (hb_set_is_equal (s, o));
      g_assert_true (hb_set_is_subset (s, o));
      g_assert_true (hb_set_is_subset (o, s));
      test_not_empty (s);
      g_assert_cmpint (hb_set_get_population (s), "==", 2);

      hb_set_clear (s);
      test_empty (s);
      hb_set_add (s, 10);
      g_assert_cmpint (hb_set_get_population (s), "==", 1);
      hb_set_union (s, o);
      g_assert_cmpint (hb_set_get_population (s), "==", 3);
      g_assert_true (hb_set_has (s, 10));
      g_assert_true (hb_set_has (s, 13));

      hb_set_clear (s);
      test_empty (s);
      g_assert_cmpint (hb_set_get_population (s), "==", 0);
      hb_set_union (s, o2);
      g_assert_cmpint (hb_set_get_population (s), "==", 1);
      g_assert_true (hb_set_has (s, 0x660E));

      hb_set_clear (s);
      test_empty (s);
      hb_set_add_range (s, 10, 17);
      g_assert_true (!hb_set_is_equal (s, o));
      hb_set_intersect (s, o);
      g_assert_true (!hb_set_is_equal (s, o));
      test_not_empty (s);
      g_assert_cmpint (hb_set_get_population (s), "==", 1);
      g_assert_true (!hb_set_has (s, 10));
      g_assert_true (hb_set_has (s, 13));

      hb_set_clear (s);
      test_empty (s);
      hb_set_add_range (s, 10, 17);
      g_assert_true (!hb_set_is_equal (s, o));
      hb_set_subtract (s, o);
      g_assert_true (!hb_set_is_equal (s, o));
      test_not_empty (s);
      g_assert_cmpint (hb_set_get_population (s), "==", 7);
      g_assert_true (hb_set_has (s, 12));
      g_assert_true (!hb_set_has (s, 13));
      g_assert_true (!hb_set_has (s, 19));

      hb_set_clear (s);
      test_empty (s);
      hb_set_add_range (s, 10, 17);
      g_assert_true (!hb_set_is_equal (s, o));
      hb_set_symmetric_difference (s, o);
      g_assert_true (!hb_set_is_equal (s, o));
      test_not_empty (s);
      g_assert_cmpint (hb_set_get_population (s), "==", 8);
      g_assert_true (hb_set_has (s, 12));
      g_assert_true (!hb_set_has (s, 13));
      g_assert_true (hb_set_has (s, 19));

      /* https://github.com/harfbuzz/harfbuzz/issues/579 */
      hb_set_clear (s);
      test_empty (s);
      hb_set_add_range (s, 886, 895);
      hb_set_add (s, 1024);
      hb_set_add (s, 1152);
      hb_set_clear (o);
      test_empty (o);
      hb_set_add (o, 889);
      hb_set_add (o, 1024);
      g_assert_true (!hb_set_is_equal (s, o));
      hb_set_intersect (o, s);
      test_not_empty (o);
      g_assert_true (!hb_set_is_equal (s, o));
      g_assert_cmpint (hb_set_get_population (o), "==", 2);
      g_assert_true (hb_set_has (o, 889));
      g_assert_true (hb_set_has (o, 1024));
      hb_set_clear (o);
      test_empty (o);
      hb_set_add_range (o, 887, 889);
      hb_set_add (o, 1121);
      g_assert_true (!hb_set_is_equal (s, o));
      hb_set_intersect (o, s);
      test_not_empty (o);
      g_assert_true (!hb_set_is_equal (s, o));
      g_assert_cmpint (hb_set_get_population (o), "==", 3);
      g_assert_true (hb_set_has (o, 887));
      g_assert_true (hb_set_has (o, 888));
      g_assert_true (hb_set_has (o, 889));

      hb_set_clear (s);
      test_empty (s);
      hb_set_add_range (s, 886, 895);
      hb_set_add (s, 1014);
      hb_set_add (s, 1017);
      hb_set_add (s, 1024);
      hb_set_add (s, 1113);
      hb_set_add (s, 1121);
      g_assert_cmpint (hb_set_get_population (s), "==", 15);

      hb_set_clear (o);
      test_empty (o);
      hb_set_add (o, 889);
      g_assert_cmpint (hb_set_get_population (o), "==", 1);
      hb_set_intersect (o, s);
      g_assert_cmpint (hb_set_get_population (o), "==", 1);
      g_assert_true (hb_set_has (o, 889));

      hb_set_add (o, 511);
      g_assert_cmpint (hb_set_get_population (o), "==", 2);
      hb_set_intersect (o, s);
      g_assert_cmpint (hb_set_get_population (o), "==", 1);
      g_assert_true (hb_set_has (o, 889));

      hb_set_destroy (s);
      hb_set_destroy (o);
      hb_set_destroy (o2);
    }

    [Fact]
        public void test_set_iter(){
      uint next, first, last;
      Set s = hb_set_create ();

      hb_set_add (s, 13);
      hb_set_add_range (s, 6, 6);
      hb_set_add_range (s, 10, 15);
      hb_set_add (s, 1100);
      hb_set_add (s, 1200);
      hb_set_add (s, 20005);

      test_not_empty (s);

      next = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next (s, ref next));
      g_assert_cmpint (next, "==", 6);
      g_assert_true (hb_set_next (s, ref next));
      g_assert_cmpint (next, "==", 10);
      g_assert_true (hb_set_next (s, ref next));
      g_assert_true (hb_set_next (s, ref next));
      g_assert_true (hb_set_next (s, ref next));
      g_assert_cmpint (next, "==", 13);
      g_assert_true (hb_set_next (s, ref next));
      g_assert_true (hb_set_next (s, ref next));
      g_assert_cmpint (next, "==", 15);
      g_assert_true (hb_set_next (s, ref next));
      g_assert_cmpint (next, "==", 1100);
      g_assert_true (hb_set_next (s, ref next));
      g_assert_cmpint (next, "==", 1200);
      g_assert_true (hb_set_next (s, ref next));
      g_assert_cmpint (next, "==", 20005);
      g_assert_true (!hb_set_next (s, ref next));
      g_assert_cmpint (next, "==", HB_SET_VALUE_INVALID);

      next = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_previous (s, ref next));
      g_assert_cmpint (next, "==", 20005);
      g_assert_true (hb_set_previous (s, ref next));
      g_assert_cmpint (next, "==", 1200);
      g_assert_true (hb_set_previous (s, ref next));
      g_assert_cmpint (next, "==", 1100);
      g_assert_true (hb_set_previous (s, ref next));
      g_assert_cmpint (next, "==", 15);
      g_assert_true (hb_set_previous (s, ref next));
      g_assert_true (hb_set_previous (s, ref next));
      g_assert_cmpint (next, "==", 13);
      g_assert_true (hb_set_previous (s, ref next));
      g_assert_true (hb_set_previous (s, ref next));
      g_assert_true (hb_set_previous (s, ref next));
      g_assert_cmpint (next, "==", 10);
      g_assert_true (hb_set_previous (s, ref next));
      g_assert_cmpint (next, "==", 6);
      g_assert_true (!hb_set_previous (s, ref next));
      g_assert_cmpint (next, "==", HB_SET_VALUE_INVALID);

      first = last = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_next_range (s, ref first, ref last));
      g_assert_cmpint (first, "==", 6);
      g_assert_cmpint (last, "==", 6);
      g_assert_true (hb_set_next_range (s, ref first, ref last));
      g_assert_cmpint (first, "==", 10);
      g_assert_cmpint (last, "==", 15);
      g_assert_true (hb_set_next_range (s, ref first, ref last));
      g_assert_cmpint (first, "==", 1100);
      g_assert_cmpint (last, "==", 1100);
      g_assert_true (hb_set_next_range (s, ref first, ref last));
      g_assert_cmpint (first, "==", 1200);
      g_assert_cmpint (last, "==", 1200);
      g_assert_true (hb_set_next_range (s, ref first, ref last));
      g_assert_cmpint (first, "==", 20005);
      g_assert_cmpint (last, "==", 20005);
      g_assert_true (!hb_set_next_range (s, ref first, ref last));
      g_assert_cmpint (first, "==", HB_SET_VALUE_INVALID);
      g_assert_cmpint (last, "==", HB_SET_VALUE_INVALID);

      first = last = HB_SET_VALUE_INVALID;
      g_assert_true (hb_set_previous_range (s, ref first, ref last));
      g_assert_cmpint (first, "==", 20005);
      g_assert_cmpint (last, "==", 20005);
      g_assert_true (hb_set_previous_range (s, ref first, ref last));
      g_assert_cmpint (first, "==", 1200);
      g_assert_cmpint (last, "==", 1200);
      g_assert_true (hb_set_previous_range (s, ref first, ref last));
      g_assert_cmpint (first, "==", 1100);
      g_assert_cmpint (last, "==", 1100);
      g_assert_true (hb_set_previous_range (s, ref first, ref last));
      g_assert_cmpint (first, "==", 10);
      g_assert_cmpint (last, "==", 15);
      g_assert_true (hb_set_previous_range (s, ref first, ref last));
      g_assert_cmpint (first, "==", 6);
      g_assert_cmpint (last, "==", 6);
      g_assert_true (!hb_set_previous_range (s, ref first, ref last));
      g_assert_cmpint (first, "==", HB_SET_VALUE_INVALID);
      g_assert_cmpint (last, "==", HB_SET_VALUE_INVALID);

      hb_set_destroy (s);
    }

    [Fact]
        public void test_set_empty(){
      Set b = hb_set_get_empty ();

      g_assert_true (hb_set_get_empty ());
      g_assert_true (hb_set_get_empty () == b);

      g_assert_true (!hb_set_allocation_successful (b));

      test_empty (b);

      hb_set_add (b, 13);

      test_empty (b);

      g_assert_true (!hb_set_allocation_successful (b));

      hb_set_clear (b);

      test_empty (b);

      g_assert_true (!hb_set_allocation_successful (b));

      hb_set_destroy (b);
    }

    [Fact]
        public void test_set_delrange(){
      const uint P = 512;	/* Page size. */
      (uint b, uint e)[] ranges = [
        (35, P-15),		/* From page middle thru middle. */
        (P, P+100),		/* From page start thru middle. */
        (P+300, P*2-1),		/* From page middle thru end. */
        (P*3, P*4+100),		/* From page start thru next page middle. */
        (P*4+300, P*6-1),		/* From page middle thru next page end. */
        (P*6+200, P*8+100),	/* From page middle covering one page thru page middle. */
        (P*9, P*10+105),		/* From page start covering one page thru page middle. */
        (P*10+305, P*12-1),	/* From page middle covering one page thru page end. */
        (P*13, P*15-1),		/* From page start covering two pages thru page end. */
        (P*15+100, P*18+100)	/* From page middle covering two pages thru page middle. */
      ];
      uint n = (uint)ranges.Length;

      Set s = hb_set_create ();

      test_empty (s);
      for (uint g = 0; g < ranges[n - 1].e + P; g += 2)
        hb_set_add (s, g);

      hb_set_add (s, P*2-1);
      hb_set_add (s, P*6-1);
      hb_set_add (s, P*12-1);
      hb_set_add (s, P*15-1);

      for (uint i = 0; i < n; i++)
        hb_set_del_range (s, ranges[i].b, ranges[i].e);

      hb_set_del_range (s, P*13+5, P*15-10);	/* Deletion from deleted pages. */

      uint population = hb_set_get_population (s);
      hb_set_del_range (s, P*13, P*15-1);		/* Deletion of deleted pages. */
      hb_set_del_range (s, P*7-10, P*8+10);		/* Deletion covering a deleted page. */
      hb_set_del_range (s, P*20, P*30-1);		/* Deletion of pages past the last one. */
      g_assert_cmpuint (hb_set_get_population (s), "==", population);

      for (uint i = 0; i < n; i++)
      {
        uint b = ranges[i].b;
        uint e = ranges[i].e;
        g_assert_true (hb_set_has (s, (b-2)&~1u));
        while (b <= e)
          g_assert_true (!hb_set_has (s, b++));
        g_assert_true (hb_set_has (s, (e+2)&~1u));
      }

      hb_set_del_range (s, P*13, P*16-1);		/* Deletion of deleted pages and a present one. */
      g_assert_true (hb_set_has (s, P*13-2));
      g_assert_true (!hb_set_has (s, P*15));
      g_assert_true (!hb_set_has (s, P*16-2));
      g_assert_true (hb_set_has (s, P*18+102));

      hb_set_destroy (s);
    }

    const uint max_set_elements = uint.MaxValue;

    [Fact]
        public void test_set_inverted_basics(){
      // Tests:
      // add, del, has, get_population, is_empty, get_min, get_max
      // for inverted sets.
      Set s = hb_set_create ();
      hb_set_invert (s);

      g_assert_cmpint (hb_set_get_population (s), "==", max_set_elements);
      g_assert_true (hb_set_has (s, 0));
      g_assert_true (hb_set_has (s, 13));
      g_assert_true (hb_set_has (s, max_set_elements - 1));
      g_assert_true (!hb_set_is_empty (s));
      g_assert_cmpint (hb_set_get_min (s), "==", 0);
      g_assert_cmpint (hb_set_get_max (s), "==", max_set_elements - 1);

      hb_set_del (s, 13);
      g_assert_true (!hb_set_has (s, 13));
      g_assert_cmpint (hb_set_get_population (s), "==", max_set_elements - 1);
      g_assert_cmpint (hb_set_get_min (s), "==", 0);
      g_assert_cmpint (hb_set_get_max (s), "==", max_set_elements - 1);

      hb_set_add (s, 13);
      g_assert_true (hb_set_has (s, 13));
      g_assert_cmpint (hb_set_get_population (s), "==", max_set_elements);

      hb_set_del (s, 0);
      hb_set_del (s, max_set_elements - 1);
      g_assert_true (!hb_set_has (s, 0));
      g_assert_true (hb_set_has (s, 13));
      g_assert_true (!hb_set_has (s, max_set_elements - 1));
      g_assert_true (!hb_set_is_empty (s));
      g_assert_cmpint (hb_set_get_population (s), "==", max_set_elements - 2);
      g_assert_cmpint (hb_set_get_min (s), "==", 1);
      g_assert_cmpint (hb_set_get_max (s), "==", max_set_elements - 2);

      hb_set_destroy (s);
    }

    [Fact]
        public void test_set_inverted_ranges(){
      // Tests:
      // add_range, del_range, has, get_population, is_empty, get_min, get_max
      // for inverted sets.
      Set s = hb_set_create ();
      hb_set_invert (s);

      hb_set_del_range (s, 41, 4000);
      hb_set_add_range (s, 78, 601);

      g_assert_true (hb_set_has (s, 40));
      g_assert_true (!hb_set_has (s, 41));
      g_assert_true (!hb_set_has (s, 64));
      g_assert_true (!hb_set_has (s, 77));
      g_assert_true (hb_set_has (s, 78));
      g_assert_true (hb_set_has (s, 300));
      g_assert_true (hb_set_has (s, 601));
      g_assert_true (!hb_set_has (s, 602));
      g_assert_true (!hb_set_has (s, 3000));
      g_assert_true (!hb_set_has (s, 4000));
      g_assert_true (hb_set_has (s, 4001));

      g_assert_true (!hb_set_is_empty (s));
      g_assert_cmpint (hb_set_get_population (s), "==", max_set_elements - 3436);
      g_assert_cmpint (hb_set_get_min (s), "==", 0);
      g_assert_cmpint (hb_set_get_max (s), "==", max_set_elements - 1);

      hb_set_del_range (s, 0, 37);
      g_assert_true (!hb_set_has (s, 0));
      g_assert_true (!hb_set_has (s, 37));
      g_assert_true (hb_set_has (s, 38));
      g_assert_true (!hb_set_is_empty (s));
      g_assert_cmpint (hb_set_get_population (s), "==",
                       max_set_elements - 3436 - 38);
      g_assert_cmpint (hb_set_get_min (s), "==", 38);
      g_assert_cmpint (hb_set_get_max (s), "==", max_set_elements - 1);

      hb_set_del_range (s, max_set_elements - 13, max_set_elements - 1);
      g_assert_true (!hb_set_has (s, max_set_elements - 1));
      g_assert_true (!hb_set_has (s, max_set_elements - 13));
      g_assert_true (hb_set_has (s, max_set_elements - 14));

      g_assert_true (!hb_set_is_empty (s));
      g_assert_cmpint (hb_set_get_population (s), "==",
                       max_set_elements - 3436 - 38 - 13);
      g_assert_cmpint (hb_set_get_min (s), "==", 38);
      g_assert_cmpint (hb_set_get_max (s), "==", max_set_elements - 14);

      hb_set_destroy (s);
    }

    [Fact]
        public void test_set_inverted_iteration_next(){
      // Tests:
      // next, next_range
      Set s = hb_set_create ();
      hb_set_invert (s);

      hb_set_del_range (s, 41, 4000);
      hb_set_add_range (s, 78, 601);

      uint cp = HB_SET_VALUE_INVALID;
      uint start = 0;
      uint end = 0;
      g_assert_true (hb_set_next (s, ref cp));
      g_assert_cmpint (cp, "==", 0);
      g_assert_true (hb_set_next (s, ref cp));
      g_assert_cmpint (cp, "==", 1);

      g_assert_true (hb_set_next_range (s, ref start, ref end));
      g_assert_cmpint (start, "==", 1);
      g_assert_cmpint (end, "==", 40);

      start = 40;
      end = 40;
      g_assert_true (hb_set_next_range (s, ref start, ref end));
      g_assert_cmpint (start, "==", 78);
      g_assert_cmpint (end, "==", 601);

      start = 40;
      end = 57;
      g_assert_true (hb_set_next_range (s, ref start, ref end));
      g_assert_cmpint (start, "==", 78);
      g_assert_cmpint (end, "==", 601);

      cp = 39;
      g_assert_true (hb_set_next (s, ref cp));
      g_assert_cmpint (cp, "==", 40);

      g_assert_true (hb_set_next (s, ref cp));
      g_assert_cmpint (cp, "==", 78);

      cp = 56;
      g_assert_true (hb_set_next (s, ref cp));
      g_assert_cmpint (cp, "==", 78);

      cp = 78;
      g_assert_true (hb_set_next (s, ref cp));
      g_assert_cmpint (cp, "==", 79);

      cp = 601;
      g_assert_true (hb_set_next (s, ref cp));
      g_assert_cmpint (cp, "==", 4001);

      cp = HB_SET_VALUE_INVALID;
      hb_set_del (s, 0);
      g_assert_true (hb_set_next (s, ref cp));
      g_assert_cmpint (cp, "==", 1);

      start = 0;
      end = 0;
      g_assert_true (hb_set_next_range (s, ref start, ref end));
      g_assert_cmpint (start, "==", 1);
      g_assert_cmpint (end, "==", 40);

      cp = max_set_elements - 1;
      g_assert_true (!hb_set_next (s, ref cp));
      g_assert_cmpint (cp, "==", HB_SET_VALUE_INVALID);

      start = 4000;
      end = 4000;
      g_assert_true (hb_set_next_range (s, ref start, ref end));
      g_assert_cmpint (start, "==", 4001);
      g_assert_cmpint (end, "==", max_set_elements - 1);

      start = max_set_elements - 1;
      end = max_set_elements - 1;
      g_assert_true (!hb_set_next_range (s, ref start, ref end));
      g_assert_cmpint (start, "==", HB_SET_VALUE_INVALID);
      g_assert_cmpint (end, "==", HB_SET_VALUE_INVALID);

      cp = max_set_elements - 3;
      hb_set_del (s, max_set_elements - 1);
      g_assert_true (hb_set_next (s, ref cp));
      g_assert_cmpint (cp, "==", max_set_elements - 2);
      g_assert_true (!hb_set_next (s, ref cp));
      g_assert_cmpint (cp, "==", HB_SET_VALUE_INVALID);


      start = max_set_elements - 2;
      end = max_set_elements - 2;
      g_assert_true (!hb_set_next_range (s, ref start, ref end));
      g_assert_cmpint (start, "==", HB_SET_VALUE_INVALID);
      g_assert_cmpint (end, "==", HB_SET_VALUE_INVALID);

      start = max_set_elements - 3;
      end = max_set_elements - 3;
      g_assert_true (hb_set_next_range (s, ref start, ref end));
      g_assert_cmpint (start, "==", max_set_elements - 2);
      g_assert_cmpint (end, "==", max_set_elements - 2);

      hb_set_destroy (s);
    }

    [Fact]
        public void test_set_inverted_iteration_prev(){
      // Tests:
      // previous, previous_range
      Set s = hb_set_create ();
      hb_set_invert (s);

      hb_set_del_range (s, 41, 4000);
      hb_set_add_range (s, 78, 601);

      uint cp = HB_SET_VALUE_INVALID;
      uint start = max_set_elements - 1;
      uint end = max_set_elements - 1;
      g_assert_true (hb_set_previous (s, ref cp));
      g_assert_cmpint (cp, "==", max_set_elements - 1);
      g_assert_true (hb_set_previous (s, ref cp));
      g_assert_cmpint (cp, "==", max_set_elements - 2);

      g_assert_true (hb_set_previous_range (s, ref start, ref end));
      g_assert_cmpint (start, "==", 4001);
      g_assert_cmpint (end, "==", max_set_elements - 2);

      start = 4001;
      end = 4001;
      g_assert_true (hb_set_previous_range (s, ref start, ref end));
      g_assert_cmpint (start, "==", 78);
      g_assert_cmpint (end, "==", 601);

      start = 2500;
      end = 3000;
      g_assert_true (hb_set_previous_range (s, ref start, ref end));
      g_assert_cmpint (start, "==", 78);
      g_assert_cmpint (end, "==", 601);

      cp = 4002;
      g_assert_true (hb_set_previous (s, ref cp));
      g_assert_cmpint (cp, "==", 4001);

      g_assert_true (hb_set_previous (s, ref cp));
      g_assert_cmpint (cp, "==", 601);

      cp = 3500;
      g_assert_true (hb_set_previous (s, ref cp));
      g_assert_cmpint (cp, "==", 601);

      cp = 601;
      g_assert_true (hb_set_previous (s, ref cp));
      g_assert_cmpint (cp, "==", 600);

      cp = 78;
      g_assert_true (hb_set_previous (s, ref cp));
      g_assert_cmpint (cp, "==", 40);

      cp = HB_SET_VALUE_INVALID;
      hb_set_del (s, max_set_elements - 1);
      g_assert_true (hb_set_previous (s, ref cp));
      g_assert_cmpint (cp, "==", max_set_elements - 2);

      start = max_set_elements - 1;
      end = max_set_elements - 1;
      g_assert_true (hb_set_previous_range (s, ref start, ref end));
      g_assert_cmpint (start, "==", 4001);
      g_assert_cmpint (end, "==", max_set_elements - 2);

      cp = 0;
      g_assert_true (!hb_set_previous (s, ref cp));
      g_assert_cmpint (cp, "==", HB_SET_VALUE_INVALID);

      cp = 40;
      g_assert_true (hb_set_previous (s, ref cp));
      g_assert_cmpint (cp, "==", 39);

      start = 40;
      end = 40;
      g_assert_true (hb_set_previous_range (s, ref start, ref end));
      g_assert_cmpint (start, "==", 0);
      g_assert_cmpint (end, "==", 39);

      start = 0;
      end = 0;
      g_assert_true (!hb_set_previous_range (s, ref start, ref end));
      g_assert_cmpint (start, "==", HB_SET_VALUE_INVALID);
      g_assert_cmpint (end, "==", HB_SET_VALUE_INVALID);


      cp = 2;
      hb_set_del (s, 0);
      g_assert_true (hb_set_previous (s, ref cp));
      g_assert_cmpint (cp, "==", 1);
      g_assert_true (!hb_set_previous (s, ref cp));
      g_assert_cmpint (cp, "==", HB_SET_VALUE_INVALID);

      start = 1;
      end = 1;
      g_assert_true (!hb_set_previous_range (s, ref start, ref end));
      g_assert_cmpint (start, "==", HB_SET_VALUE_INVALID);
      g_assert_cmpint (end, "==", HB_SET_VALUE_INVALID);

      start = 2;
      end = 2;
      g_assert_true (hb_set_previous_range (s, ref start, ref end));
      g_assert_cmpint (start, "==", 1);
      g_assert_cmpint (end, "==", 1);

      hb_set_destroy (s);
    }


    [Fact]
        public void test_set_inverted_equality(){
      Set a = hb_set_create ();
      Set b = hb_set_create ();
      hb_set_invert (a);
      hb_set_invert (b);

      g_assert_true (hb_set_is_equal (a, b));
      g_assert_true (hb_set_is_equal (b, a));

      hb_set_add (a, 10);
      g_assert_true (hb_set_is_equal (a, b));
      g_assert_true (hb_set_is_equal (b, a));

      hb_set_del (a, 42);
      g_assert_true (!hb_set_is_equal (a, b));
      g_assert_true (!hb_set_is_equal (b, a));

      hb_set_del (b, 42);
      g_assert_true (hb_set_is_equal (a, b));
      g_assert_true (hb_set_is_equal (b, a));

      hb_set_del_range (a, 43, 50);
      hb_set_del_range (a, 51, 76);
      hb_set_del_range (b, 43, 76);
      g_assert_true (hb_set_is_equal (a, b));
      g_assert_true (hb_set_is_equal (b, a));

      hb_set_del (a, 0);
      g_assert_true (!hb_set_is_equal (a, b));
      g_assert_true (!hb_set_is_equal (b, a));

      hb_set_del (b, 0);
      g_assert_true (hb_set_is_equal (a, b));
      g_assert_true (hb_set_is_equal (b, a));

      hb_set_del (a, max_set_elements - 1);
      g_assert_true (!hb_set_is_equal (a, b));
      g_assert_true (!hb_set_is_equal (b, a));

      hb_set_del (b, max_set_elements - 1);
      g_assert_true (hb_set_is_equal (a, b));
      g_assert_true (hb_set_is_equal (b, a));

      hb_set_invert (a);
      g_assert_true (!hb_set_is_equal (a, b));
      g_assert_true (!hb_set_is_equal (b, a));

      hb_set_invert (b);
      g_assert_true (hb_set_is_equal (a, b));
      g_assert_true (hb_set_is_equal (b, a));

      hb_set_destroy (a);
      hb_set_destroy (b);
    }

    [Fact]
        public void test_set_mixed_inversion_equality(){
      Set a = hb_set_create ();
      Set b = hb_set_create ();
      hb_set_invert (b);

      /* Empty and full sets have the same (empty) zipped prefix. */
      g_assert_false (hb_set_is_equal (a, b));
      g_assert_false (hb_set_is_equal (b, a));

      /* Matching initial members do not imply equal sets. */
      hb_set_add_range (a, 0, 10);
      g_assert_false (hb_set_is_equal (a, b));
      g_assert_false (hb_set_is_equal (b, a));

      hb_set_del_range (b, 0, 4);
      hb_set_del_range (a, 0, 4);
      g_assert_false (hb_set_is_equal (a, b));
      g_assert_false (hb_set_is_equal (b, a));

      hb_set_destroy (a);
      hb_set_destroy (b);
    }

    [Fact]
        public void test_set_intersects(){
      Set a = hb_set_create ();
      Set b = hb_set_create ();
      Set c = hb_set_create ();

      hb_set_add (a, 1);
      hb_set_add (a, 2);
      hb_set_add (b, 2);
      hb_set_add (b, 3);
      hb_set_add (c, 3);
      hb_set_add (c, 4);

      g_assert_true (hb_set_intersects (a, b));
      g_assert_true (hb_set_intersects (b, a));
      g_assert_true (!hb_set_intersects (a, c));

      hb_set_invert (b);
      g_assert_true (hb_set_intersects (a, b));
      g_assert_true (hb_set_intersects (b, a));

      hb_set_clear (a);
      hb_set_add (a, 2);
      g_assert_true (!hb_set_intersects (a, b));
      g_assert_true (!hb_set_intersects (b, a));

      hb_set_invert (c);
      g_assert_true (hb_set_intersects (b, c));

      hb_set_destroy (a);
      hb_set_destroy (b);
      hb_set_destroy (c);
    }

    private enum set_operation { UNION = 0, INTERSECT, SUBTRACT, SYM_DIFF, LAST }
    private const set_operation UNION = set_operation.UNION, INTERSECT = set_operation.INTERSECT, SUBTRACT = set_operation.SUBTRACT, SYM_DIFF = set_operation.SYM_DIFF, LAST = set_operation.LAST;

    private static Set prepare_set(bool has_x,
                                 bool inverted,
                                 bool has_page,
                                 bool is_null){
      const uint x = 13;
      if (is_null)
        return hb_set_get_empty ();

      Set  s = hb_set_create ();
      if (inverted) hb_set_invert (s);
      if (has_page)
      {
        // Ensure a page exists for x.
        if (inverted) hb_set_del (s, x); else hb_set_add (s, x);
      }
      if (has_x)
        hb_set_add (s, x);
      else
        hb_set_del (s, x);

      return s;
    }

    private static bool check_set_operations(bool a_has_x,
                         bool a_inverted,
                         bool a_has_page,
                         bool a_is_null,
                         bool b_has_x,
                         bool b_inverted,
                         bool b_has_page,
                         bool b_is_null,
                         set_operation op){
      uint x = 13;
      Set  a = prepare_set (a_has_x, a_inverted, a_has_page, a_is_null);
      Set  b = prepare_set (b_has_x, b_inverted, b_has_page, b_is_null);

      string op_name;
      bool has_expected;
      bool should_have_x;
      switch (op) {
      default:
      case set_operation.LAST:
      case set_operation.UNION:
        op_name = "union";
        should_have_x = (a_has_x || b_has_x) && !a_is_null;
        hb_set_union (a, b);
        has_expected = (hb_set_has (a, x) == should_have_x);
        break;
      case set_operation.INTERSECT:
        op_name = "intersect";
        should_have_x = (a_has_x && b_has_x) && !a_is_null;
        hb_set_intersect (a, b);
        has_expected = (hb_set_has (a, x) == should_have_x);
        break;
      case set_operation.SUBTRACT:
        op_name = "subtract";
        should_have_x = (a_has_x && !b_has_x) && !a_is_null;
        hb_set_subtract (a, b);
        has_expected = (hb_set_has (a, x) == should_have_x);
        break;
      case set_operation.SYM_DIFF:
        op_name = "sym_diff";
        should_have_x = (a_has_x ^ b_has_x) && !a_is_null;
        hb_set_symmetric_difference (a, b);
        has_expected = (hb_set_has (a, x) == should_have_x);
        break;
      }

      
      hb_set_destroy (a);
      hb_set_destroy (b);

      // Upstream prints the failing operation.
      if (!has_expected) Console.Error.WriteLine($"Failed {op_name}");
      return has_expected;
    }

    [Fact]
        public void test_set_inverted_operations(){
      bool all_succeeded = true;
      for (int a_has_x = 0; a_has_x <= 1; a_has_x++) {
        for (int a_inverted = 0; a_inverted <= 1; a_inverted++) {
          for (int b_has_x = 0; b_has_x <= 1; b_has_x++) {
            for (int b_inverted = 0; b_inverted <= 1; b_inverted++) {
              for (int a_has_page = 0; a_has_page <= ((a_has_x ^ a_inverted) == 0 ? 1 : 0); a_has_page++) {
                for (int b_has_page = 0; b_has_page <= ((b_has_x ^ b_inverted) == 0 ? 1 : 0); b_has_page++) {
                  for (int a_is_null = 0; a_is_null <= ((a_has_x | a_has_page | a_inverted) == 0 ? 1 : 0); a_is_null++) {
                    for (int b_is_null = 0; b_is_null <= ((b_has_x | b_has_page | b_inverted) == 0 ? 1 : 0); b_is_null++) {
                      for (set_operation op = UNION; op < LAST; op++) {
                        all_succeeded = check_set_operations (a_has_x != 0, a_inverted != 0, a_has_page != 0, a_is_null != 0,
                                                              b_has_x != 0, b_inverted != 0, b_has_page != 0, b_is_null != 0,
                                                              op)
                                        && all_succeeded;
                      }
                    }
                  }
                }
              }
            }
          }
        }
      }

      g_assert_true (all_succeeded);
    }

    [Fact]
        public void test_set_add_sorted_array_inverted(){
      Set s = hb_set_create ();
      uint[] excluded = [1, 512, 513, 1024, 1536];
      hb_set_add_sorted_array (s, excluded, (uint)excluded.Length);
      hb_set_invert (s);

      uint[] added = [0, 1, 1, 512, 514, 1024, 2048];
      hb_set_add_sorted_array (s, added, (uint)added.Length);
      for (uint i = 0; i < (uint)added.Length; i++)
        g_assert_true (hb_set_has (s, added[i]));
      g_assert_false (hb_set_has (s, 513));
      g_assert_false (hb_set_has (s, 1536));
      g_assert_cmpuint (hb_set_get_population (s), "==", HB_SET_VALUE_INVALID - 2);

      hb_set_invert (s);
      g_assert_cmpuint (hb_set_get_population (s), "==", 2);
      g_assert_cmpuint (hb_set_get_min (s), "==", 513);
      g_assert_cmpuint (hb_set_get_max (s), "==", 1536);
      hb_set_destroy (s);
    }

    [Fact]
        public void test_hb_set_add_sorted_array(){
      Set set = hb_set_create ();
      uint[] array = [1, 2, 3, 1000, 2000, 2001, 2002];
      hb_set_add_sorted_array (set, array, 7);
      g_assert_cmpint (hb_set_get_population (set), "==", 7);
      g_assert_true (hb_set_has (set, 1));
      g_assert_true (hb_set_has (set, 2));
      g_assert_true (hb_set_has (set, 3));
      g_assert_true (hb_set_has (set, 1000));
      g_assert_true (hb_set_has (set, 2000));
      g_assert_true (hb_set_has (set, 2001));
      g_assert_true (hb_set_has (set, 2002));
      hb_set_destroy (set);
    }

    [Fact]
        public void test_set_next_many(){
      Set set = hb_set_create ();
      for (uint i=0; i<600; i++)
        hb_set_add (set, i);
      for (uint i=6000; i<6100; i++)
        hb_set_add (set, i);
      g_assert_true (hb_set_get_population (set) == 700);
      uint[] array = new uint[700];

      uint n = hb_set_next_many (set, HB_SET_VALUE_INVALID, array, 700);

      g_assert_cmpint(n, "==", 700);
      for (uint i=0; i<600; i++)
        g_assert_cmpint (array[i], "==", i);
      for (uint i=0; i<100; i++)
        g_assert_true (array[600 + i] == 6000u + i);

      // Try skipping initial values.
      for (uint i = 0; i < 700; i++)
        array[i] = 0;

      n = hb_set_next_many (set, 42, array, 700);

      g_assert_cmpint (n, "==", 657);
      g_assert_cmpint (array[0], "==", 43);
      g_assert_cmpint (array[n - 1], "==", 6099);

      hb_set_destroy (set);
    }

    [Fact]
        public void test_set_next_many_restricted(){
      Set set = hb_set_create ();
      for (uint i=0; i<600; i++)
        hb_set_add (set, i);
      for (uint i=6000; i<6100; i++)
        hb_set_add (set, i);
      g_assert_true (hb_set_get_population (set) == 700);
      uint[] array = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

      hb_set_next_many (set, HB_SET_VALUE_INVALID, array, 9);

      for (int i=0; i<9; i++)
        g_assert_cmpint (array[i], "==", i);
      g_assert_cmpint (array[9], "==", 0);
      hb_set_destroy (set);
    }

    [Fact]
        public void test_set_next_many_inverted(){
      Set set = hb_set_create ();
      hb_set_add (set, 1);
      hb_set_add (set, 3);
      hb_set_invert (set);

      uint[] array = [0, 0, 0, 0, 0, 999];

      // Single page.
      hb_set_next_many (set, HB_SET_VALUE_INVALID, array, 5);

      g_assert_cmpint (array[0], "==", 0);
      g_assert_cmpint (array[1], "==", 2);
      g_assert_cmpint (array[2], "==", 4);
      g_assert_cmpint (array[3], "==", 5);
      g_assert_cmpint (array[4], "==", 6);
      g_assert_cmpint (array[5], "==", 999);

      // Multiple pages.
      hb_set_invert (set);
      hb_set_add (set, 1000);
      hb_set_invert (set);

      uint[] array2 = new uint[1000];
      hb_set_next_many (set, HB_SET_VALUE_INVALID, array2, 1000);
      g_assert_cmpint (array2[0], "==", 0);
      g_assert_cmpint (array2[1], "==", 2);
      g_assert_cmpint (array2[2], "==", 4);
      g_assert_cmpint (array2[3], "==", 5);
      for (int i=4; i<997; i++)
      {
        g_assert_cmpint (array2[i], "==", i + 2);
      }
      g_assert_cmpint (array2[997], "==", 999);
      // Value 1000 skipped.
      g_assert_cmpint (array2[998], "==", 1001);
      g_assert_cmpint (array2[999], "==", 1002);

      hb_set_destroy (set);
    }

    [Fact]
        public void test_set_next_many_missing_page(){
      Set set = hb_set_create ();
      hb_set_add (set, 512);
      hb_set_add (set, 1024);
      uint[] cursors = [0, 2, 255, 510, 511, 512, 700, 1023, 1024];

      for (uint inverted = 0; inverted < 2; inverted++)
      {
        for (uint i = 0; i < (uint)cursors.Length; i++)
        {
          uint[] array = new uint[8];
          uint count = hb_set_next_many (set, cursors[i], array, (uint)array.Length);
          uint cursor = cursors[i];
          uint expected_count = 0;
          while (expected_count < (uint)array.Length && hb_set_next (set, ref cursor))
          {
    	g_assert_cmpuint (expected_count, "<", count);
    	g_assert_cmpuint (array[expected_count], "==", cursor);
    	expected_count++;
          }
          g_assert_cmpuint (count, "==", expected_count);
        }
        hb_set_invert (set);
      }

      hb_set_destroy (set);
    }

    [Fact]
        public void test_set_next_many_out_of_order_pages(){
      Set  set = hb_set_create();
      hb_set_add(set, 1957);
      hb_set_add(set, 69);
      uint[] results = new uint[2];
      uint result_size = hb_set_next_many(set, HB_SET_VALUE_INVALID, results, 2);
      g_assert_cmpint(result_size, "==", 2);
      g_assert_cmpint(results[0], "==", 69);
      g_assert_cmpint(results[1], "==", 1957);
      hb_set_destroy(set);
    }

    [Fact]
        public void test_set_next_previous_range(){
      Set s = hb_set_create ();

      /* Test with ranges covering:
       * - 0..0 (single element at 0)
       * - 2..3 (small range within word 0)
       * - 60..70 (spans 64-bit word boundary 0 -> 1)
       * - 127..127 (single element at word boundary)
       * - 129..130 (starts after word boundary)
       * - 500..525 (spans 512-bit page boundary 0 -> 1)
       * - 1000..3000 (spans multiple full pages)
       * - 50000..50000 (isolated high codepoint)
       */
      hb_set_add (s, 0);
      /* gap: 1 */
      hb_set_add_range (s, 2, 3);
      /* gap: 4..59 */
      hb_set_add_range (s, 60, 70);
      /* gap: 71..126 */
      hb_set_add (s, 127);
      /* gap: 128 */
      hb_set_add_range (s, 129, 130);
      /* gap: 131..499 */
      hb_set_add_range (s, 500, 525);
      /* gap: 526..999 */
      hb_set_add_range (s, 1000, 3000);
      /* gap: 3001..49999 */
      hb_set_add (s, 50000);

      (uint first, uint last)[] expected = [
        (0, 0),
        (2, 3),
        (60, 70),
        (127, 127),
        (129, 130),
        (500, 525),
        (1000, 3000),
        (50000, 50000)
      ];
      uint num_expected = (uint)expected.Length;

      /* Forward iteration */
      uint first = HB_SET_VALUE_INVALID;
      uint last = HB_SET_VALUE_INVALID;
      for (uint idx = 0; idx < num_expected; idx++)
      {
        g_assert_true (hb_set_next_range (s, ref first, ref last));
        g_assert_cmpint (first, "==", expected[idx].first);
        g_assert_cmpint (last, "==", expected[idx].last);
      }
      g_assert_true (!hb_set_next_range (s, ref first, ref last));
      g_assert_cmpint (first, "==", HB_SET_VALUE_INVALID);
      g_assert_cmpint (last, "==", HB_SET_VALUE_INVALID);

      /* Backward iteration */
      first = HB_SET_VALUE_INVALID;
      last = HB_SET_VALUE_INVALID;
      for (int idx = (int) num_expected - 1; idx >= 0; idx--)
      {
        g_assert_true (hb_set_previous_range (s, ref first, ref last));
        g_assert_cmpint (first, "==", expected[idx].first);
        g_assert_cmpint (last, "==", expected[idx].last);
      }
      g_assert_true (!hb_set_previous_range (s, ref first, ref last));
      g_assert_cmpint (first, "==", HB_SET_VALUE_INVALID);
      g_assert_cmpint (last, "==", HB_SET_VALUE_INVALID);

      hb_set_destroy (s);
    }

    [Fact]
        public void test_set_previous_empty_pages(){
      Set s = hb_set_create ();
      hb_set_add (s, 512);
      hb_set_del (s, 512);
      uint cp = 1024;
      g_assert_false (hb_set_previous (s, ref cp));
      g_assert_cmpuint (cp, "==", HB_SET_VALUE_INVALID);

      hb_set_add_range (s, 100, 101);
      hb_set_add (s, 1536);
      hb_set_del (s, 1536);
      cp = 2048;
      g_assert_true (hb_set_previous (s, ref cp));
      g_assert_cmpuint (cp, "==", 101);
      g_assert_true (hb_set_previous (s, ref cp));
      g_assert_cmpuint (cp, "==", 100);
      g_assert_false (hb_set_previous (s, ref cp));

      uint first = 2048, last = 2048;
      g_assert_true (hb_set_previous_range (s, ref first, ref last));
      g_assert_cmpuint (first, "==", 100);
      g_assert_cmpuint (last, "==", 101);
      g_assert_false (hb_set_previous_range (s, ref first, ref last));

      hb_set_invert (s);
      cp = 1537;
      g_assert_true (hb_set_previous (s, ref cp));
      g_assert_cmpuint (cp, "==", 1536);
      first = last = 2048;
      g_assert_true (hb_set_previous_range (s, ref first, ref last));
      g_assert_cmpuint (first, "==", 102);
      g_assert_cmpuint (last, "==", 2047);
      hb_set_destroy (s);
    }

    [Fact]
        public void test_set_self_assignment(){
      Set set = hb_set_create ();
      hb_set_add (set, 1);
      hb_set_add (set, 512);
      hb_set_add (set, 1024);

      for (uint inverted = 0; inverted < 2; inverted++)
      {
        Set copy = hb_set_copy (set);
        hb_set_set (set, set);
        g_assert_true (hb_set_is_equal (set, copy));
        g_assert_cmpuint (hb_set_get_population (set), "==", hb_set_get_population (copy));
        g_assert_cmpuint (hb_set_get_min (set), "==", hb_set_get_min (copy));
        g_assert_cmpuint (hb_set_get_max (set), "==", hb_set_get_max (copy));
        g_assert_cmpint (hb_set_is_inverted (set), "==", hb_set_is_inverted (copy));
        hb_set_destroy (copy);
        hb_set_invert (set);
      }

      hb_set_destroy (set);
    }
}
