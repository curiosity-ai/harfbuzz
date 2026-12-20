using Xunit;

namespace HarfBuzz.Tests.SubsetSuite;

/// <summary>
/// The upstream subset suites (test/subset/data/tests/*.tests): every output font is compared
/// byte for byte with upstream's expected font, as run-tests.py does. Each suite must keep at least
/// its recorded pass count (raise the baselines as the port progresses); failures are written to
/// TestResults/subset-*.txt.
/// </summary>
public sealed class SubsetSuiteTests
{
    // Minimum number of byte-identical outputs per suite; see TODO.md's subsetting section.
    internal static readonly Dictionary<string, int> Baselines = new()
    {
        ["basics"] = 84, // of 84
        ["bidi"] = 4, // of 4
        ["cmap"] = 10, // of 10
        ["cmap14"] = 112, // of 112
        ["cmap4_overflow"] = 1, // of 1
        ["cmap_identity_delta"] = 3, // of 3
        ["preprocess"] = 1, // of 1
        ["full-font"] = 48, // of 48
        ["cff-full-font"] = 24, // of 24
        ["japanese"] = 21, // of 21
        ["cff-japanese"] = 16, // of 16
        ["cff.notoserifmyanmar"] = 1, // of 1
        ["glyf_bug_3131"] = 4, // of 4
        ["layout"] = 10, // of 10
        ["layout.gpos"] = 12, // of 12
        ["layout.gpos2"] = 20, // of 20
        ["layout.gpos3"] = 10, // of 10
        ["layout.gpos4"] = 20, // of 20
        ["layout.gpos5"] = 20, // of 20
        ["layout.gpos6"] = 20, // of 20
        ["layout.gpos8"] = 18, // of 18
        ["layout.gpos8.amiri"] = 10, // of 10
        ["layout.gpos9"] = 6, // of 6
        ["layout.gsub3"] = 8, // of 8
        ["layout.gsub5"] = 30, // of 30
        ["layout.gsub5_format2"] = 4, // of 4
        ["layout.gsub6"] = 18, // of 18
        ["layout.gsub6.empty_input_classdef"] = 12, // of 12
        ["layout.gsub8"] = 18, // of 18
        ["layout.gdef"] = 15, // of 15
        ["layout.gdef.glyphset"] = 6, // of 6
        ["layout.khmer"] = 6, // of 6
        ["layout.context"] = 30, // of 30
        ["layout.context_format2"] = 2, // of 2
        ["layout.gdef-varstore"] = 12, // of 12
        ["layout.gdef-attachlist"] = 12, // of 12
        ["layout.markfilteringset"] = 1, // of 1
        ["layout.notonastaliqurdu"] = 28, // of 28
        ["layout.tinos"] = 8, // of 8
        ["layout.duplicate_features"] = 6, // of 6
        ["layout.feature_dedup"] = 1, // of 1
        ["layout.feature_dedup_instance"] = 5, // of 5
        ["layout.unsorted_featurelist"] = 6, // of 6
        ["layout.drop_feature"] = 3, // of 3
        ["no_layout_closure"] = 2, // of 2
        ["expanded_single_subst"] = 1, // of 1
        ["nested_context_closure"] = 1, // of 1
        ["sbix"] = 12, // of 12
        ["colr"] = 28, // of 28
        ["colr_glyphs"] = 4, // of 4
        ["math"] = 12, // of 12
        ["math_coverage_offset"] = 5, // of 5
        ["subset_base"] = 2, // of 2
        ["subset_base_v1"] = 2, // of 2
        ["colrv1"] = 52, // of 52
        ["colrv1_subset_varstore"] = 12, // of 12
        ["colr_with_components"] = 4, // of 4
        ["cbdt"] = 112, // of 112
        ["variable"] = 4, // of 4
        ["avar2_region_endpoints"] = 0, // of 6
        ["avar2_region_endpoints_negative"] = 0, // of 6
        ["avar_input_precision"] = 10, // of 10
        ["glyph_names"] = 4, // of 4
        ["glyph_map"] = 1, // of 1
        ["post"] = 10, // of 10
        ["32bit_var_store"] = 16, // of 16
        ["pin_all_at_default"] = 2, // of 2
        ["instantiate_base"] = 2, // of 2
        ["instantiate_colrv1"] = 8, // of 8
        ["colrv1_alpha_instance"] = 3, // of 3
        ["instantiate_glyf"] = 4, // of 4
        ["instantiate_cff2"] = 1, // of 1
        ["instantiate_cff2_partial"] = 16, // of 16
        ["downgrade_cff2"] = 0, // of 2
        ["instantiate_cff2_tsb"] = 1, // of 1
        ["full_instance"] = 4, // of 4
        ["instance_feature_variations"] = 2, // of 2
        ["instance_no_double_free"] = 2, // of 2
        ["mvar_full_instance"] = 2, // of 2
        ["instance_comp_glyph_empty_child"] = 1, // of 1
        ["post_apply_mvar_delta"] = 1, // of 1
        ["apply_cvar_delta"] = 4, // of 4
        ["collect_name_ids"] = 1, // of 1
        ["feature_params_variations"] = 5, // of 5
        ["feature_params_alternate"] = 1, // of 1
        ["instantiate_cff2_update_metrics"] = 2, // of 2
        ["layout.empty_ligature_offset"] = 1, // of 1
        ["glyf_partial_instancing"] = 2, // of 2
        ["glyf_iup_retry"] = 1, // of 1
        ["glyf_iup_large_contour"] = 1, // of 1
        ["hvar_partial_instance_implicit_map"] = 4, // of 4
        ["mvar_partial_instance"] = 6, // of 6
        ["mvar_partial_instance_record_size"] = 1, // of 1
        ["update_def_wght"] = 4, // of 4
        ["feature_variations_partial_instance"] = 4, // of 4
        ["gdef_partial_instance"] = 2, // of 2
        ["value_format_partial_instance"] = 4, // of 4
        ["feature_variation_instance_collect_lookups"] = 2, // of 2
        ["sync_vmetrics"] = 2, // of 2
        ["empty_region_vardata"] = 4, // of 4
        ["colrv1_partial_instance"] = 1, // of 1
        ["instantiate_gvar_padding"] = 2, // of 2
        ["avar2_full_instance"] = 2, // of 2
        ["avar2_null_varstore_partial_instance"] = 0, // of 1
        ["subset_gvar_padding"] = 1, // of 1
        ["iftb_requirements"] = 6, // of 6
        ["downgrade_cff2_iftb"] = 0, // of 1
        ["retain-num-glyphs"] = 4, // of 4
    };

    public static TheoryData<string> Suites()
    {
        TheoryData<string> data = [];
        foreach (string s in SubsetSuiteRunner.SuiteNames()) data.Add(s);
        return data;
    }

    [Theory]
    [MemberData(nameof(Suites))]
    public void Suite(string suite)
    {
        SubsetSuiteResult result = SubsetSuiteRunner.Run(suite);
        string dir = Path.Combine(AppContext.BaseDirectory, "TestResults");
        Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, $"subset-{suite}.txt"), [result.ToString(), .. result.Failures]);
        TestContext.Current.SendDiagnosticMessage(result.ToString());
        Assert.True(Baselines.ContainsKey(suite), $"no baseline for subset suite {suite}");
        Assert.True(result.Passed >= Baselines[suite], result.ToString());
    }
}
