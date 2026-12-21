// Port of test/api/test-map.c (first pass by scripts/port-api-test.py).
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class MapTests
{
    /* Unit tests for hb-map.h */


    private static void assert_map_has(Map m, uint key, uint value){
      g_assert_true (hb_map_has (m, key));
      g_assert_cmpint (hb_map_get (m, key), "==", value);
    }

    [Fact]
        public void test_map_basic(){
      Map empty = hb_map_get_empty ();
      Map m;
      g_assert_true (hb_map_is_empty (empty));
      g_assert_true (!hb_map_allocation_successful (empty));
      hb_map_destroy (empty);

      m = hb_map_create ();
      g_assert_true (hb_map_allocation_successful (m));
      g_assert_true (hb_map_is_empty (m));

      hb_map_set (m, 213, 223);
      hb_map_set (m, 643, 675);
      g_assert_cmpint (hb_map_get_population (m), "==", 2);

      g_assert_cmpint (hb_map_get (m, 213), "==", 223);
      g_assert_true (!hb_map_has (m, 123));
      g_assert_true (hb_map_has (m, 213));

      hb_map_del (m, 213);
      g_assert_true (!hb_map_has (m, 213));

      g_assert_cmpint (hb_map_get (m, 643), "==", 675);
      hb_map_set (m, 237, 673);
      g_assert_true (hb_map_has (m, 237));
      hb_map_clear (m);
      g_assert_true (!hb_map_has (m, 237));
      g_assert_true (!hb_map_has (m, 643));
      g_assert_cmpint (hb_map_get_population (m), "==", 0);

      hb_map_destroy (m);
    }

    [Fact]
        public void test_map_copy_equal_hash_update(){
      Map m = hb_map_create ();
      Map copy;
      Map updated;

      hb_map_set (m, 11, 101);
      hb_map_set (m, 22, 202);

      copy = hb_map_copy (m);
      g_assert_true (hb_map_allocation_successful (copy));
      g_assert_true (hb_map_is_equal (m, copy));
      g_assert_true (hb_map_is_equal (copy, m));
      g_assert_cmpint (hb_map_hash (m), "==", hb_map_hash (copy));

      hb_map_set (m, 33, 303);
      g_assert_true (!hb_map_is_equal (m, copy));
      g_assert_true (!hb_map_has (copy, 33));
      assert_map_has (copy, 11, 101);
      assert_map_has (copy, 22, 202);

      updated = hb_map_create ();
      hb_map_set (updated, 22, 222);
      hb_map_set (updated, 44, 404);
      hb_map_update (copy, updated);

      g_assert_cmpint (hb_map_get_population (copy), "==", 3);
      assert_map_has (copy, 11, 101);
      assert_map_has (copy, 22, 222);
      assert_map_has (copy, 44, 404);
      assert_map_has (m, 22, 202);

      /* Updating a map from itself is a no-op; 5 entries put the table at
       * its growth threshold. */
      hb_map_set (copy, 55, 505);
      hb_map_set (copy, 66, 606);
      hb_map_update (copy, copy);
      g_assert_cmpint (hb_map_get_population (copy), "==", 5);
      assert_map_has (copy, 11, 101);
      assert_map_has (copy, 22, 222);
      assert_map_has (copy, 44, 404);
      assert_map_has (copy, 55, 505);
      assert_map_has (copy, 66, 606);

      hb_map_destroy (updated);
      hb_map_destroy (copy);
      hb_map_destroy (m);
    }

    [Fact]
        public void test_map_next_keys_values(){
      Map m = hb_map_create ();
      Set iter_keys = hb_set_create ();
      Set iter_values = hb_set_create ();
      Set keys = hb_set_create ();
      Set values = hb_set_create ();
      uint key = default;
      uint value = default;
      uint count = 0;
      int idx = -1;

      hb_map_set (m, 7, 70);
      hb_map_set (m, 19, 190);
      hb_map_set (m, 23, 190);

      while (hb_map_next (m, ref idx, ref key, ref value))
      {
        g_assert_true (!hb_set_has (iter_keys, key));
        assert_map_has (m, key, value);
        hb_set_add (iter_keys, key);
        hb_set_add (iter_values, value);
        count++;
      }

      g_assert_cmpint (count, "==", hb_map_get_population (m));
      g_assert_cmpint (hb_set_get_population (iter_keys), "==", 3);
      g_assert_true (hb_set_has (iter_keys, 7));
      g_assert_true (hb_set_has (iter_keys, 19));
      g_assert_true (hb_set_has (iter_keys, 23));
      g_assert_cmpint (hb_set_get_population (iter_values), "==", 2);
      g_assert_true (hb_set_has (iter_values, 70));
      g_assert_true (hb_set_has (iter_values, 190));

      hb_map_keys (m, keys);
      hb_map_values (m, values);

      g_assert_true (hb_set_is_equal (keys, iter_keys));
      g_assert_true (hb_set_is_equal (values, iter_values));

      hb_set_destroy (values);
      hb_set_destroy (keys);
      hb_set_destroy (iter_values);
      hb_set_destroy (iter_keys);
      hb_map_destroy (m);
    }

    // test_map_userdata: n/a (user data is not part of the C# API).

    [Fact]
        public void test_map_refcount(){
      Map m = hb_map_create ();
      Map m2;
      hb_map_set (m, 213, 223);
      g_assert_cmpint (hb_map_get (m, 213), "==", 223);

      m2 = hb_map_reference (m);
      hb_map_destroy (m);

      /* We copied its reference so it is still usable after one destroy */
      g_assert_true (hb_map_has (m, 213));
      g_assert_true (hb_map_has (m2, 213));

      hb_map_destroy (m2);

      /* Now you can't access them anymore */
    }

    [Fact]
        public void test_map_get_population(){
      Map m = hb_map_create ();

      hb_map_set (m, 12, 21);
      g_assert_cmpint (hb_map_get_population (m), "==", 1);
      hb_map_set (m, 78, 87);
      g_assert_cmpint (hb_map_get_population (m), "==", 2);

      hb_map_set (m, 78, 87);
      g_assert_cmpint (hb_map_get_population (m), "==", 2);
      hb_map_set (m, 78, 13);
      g_assert_cmpint (hb_map_get_population (m), "==", 2);

      hb_map_set (m, 95, 56);
      g_assert_cmpint (hb_map_get_population (m), "==", 3);

      hb_map_del (m, 78);
      g_assert_cmpint (hb_map_get_population (m), "==", 2);

      hb_map_del (m, 103);
      g_assert_cmpint (hb_map_get_population (m), "==", 2);

      hb_map_destroy (m);
    }
}
