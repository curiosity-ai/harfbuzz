// Port of test/api/test-ot-math.c (first pass by scripts/port-api-test.py).
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class OtMathTests
{
    /* Unit tests for hb-ot-math.H - OpenType MATH table  */

    [Fact]
        public void test_has_data(){
      Face face;
      Font font;

      face = hb_test_open_font_file ("fonts/MathTestFontNone.otf");
      g_assert_true (!hb_ot_math_has_data (face)); // MATH table not available
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontEmpty.otf");
      g_assert_true (hb_ot_math_has_data (face)); // MATH table available
      hb_face_destroy (face);

      face = hb_face_get_empty ();
      font = hb_font_create (face);
      g_assert_true (!hb_ot_math_has_data (face)); // MATH table not available
      hb_font_destroy (font);
      hb_face_destroy (face);

      font = hb_font_get_empty ();
      face = hb_font_get_face (font);
      g_assert_true (!hb_ot_math_has_data (face)); // MATH table not available
      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_get_constant(){
      Face face;
      Font font;

      face = hb_test_open_font_file ("fonts/MathTestFontEmpty.otf");
      font = hb_font_create (face);
      g_assert_cmpint (hb_ot_math_get_constant (font, MathConstant.DelimitedSubFormulaMinHeight), "==", 0); // MathConstants not available
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontFull.otf");
      font = hb_font_create (face);
      hb_font_set_scale (font, 2000, 1000);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.DelimitedSubFormulaMinHeight)), "==", 100);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.DisplayOperatorMinHeight)), "==", 200);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.MathLeading)), "==", 300);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.AxisHeight)), "==", 400);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.AccentBaseHeight)), "==", 500);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.FlattenedAccentBaseHeight)), "==", 600);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.SubscriptShiftDown)), "==", 700);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.SubscriptTopMax)), "==", 800);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.SubscriptBaselineDropMin)), "==", 900);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.SuperscriptShiftUp)), "==", 1100);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.SuperscriptShiftUpCramped)), "==", 1200);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.SuperscriptBottomMin)), "==", 1300);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.SuperscriptBaselineDropMax)), "==", 1400);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.SubSuperscriptGapMin)), "==", 1500);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.SuperscriptBottomMaxWithSubscript)), "==", 1600);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.SpaceAfterScript)), "==", 3400);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.UpperLimitGapMin)), "==", 1800);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.UpperLimitBaselineRiseMin)), "==", 1900);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.LowerLimitGapMin)), "==", 2200);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.LowerLimitBaselineDropMin)), "==", 2300);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.StackTopShiftUp)), "==", 2400);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.StackTopDisplayStyleShiftUp)), "==", 2500);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.StackBottomShiftDown)), "==", 2600);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.StackBottomDisplayStyleShiftDown)), "==", 2700);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.StackGapMin)), "==", 2800);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.StackDisplayStyleGapMin)), "==", 2900);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.StretchStackTopShiftUp)), "==", 3000);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.StretchStackBottomShiftDown)), "==", 3100);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.StretchStackGapAboveMin)), "==", 3200);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.StretchStackGapBelowMin)), "==", 3300);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.FractionNumeratorShiftUp)), "==", 3400);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.FractionNumeratorDisplayStyleShiftUp)), "==", 3500);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.FractionDenominatorShiftDown)), "==", 3600);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.FractionDenominatorDisplayStyleShiftDown)), "==", 3700);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.FractionNumeratorGapMin)), "==", 3800);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.FractionNumDisplayStyleGapMin)), "==", 3900);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.FractionRuleThickness)), "==", 4000);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.FractionDenominatorGapMin)), "==", 4100);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.FractionDenomDisplayStyleGapMin)), "==", 4200);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.SkewedFractionHorizontalGap)), "==", 8600);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.SkewedFractionVerticalGap)), "==", 4400);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.OverbarVerticalGap)), "==", 4500);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.OverbarRuleThickness)), "==", 4600);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.OverbarExtraAscender)), "==", 4700);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.UnderbarVerticalGap)), "==", 4800);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.UnderbarRuleThickness)), "==", 4900);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.UnderbarExtraDescender)), "==", 5000);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.RadicalVerticalGap)), "==", 5100);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.RadicalDisplayStyleVerticalGap)), "==", 5200);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.RadicalRuleThickness)), "==", 5300);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.RadicalExtraAscender)), "==", 5400);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.RadicalKernBeforeDegree)), "==", 11000);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.RadicalKernAfterDegree)), "==", 11200);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.ScriptPercentScaleDown)), "==", 87);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.ScriptScriptPercentScaleDown)), "==", 76);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.RadicalDegreeBottomRaisePercent)), "==", 65);
      hb_font_destroy (font);
      hb_face_destroy (face);

      /* https://github.Com/harfbuzz/harfbuzz/pull/5250
       * The test font pretends to be Cambria Math for the purpose of
       * MATH->is_bad_cambria() by having displayOperatorMinHeight set to 2500 and 
       * delimitedSubFormulaMinHeight set to 3000, and the MATH table padded with
       * zeros to be exactly 25722 bytes. When we detect this, we swap the values
       * of the two constants. */
      face = hb_test_open_font_file ("fonts/MathTestFontPretendToBeCambria.ttf");
      font = hb_font_create (face);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.DisplayOperatorMinHeight)), "==", 3000);
      g_assert_cmpint ((hb_ot_math_get_constant (font, MathConstant.DelimitedSubFormulaMinHeight)), "==", 2500);
      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_get_glyph_italics_correction(){
      Face face;
      Font font;
      uint glyph = default;

      face = hb_test_open_font_file ("fonts/MathTestFontEmpty.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_italics_correction (font, glyph), "==", 0); // MathGlyphInfo not available
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial1.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_italics_correction (font, glyph), "==", 0); // MathGlyphInfo empty
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial2.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_italics_correction (font, glyph), "==", 0); // MathItalicsCorrectionInfo empty
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontFull.otf");
      font = hb_font_create (face);
      hb_font_set_scale (font, 2000, 1000);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_italics_correction (font, glyph), "==", 0); // Glyph without italic correction.
      g_assert_true (hb_font_get_glyph_from_name (font, "A", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_italics_correction (font, glyph), "==", 394);
      g_assert_true (hb_font_get_glyph_from_name (font, "B", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_italics_correction (font, glyph), "==", 300);
      g_assert_true (hb_font_get_glyph_from_name (font, "C", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_italics_correction (font, glyph), "==", 904);
      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_get_glyph_top_accent_attachment(){
      Face face;
      Font font;
      uint glyph = default;

      face = hb_test_open_font_file ("fonts/MathTestFontEmpty.otf");
      font = hb_font_create (face);
      hb_font_set_scale (font, 2000, 1000);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_top_accent_attachment (font, glyph), "==", 1000); // MathGlyphInfo not available
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial1.otf");
      font = hb_font_create (face);
      hb_font_set_scale (font, 2000, 1000);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_top_accent_attachment (font, glyph), "==", 1000); // MathGlyphInfo empty
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial2.otf");
      font = hb_font_create (face);
      hb_font_set_scale (font, 2000, 1000);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_top_accent_attachment (font, glyph), "==", 1000); // MathTopAccentAttachment empty
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontFull.otf");
      font = hb_font_create (face);
      hb_font_set_scale (font, 2000, 1000);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_top_accent_attachment (font, glyph), "==", 1000); // Glyph without top accent attachment.
      g_assert_true (hb_font_get_glyph_from_name (font, "D", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_top_accent_attachment (font, glyph), "==", 748);
      g_assert_true (hb_font_get_glyph_from_name (font, "E", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_top_accent_attachment (font, glyph), "==", 692);
      g_assert_true (hb_font_get_glyph_from_name (font, "F", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_top_accent_attachment (font, glyph), "==", 636);
      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_is_glyph_extended_shape(){
      Face face;
      Font font;
      uint glyph = default;

      face = hb_test_open_font_file ("fonts/MathTestFontEmpty.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_true (!hb_ot_math_is_glyph_extended_shape (face, glyph)); // MathGlyphInfo not available
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial1.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_true (!hb_ot_math_is_glyph_extended_shape (face, glyph)); // MathGlyphInfo empty
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontFull.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "G", -1, ref glyph));
      g_assert_true (!hb_ot_math_is_glyph_extended_shape (face, glyph));
      g_assert_true (hb_font_get_glyph_from_name (font, "H", -1, ref glyph));
      g_assert_true (hb_ot_math_is_glyph_extended_shape (face, glyph));
      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_get_glyph_kerning(){
      Face face;
      Font font;
      uint glyph = default;

      face = hb_test_open_font_file ("fonts/MathTestFontEmpty.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.TopRight, 0), "==", 0); // MathGlyphInfo not available
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.TopLeft, 0), "==", 0); // MathGlyphInfo not available
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.BottomRight, 0), "==", 0); // MathGlyphInfo not available
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.BottomLeft, 0), "==", 0); // MathGlyphInfo not available
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial2.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.TopRight, 0), "==", 0); // MathKernInfo empty
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.TopLeft, 0), "==", 0); // MathKernInfo empty
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.BottomRight, 0), "==", 0); // MathKernInfo empty
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.BottomLeft, 0), "==", 0); // MathKernInfo empty
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial3.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.TopRight, 0), "==", 0); // MathKernInfoRecords empty
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.TopLeft, 0), "==", 0); // MathKernInfoRecords empty
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.BottomRight, 0), "==", 0); // MathKernInfoRecords empty
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.BottomLeft, 0), "==", 0); // MathKernInfoRecords empty
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontFull.otf");
      font = hb_font_create (face);
      hb_font_set_scale (font, 2000, 1000);
      g_assert_true (hb_font_get_glyph_from_name (font, "I", -1, ref glyph));

      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.TopRight, 7), "==", 62); // lower than min height
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.TopRight, 14), "==", 104); // equal to min height
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.TopRight, 20), "==", 104);
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.TopRight, 23), "==", 146);
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.TopRight, 31), "==", 146);
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.TopRight, 32), "==", 188);
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.TopRight, 86), "==", 440); // equal to max height
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.TopRight, 91), "==", 440); // larger than max height
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.TopRight, 96), "==", 440); // larger than max height

      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.TopRight, 39), "==", 188); // top right
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.TopLeft, 39), "==", 110); // top left
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.BottomRight, 39), "==", 44); // bottom right
      g_assert_cmpint (hb_ot_math_get_glyph_kerning (font, glyph, MathKern.BottomLeft, 39), "==", 100); // bottom left

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_get_glyph_kernings(){
      Face face;
      Font font;
      uint glyph = default;
      MathKernEntry[] entries = new MathKernEntry[20];
      uint entries_size = (uint)entries.Length;
      uint count = default;

      face = hb_test_open_font_file ("fonts/MathTestFontEmpty.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.TopRight, 0, null, null), "==", 0); // MathGlyphInfo not available
      g_assert_cmpint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.TopLeft, 0, null, null), "==", 0); // MathGlyphInfo not available
      g_assert_cmpint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.BottomRight, 0, null, null), "==", 0); // MathGlyphInfo not available
      g_assert_cmpint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.BottomLeft, 0, null, null), "==", 0); // MathGlyphInfo not available
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial2.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.TopRight, 0, null, null), "==", 0); // MathKernInfo empty
      g_assert_cmpint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.TopLeft, 0, null, null), "==", 0); // MathKernInfo empty
      g_assert_cmpint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.BottomRight, 0, null, null), "==", 0); // MathKernInfo empty
      g_assert_cmpint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.BottomLeft, 0, null, null), "==", 0); // MathKernInfo empty
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial3.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.TopRight, 0, null, null), "==", 0); // MathKernInfoRecords empty
      g_assert_cmpint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.TopLeft, 0, null, null), "==", 0); // MathKernInfoRecords empty
      g_assert_cmpint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.BottomRight, 0, null, null), "==", 0); // MathKernInfoRecords empty
      g_assert_cmpint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.BottomLeft, 0, null, null), "==", 0); // MathKernInfoRecords empty
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontFull.otf");
      font = hb_font_create (face);
      hb_font_set_scale (font, 2000, 1000);
      g_assert_true (hb_font_get_glyph_from_name (font, "I", -1, ref glyph));

      g_assert_cmpint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.TopRight, 0, null, null), "==", 10);
      g_assert_cmpint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.TopLeft, 0, null, null), "==", 3);
      g_assert_cmpint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.BottomRight, 0, null, null), "==", 9);
      g_assert_cmpint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.BottomLeft, 0, null, null), "==", 7);

      count = entries_size;
      g_assert_cmpint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.TopRight, 0, ref count, entries), "==", 10);
      g_assert_cmpint (count, "==", 10);
      g_assert_cmpint (entries[0].MaxCorrectionHeight, "==", 14);
      g_assert_cmpint (entries[0].KernValue, "==", 62);
      g_assert_cmpint (entries[1].MaxCorrectionHeight, "==", 23);
      g_assert_cmpint (entries[1].KernValue, "==", 104);
      g_assert_cmpint (entries[2].MaxCorrectionHeight, "==", 32);
      g_assert_cmpint (entries[2].KernValue, "==", 146);
      g_assert_cmpint (entries[3].MaxCorrectionHeight, "==", 41);
      g_assert_cmpint (entries[3].KernValue, "==", 188);
      g_assert_cmpint (entries[4].MaxCorrectionHeight, "==", 50);
      g_assert_cmpint (entries[4].KernValue, "==", 230);
      g_assert_cmpint (entries[5].MaxCorrectionHeight, "==", 59);
      g_assert_cmpint (entries[5].KernValue, "==", 272);
      g_assert_cmpint (entries[6].MaxCorrectionHeight, "==", 68);
      g_assert_cmpint (entries[6].KernValue, "==", 314);
      g_assert_cmpint (entries[7].MaxCorrectionHeight, "==", 77);
      g_assert_cmpint (entries[7].KernValue, "==", 356);
      g_assert_cmpint (entries[8].MaxCorrectionHeight, "==", 86);
      g_assert_cmpint (entries[8].KernValue, "==", 398);
      g_assert_cmpint (entries[9].MaxCorrectionHeight, "==", int.MaxValue);
      g_assert_cmpint (entries[9].KernValue, "==", 440);

      count = entries_size;
      g_assert_cmpint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.TopLeft, 0, ref count, entries), "==", 3);
      g_assert_cmpint (count, "==", 3);
      g_assert_cmpint (entries[0].MaxCorrectionHeight, "==", 20);
      g_assert_cmpint (entries[0].KernValue, "==", 50);
      g_assert_cmpint (entries[1].MaxCorrectionHeight, "==", 35);
      g_assert_cmpint (entries[1].KernValue, "==", 80);
      g_assert_cmpint (entries[2].MaxCorrectionHeight, "==", int.MaxValue);
      g_assert_cmpint (entries[2].KernValue, "==", 110);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    /* The getter clamps the count to the entries left from the offset.  With a
     * non-zero offset, a count large enough overflowed that clamp.  UINT_MAX is
     * such a count.  It overstates the capacity of the array, which is sized from
     * the total, so it is not a call to make: it is only what sets the overflow
     * off. */
    [Fact]
        public void test_get_glyph_kernings_from_offset(){
      Face face = hb_test_open_font_file ("fonts/MathTestFontFull.otf");
      Font font = hb_font_create (face);
      uint glyph = default;
      MathKernEntry[] all, page;
      uint total = default, count = default;

      hb_font_set_scale (font, 2000, 1000);
      g_assert_true (hb_font_get_glyph_from_name (font, "I", -1, ref glyph));

      total = hb_ot_math_get_glyph_kernings (font, glyph, MathKern.TopRight, 0, null, null);
      g_assert_cmpuint (total, "==", 10);
      all = new MathKernEntry[total];
      page = new MathKernEntry[total];

      count = total;
      g_assert_cmpuint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.TopRight,
    						   0, ref count, all), "==", total);
      g_assert_cmpuint (count, "==", total);

      for (uint start_offset = 0; start_offset <= total + 1; start_offset++)
      {
        uint left = start_offset < total ? total - start_offset : 0;

        for (uint i = 0; i < total; i++)
          page[i] = new MathKernEntry(-1, -1);
        count = uint.MaxValue;
        g_assert_cmpuint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.TopRight,
    						     start_offset, ref count, page), "==", total);
        g_assert_cmpuint (count, "==", left);
        for (uint i = 0; i < left; i++)
        {
          g_assert_cmpint (page[i].MaxCorrectionHeight, "==", all[start_offset + i].MaxCorrectionHeight);
          g_assert_cmpint (page[i].KernValue, "==", all[start_offset + i].KernValue);
        }
        for (uint i = left; i < total; i++)
        {
          g_assert_cmpint (page[i].MaxCorrectionHeight, "==", -1);
          g_assert_cmpint (page[i].KernValue, "==", -1);
        }
      }

      count = uint.MaxValue;
      g_assert_cmpuint (hb_ot_math_get_glyph_kernings (font, glyph, MathKern.TopRight,
    						   uint.MaxValue, ref count, page), "==", total);
      g_assert_cmpuint (count, "==", 0);
      hb_font_destroy (font);
      hb_face_destroy (face);
    }


    private static int get_glyph_assembly_italics_correction(Font font,
    				       uint glyph,
    				       bool horizontal){
      int corr = default;
      hb_ot_math_get_glyph_assembly (font, glyph,
    				 horizontal ? Direction.LeftToRight : Direction.TopToBottom,
    				 0, null, null,
    				 ref corr);
      return corr;
    }

    [Fact]
        public void test_get_glyph_assembly_italics_correction(){
      Face face;
      Font font;
      uint glyph = default;

      face = hb_test_open_font_file ("fonts/MathTestFontEmpty.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (get_glyph_assembly_italics_correction (font, glyph, true), "==", 0); // MathVariants not available
      g_assert_cmpint (get_glyph_assembly_italics_correction (font, glyph, false), "==", 0); // MathVariants not available
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial1.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (get_glyph_assembly_italics_correction (font, glyph, true), "==", 0); // VertGlyphCoverage and HorizGlyphCoverage absent
      g_assert_cmpint (get_glyph_assembly_italics_correction (font, glyph, false), "==", 0); // VertGlyphCoverage and HorizGlyphCoverage absent
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial2.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (get_glyph_assembly_italics_correction (font, glyph, true), "==", 0); // VertGlyphCoverage and HorizGlyphCoverage empty
      g_assert_cmpint (get_glyph_assembly_italics_correction (font, glyph, false), "==", 0); // VertGlyphCoverage and HorizGlyphCoverage empty
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial3.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (get_glyph_assembly_italics_correction (font, glyph, true), "==", 0); // HorizGlyphConstruction and VertGlyphConstruction empty
      g_assert_cmpint (get_glyph_assembly_italics_correction (font, glyph, false), "==", 0);  // HorizGlyphConstruction and VertGlyphConstruction empty
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial4.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (get_glyph_assembly_italics_correction (font, glyph, true), "==", 0);
      g_assert_cmpint (get_glyph_assembly_italics_correction (font, glyph, false), "==", 0);
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontFull.otf");
      font = hb_font_create (face);
      hb_font_set_scale (font, 2000, 1000);
      g_assert_true (hb_font_get_glyph_from_name (font, "arrowleft", -1, ref glyph));
      g_assert_cmpint (get_glyph_assembly_italics_correction (font, glyph, true), "==", 248);
      g_assert_cmpint (get_glyph_assembly_italics_correction (font, glyph, false), "==", 0);
      g_assert_true (hb_font_get_glyph_from_name (font, "arrowup", -1, ref glyph));
      g_assert_cmpint (get_glyph_assembly_italics_correction (font, glyph, true), "==", 0);
      g_assert_cmpint (get_glyph_assembly_italics_correction (font, glyph, false), "==", 662);
      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_get_min_connector_overlap(){
      Face face;
      Font font;

      face = hb_test_open_font_file ("fonts/MathTestFontEmpty.otf");
      font = hb_font_create (face);
      g_assert_cmpint (hb_ot_math_get_min_connector_overlap (font, Direction.LeftToRight), "==", 0); // MathVariants not available
      g_assert_cmpint (hb_ot_math_get_min_connector_overlap (font, Direction.TopToBottom), "==", 0); // MathVariants not available
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial1.otf");
      font = hb_font_create (face);
      hb_font_set_scale (font, 2000, 1000);
      g_assert_cmpint (hb_ot_math_get_min_connector_overlap (font, Direction.LeftToRight), "==", 108);
      g_assert_cmpint (hb_ot_math_get_min_connector_overlap (font, Direction.TopToBottom), "==", 54);
      hb_font_destroy (font);
      hb_face_destroy (face);

      uint[] overlaps = [32767, 32768, 65535];
      for (uint i = 0; i < (uint)overlaps.Length; i++)
      {
        byte[] math_data = new byte[20];
        math_data[1] = 1; math_data[9] = 10; /* MATH version and MathVariants offset. */
        math_data[10] = (byte) (overlaps[i] >> 8);
        math_data[11] = (byte) overlaps[i];
        face = hb_face_builder_create ();
        HB_FACE_ADD_TABLE (face, "MATH", math_data);
        hb_face_set_upem (face, 1000);
        font = hb_font_create (face);
        hb_font_set_scale (font, 2000, 3000);
        g_assert_cmpint (hb_ot_math_get_min_connector_overlap (font, Direction.LeftToRight), "==", overlaps[i] * 2);
        g_assert_cmpint (hb_ot_math_get_min_connector_overlap (font, Direction.TopToBottom), "==", overlaps[i] * 3);
        hb_font_destroy (font);
        hb_face_destroy (face);
      }

    }

    [Fact]
        public void test_get_glyph_variants(){
      Face face;
      Font font;
      uint glyph = default;
      MathGlyphVariant[] variants = new MathGlyphVariant[20];
      uint variantsSize = (uint)variants.Length;
      uint count = default;
      uint offset = 0;

      face = hb_test_open_font_file ("fonts/MathTestFontEmpty.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_variants (font, glyph, Direction.RightToLeft, 0, null, null), "==", 0);
      g_assert_cmpint (hb_ot_math_get_glyph_variants (font, glyph, Direction.BottomToTop, 0, null, null), "==", 0);
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial1.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_variants (font, glyph, Direction.RightToLeft, 0, null, null), "==", 0);
      g_assert_cmpint (hb_ot_math_get_glyph_variants (font, glyph, Direction.BottomToTop, 0, null, null), "==", 0);
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial2.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_variants (font, glyph, Direction.RightToLeft, 0, null, null), "==", 0);
      g_assert_cmpint (hb_ot_math_get_glyph_variants (font, glyph, Direction.BottomToTop, 0, null, null), "==", 0);
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial3.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_variants (font, glyph, Direction.RightToLeft, 0, null, null), "==", 0);
      g_assert_cmpint (hb_ot_math_get_glyph_variants (font, glyph, Direction.BottomToTop, 0, null, null), "==", 0);
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial4.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_variants (font, glyph, Direction.RightToLeft, 0, null, null), "==", 0);
      g_assert_cmpint (hb_ot_math_get_glyph_variants (font, glyph, Direction.BottomToTop, 0, null, null), "==", 0);
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontFull.otf");
      font = hb_font_create (face);
      hb_font_set_scale (font, 2000, 1000);

      g_assert_true (hb_font_get_glyph_from_name (font, "arrowleft", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_variants (font,
    						 glyph,
    						 Direction.BottomToTop,
    						 0,
    						 null,
    						 null), "==", 0);
      g_assert_cmpint (hb_ot_math_get_glyph_variants (font,
    						 glyph,
    						 Direction.RightToLeft,
    						 0,
    						 null,
    						 null), "==", 3);

      g_assert_true (hb_font_get_glyph_from_name (font, "arrowup", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_variants (font,
    						 glyph,
    						 Direction.BottomToTop,
    						 0,
    						 null,
    						 null), "==", 4);
      g_assert_cmpint (hb_ot_math_get_glyph_variants (font,
    						 glyph,
    						 Direction.RightToLeft,
    						 0,
    						 null,
    						 null), "==", 0);

      g_assert_true (hb_font_get_glyph_from_name (font, "arrowleft", -1, ref glyph));
      do {
        count = variantsSize;
        hb_ot_math_get_glyph_variants (font,
    				   glyph,
    				   Direction.RightToLeft,
    				   offset,
    				   ref count,
    				   variants);
        offset += count;
      } while (count == variantsSize);
      g_assert_cmpint (offset, "==", 3);
      g_assert_true (hb_font_get_glyph_from_name (font, "uni2190_size2", -1, ref glyph));
      g_assert_cmpint (variants[0].Glyph, "==", glyph);
      g_assert_cmpint (variants[0].Advance, "==", 4302);
      g_assert_true (hb_font_get_glyph_from_name (font, "uni2190_size3", -1, ref glyph));
      g_assert_cmpint (variants[1].Glyph, "==", glyph);
      g_assert_cmpint (variants[1].Advance, "==", 4802);
      g_assert_true (hb_font_get_glyph_from_name (font, "uni2190_size4", -1, ref glyph));
      g_assert_cmpint (variants[2].Glyph, "==", glyph);
      g_assert_cmpint (variants[2].Advance, "==", 5802);

      g_assert_true (hb_font_get_glyph_from_name (font, "arrowup", -1, ref glyph));
      offset = 0;
      do {
        count = variantsSize;
        hb_ot_math_get_glyph_variants (font,
    				   glyph,
    				   Direction.BottomToTop,
    				   offset,
    				   ref count,
    				   variants);
        offset += count;
      } while (count == variantsSize);
      g_assert_cmpint (offset, "==", 4);
      g_assert_true (hb_font_get_glyph_from_name (font, "uni2191_size2", -1, ref glyph));
      g_assert_cmpint (variants[0].Glyph, "==", glyph);
      g_assert_cmpint (variants[0].Advance, "==", 2251);
      g_assert_true (hb_font_get_glyph_from_name (font, "uni2191_size3", -1, ref glyph));
      g_assert_cmpint (variants[1].Glyph, "==", glyph);
      g_assert_cmpint (variants[1].Advance, "==", 2501);
      g_assert_true (hb_font_get_glyph_from_name (font, "uni2191_size4", -1, ref glyph));
      g_assert_cmpint (variants[2].Glyph, "==", glyph);
      g_assert_cmpint (variants[2].Advance, "==", 3001);
      g_assert_true (hb_font_get_glyph_from_name (font, "uni2191_size5", -1, ref glyph));
      g_assert_cmpint (variants[3].Glyph, "==", glyph);
      g_assert_cmpint (variants[3].Advance, "==", 3751);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }

    [Fact]
        public void test_get_glyph_assembly(){
      Face face;
      Font font;
      uint glyph = default;
      MathGlyphPart[] parts = new MathGlyphPart[20];
      uint partsSize = (uint)parts.Length;
      uint count = default;
      uint offset = 0;

      face = hb_test_open_font_file ("fonts/MathTestFontEmpty.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_assembly (font, glyph, Direction.RightToLeft, 0, null, null, null), "==", 0);
      g_assert_cmpint (hb_ot_math_get_glyph_assembly (font, glyph, Direction.BottomToTop, 0, null, null, null), "==", 0);
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial1.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_assembly (font, glyph, Direction.RightToLeft, 0, null, null, null), "==", 0);
      g_assert_cmpint (hb_ot_math_get_glyph_assembly (font, glyph, Direction.BottomToTop, 0, null, null, null), "==", 0);
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial2.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_assembly (font, glyph, Direction.RightToLeft, 0, null, null, null), "==", 0);
      g_assert_cmpint (hb_ot_math_get_glyph_assembly (font, glyph, Direction.BottomToTop, 0, null, null, null), "==", 0);
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial3.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_assembly (font, glyph, Direction.RightToLeft, 0, null, null, null), "==", 0);
      g_assert_cmpint (hb_ot_math_get_glyph_assembly (font, glyph, Direction.BottomToTop, 0, null, null, null), "==", 0);
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontPartial4.otf");
      font = hb_font_create (face);
      g_assert_true (hb_font_get_glyph_from_name (font, "space", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_assembly (font, glyph, Direction.RightToLeft, 0, null, null, null), "==", 0);
      g_assert_cmpint (hb_ot_math_get_glyph_assembly (font, glyph, Direction.BottomToTop, 0, null, null, null), "==", 0);
      hb_font_destroy (font);
      hb_face_destroy (face);

      face = hb_test_open_font_file ("fonts/MathTestFontFull.otf");
      font = hb_font_create (face);
      hb_font_set_scale (font, 2000, 1000);

      g_assert_true (hb_font_get_glyph_from_name (font, "arrowright", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_assembly (font,
    						 glyph,
    						 Direction.BottomToTop,
    						 0,
    						 null,
    						 null,
    						 null), "==", 0);
      g_assert_cmpint (hb_ot_math_get_glyph_assembly (font,
    						 glyph,
    						 Direction.RightToLeft,
    						 0,
    						 null,
    						 null,
    						 null), "==", 3);

      g_assert_true (hb_font_get_glyph_from_name (font, "arrowdown", -1, ref glyph));
      g_assert_cmpint (hb_ot_math_get_glyph_assembly (font,
    						 glyph,
    						 Direction.BottomToTop,
    						 0,
    						 null,
    						 null,
    						 null), "==", 5);
      g_assert_cmpint (hb_ot_math_get_glyph_assembly (font,
    						 glyph,
    						 Direction.RightToLeft,
    						 0,
    						 null,
    						 null,
    						 null), "==", 0);

      g_assert_true (hb_font_get_glyph_from_name (font, "arrowright", -1, ref glyph));
      do {
        count = partsSize;
        hb_ot_math_get_glyph_assembly (font,
    				   glyph,
    				   Direction.RightToLeft,
    				   offset,
    				   ref count,
    				   parts,
    				   null);
        offset += count;
      } while (count == partsSize);
      g_assert_cmpint (offset, "==", 3);
      g_assert_true (hb_font_get_glyph_from_name (font, "left", -1, ref glyph));
      g_assert_cmpint (parts[0].Glyph, "==", glyph);
      g_assert_cmpint (parts[0].StartConnectorLength, "==", 800);
      g_assert_cmpint (parts[0].EndConnectorLength, "==", 384);
      g_assert_cmpint (parts[0].FullAdvance, "==", 2000);
      g_assert_true ((parts[0].Flags & MathGlyphPartFlags.Extender) == 0);
      g_assert_true (hb_font_get_glyph_from_name (font, "horizontal", -1, ref glyph));
      g_assert_cmpint (parts[1].Glyph, "==", glyph);
      g_assert_cmpint (parts[1].StartConnectorLength, "==", 524);
      g_assert_cmpint (parts[1].EndConnectorLength, "==", 800);
      g_assert_cmpint (parts[1].FullAdvance, "==", 2000);
      g_assert_true ((parts[1].Flags & MathGlyphPartFlags.Extender) != 0);
      g_assert_true (hb_font_get_glyph_from_name (font, "right", -1, ref glyph));
      g_assert_cmpint (parts[2].Glyph, "==", glyph);
      g_assert_cmpint (parts[2].StartConnectorLength, "==", 316);
      g_assert_cmpint (parts[2].EndConnectorLength, "==", 454);
      g_assert_cmpint (parts[2].FullAdvance, "==", 2000);
      g_assert_true ((parts[2].Flags & MathGlyphPartFlags.Extender) == 0);

      g_assert_true (hb_font_get_glyph_from_name (font, "arrowdown", -1, ref glyph));
      offset = 0;
      do {
        count = partsSize;
        hb_ot_math_get_glyph_assembly (font,
    				   glyph,
    				   Direction.BottomToTop,
    				   offset,
    				   ref count,
    				   parts,
    				   null);
        offset += count;
      } while (count == partsSize);
      g_assert_cmpint (offset, "==", 5);
      g_assert_true (hb_font_get_glyph_from_name (font, "bottom", -1, ref glyph));
      g_assert_cmpint (parts[0].Glyph, "==", glyph);
      g_assert_cmpint (parts[0].StartConnectorLength, "==", 365);
      g_assert_cmpint (parts[0].EndConnectorLength, "==", 158);
      g_assert_cmpint (parts[0].FullAdvance, "==", 1000);
      g_assert_true ((parts[0].Flags & MathGlyphPartFlags.Extender) == 0);
      g_assert_true (hb_font_get_glyph_from_name (font, "vertical", -1, ref glyph));
      g_assert_cmpint (parts[1].Glyph, "==", glyph);
      g_assert_cmpint (parts[1].StartConnectorLength, "==", 227);
      g_assert_cmpint (parts[1].EndConnectorLength, "==", 365);
      g_assert_cmpint (parts[1].FullAdvance, "==", 1000);
      g_assert_true ((parts[1].Flags & MathGlyphPartFlags.Extender) != 0);
      g_assert_true (hb_font_get_glyph_from_name (font, "center", -1, ref glyph));
      g_assert_cmpint (parts[2].Glyph, "==", glyph);
      g_assert_cmpint (parts[2].StartConnectorLength, "==", 54);
      g_assert_cmpint (parts[2].EndConnectorLength, "==", 158);
      g_assert_cmpint (parts[2].FullAdvance, "==", 1000);
      g_assert_true ((parts[2].Flags & MathGlyphPartFlags.Extender) == 0);
      g_assert_true (hb_font_get_glyph_from_name (font, "vertical", -1, ref glyph));
      g_assert_cmpint (parts[3].Glyph, "==", glyph);
      g_assert_cmpint (parts[3].StartConnectorLength, "==", 400);
      g_assert_cmpint (parts[3].EndConnectorLength, "==", 296);
      g_assert_cmpint (parts[3].FullAdvance, "==", 1000);
      g_assert_true ((parts[1].Flags & MathGlyphPartFlags.Extender) != 0);
      g_assert_true (hb_font_get_glyph_from_name (font, "top", -1, ref glyph));
      g_assert_cmpint (parts[4].Glyph, "==", glyph);
      g_assert_cmpint (parts[4].StartConnectorLength, "==", 123);
      g_assert_cmpint (parts[4].EndConnectorLength, "==", 192);
      g_assert_cmpint (parts[4].FullAdvance, "==", 1000);
      g_assert_true ((parts[4].Flags & MathGlyphPartFlags.Extender) == 0);

      hb_font_destroy (font);
      hb_face_destroy (face);
    }
}
