#!/usr/bin/env python3
"""Mechanical first pass of porting an upstream HarfBuzz API test (test/api/test-*.c) to C#.

The output compiles against tests/HarfBuzz.Tests/Upstream/HbApi.cs, a shim that maps the C
functions onto the C# API, so the test bodies (and their expected values) stay as upstream wrote
them. The result is then fixed by hand where C does not translate (casts, arrays, macros).

usage: scripts/port-api-test.py .references/harfbuzz/test/api/test-set.c ClassName > out.cs
"""
import re
import sys

src_path, cls = sys.argv[1], sys.argv[2]
src = open(src_path, encoding="utf-8").read()

# Drop the license comment and includes.
src = re.sub(r"^/\*.*?\*/\s*", "", src, count=1, flags=re.S)
src = re.sub(r"^#include.*$", "", src, flags=re.M)

# Facts: functions registered in main.
facts = set(re.findall(r"hb_test_add\s*\(\s*(\w+)\s*\)", src))
data_facts = re.findall(r"hb_test_add_data\w*\s*\(([^;]*)\)\s*;", src)

# Drop main.
src = re.sub(r"\nint\s*\nmain\s*\(.*", "\n", src, flags=re.S)

types = [
    (r"\bconst\s+hb_set_t\s*\*", "Set "),
    (r"\bhb_set_t\s*\*", "Set "),
    (r"\bconst\s+hb_map_t\s*\*", "Map "),
    (r"\bhb_map_t\s*\*", "Map "),
    (r"\bhb_face_t\s*\*", "Face "),
    (r"\bhb_font_t\s*\*", "Font "),
    (r"\bhb_blob_t\s*\*", "Blob "),
    (r"\bhb_buffer_t\s*\*", "Buffer "),
    (r"\bhb_codepoint_t\b", "uint"),
    (r"\bhb_ot_math_kern_entry_t\b", "MathKernEntry"),
    (r"\bhb_font_extents_t\b", "FontExtents"),
    (r"\bhb_segment_properties_t\b", "SegmentProperties"),
    (r"\bHB_SEGMENT_PROPERTIES_DEFAULT\b", "default"),
    (r"\bhb_shape_plan_t\s*\*", "ShapePlan "),
    (r"\bhb_feature_t\b", "Feature"),
    (r"\bhb_glyph_extents_t\b", "GlyphExtents"),
    (r"\bhb_direction_t\b", "Direction"),
    (r"\bhb_ot_math_glyph_variant_t\b", "MathGlyphVariant"),
    (r"\bhb_ot_math_glyph_part_t\b", "MathGlyphPart"),
    (r"\bhb_tag_t\b", "uint"),
    (r"\bhb_position_t\b", "int"),
    (r"\bhb_bool_t\b", "bool"),
    (r"\bunsigned\s+int\b", "uint"),
    (r"\bunsigned\b", "uint"),
    (r"\buint32_t\b", "uint"),
    (r"\bint32_t\b", "int"),
    (r"\bconst\s+char\s*\*", "string "),
    (r"\bchar\s*\*", "string "),
    (r"\bNULL\b", "null"),
    (r"\bTRUE\b", "true"),
    (r"\bFALSE\b", "false"),
    (r"\bstatic\s+const\b", "const"),
]
for a, b in types:
    src = re.sub(a, b, src)

# Enum constants: HB_OT_MATH_CONSTANT_AXIS_HEIGHT -> MathConstant.AxisHeight.
def pascal(words):
    return "".join(w.capitalize() for w in words.lower().split("_"))

enums = [
    ("HB_OT_MATH_CONSTANT_", "MathConstant"),
    ("HB_OT_MATH_KERN_", "MathKern"),
    ("HB_OT_MATH_GLYPH_PART_FLAG_", "MathGlyphPartFlags"),
    ("HB_OT_NAME_ID_", "OtNameId"),
    ("HB_OT_META_TAG_", "OtMetaTag"),
    ("HB_STYLE_TAG_", "StyleTag"),
    ("HB_OT_METRICS_TAG_", "MetricsTag"),
    ("HB_OT_LAYOUT_BASELINE_TAG_", "LayoutBaselineTag"),
    ("HB_OT_BITS_TAG_", "OtBitsTag"),
    ("HB_SCRIPT_", "Script"),
    ("HB_OT_NUMBER_TAG_", "OtNumberTag"),
]
for prefix, cs in enums:
    src = re.sub(r"\b" + prefix + r"([A-Z0-9_]+)\b", lambda m, cs=cs: f"{cs}.{pascal(m.group(1))}", src)
directions = {"LTR": "LeftToRight", "RTL": "RightToLeft", "TTB": "TopToBottom", "BTT": "BottomToTop", "INVALID": "Invalid"}
src = re.sub(r"\bHB_DIRECTION_(LTR|RTL|TTB|BTT|INVALID)\b", lambda m: "Direction." + directions[m.group(1)], src)
src = re.sub(r"\bINT32_MAX\b", "int.MaxValue", src)
# Struct fields: entries[0].max_correction_height -> entries[0].MaxCorrectionHeight.
parts = re.split(r'("(?:[^"\\\\]|\\\\.)*"|/\*.*?\*/|//[^\n]*)', src, flags=re.S)
src = "".join(p if i % 2 else re.sub(r"(?<=[\w\]])\.([a-z]+(?:_[a-z0-9]+)+|[a-z]+)\b(?!\s*\()", lambda m: "." + pascal(m.group(1)), p) for i, p in enumerate(parts))

# Function definitions: "static void\nname (args)" or "static void name (args)".
def fn(m):
    ret, name, args = m.group(1), m.group(2), m.group(3).strip()
    if args == "void":
        args = ""
    if name in facts:
        return f"[Fact]\n    public void {name}({args})"
    return f"private static {ret} {name}({args})"

src = re.sub(r"(?:static\s+)?(?:inline\s+)?(void|bool|uint|int|Set|Map|Face|Font)\s*\n?\s*(test_\w+|\w+)\s*\(([^)]*)\)\s*(?=\{)", fn, src)

# Address-of arguments become ref.
src = re.sub(r"([(,]\s*)&(\w+)", r"\1ref \2", src)

# g_assert_cmp*(a, OP, b) -> g_assert_cmp*(a, "OP", b)
src = re.sub(r"(g_assert_cmp\w+\s*\([^;]*?),\s*(==|!=|<=|>=|<|>)\s*,", r'\1, "\2",', src)

# Arrays.
src = re.sub(r"\b(FontExtents|GlyphExtents)\s+(\w+)\s*=\s*\{\s*0?\s*\}\s*;", r"\1 \2 = default;", src)
src = re.sub(r"\bhb_variation_t\s+(\w+)\s*=\s*\{\s*(.*?)\s*,\s*([^,}]*?)\s*\}\s*;", r"Variation \1 = new(new Tag(\2), \3);", src)
def sized_array(m):
    ty, name, size, body = m.group(1), m.group(2), m.group(3), m.group(4)
    vals = [v.strip() for v in body.split(",") if v.strip()]
    if size.isdigit() and len(vals) < int(size):
        vals += ["0"] * (int(size) - len(vals))
    return f"{ty}[] {name} = [{', '.join(vals)}];"
src = re.sub(r"\b(uint|int|float|bool)\s+(\w+)\s*\[\s*(\w*)\s*\]\s*=\s*\{([^;]*)\}\s*;", sized_array, src)
src = re.sub(r"\b(uint|int|float|bool)\s+(\w+)\s*\[\s*\w*\s*\]\s*=\s*\{([^;]*)\}\s*;", r"\1[] \2 = [\3];", src)
src = re.sub(r"\b(uint|int|float|bool|MathKernEntry|MathGlyphVariant|MathGlyphPart|GlyphExtents)\s+(\w+)\s*\[\s*(\w+)\s*\]\s*;", r"\1[] \2 = new \1[\3];", src)
src = re.sub(r"\bchar\s+(\w+)\s*\[\s*(\w+)\s*\]\s*;", r"char[] \1 = new char[\2];", src)
tables = set(re.findall(r"HB_FACE_ADD_TABLE\s*\(\s*\w+\s*,\s*\"[^\"]*\"\s*,\s*(\w+)\s*\)", src))
def char_array(m):
    name, size, body = m.group(1), m.group(2), re.sub(r"/\*.*?\*/", "", m.group(3), flags=re.S)
    values = [re.sub(r"^\(char\)\s*", "", v.strip()) for v in body.split(",") if v.strip()]
    if size.isdigit() and len(values) < int(size):
        values += ["0"] * (int(size) - len(values))
    if name in tables:
        return f"byte[] {name} = [" + ", ".join(f"(byte){v}" for v in values) + "];"
    return f"char[] {name} = [" + ", ".join(f"(char){v}" for v in values) + "];"
src = re.sub(r"\bchar\s+(\w+)\s*\[\s*(\w*)\s*\]\s*=\s*\{([^;]*)\}\s*;", char_array, src)
src = re.sub(r"sizeof\s*\((\w+)\)", r"(uint)\1.Length", src)
src = re.sub(r"G_N_ELEMENTS\s*\(\s*(\w+)\s*\)", r"(uint)\1.Length", src)

# Uninitialized locals get their default (C# requires definite assignment).
src = re.sub(r"^(\s*)(FontExtents|GlyphExtents)\s+(\w+)\s*;", r"\1\2 \3 = default;", src, flags=re.M)
src = re.sub(r"^(\s*)(uint|int|bool|float|double)\s+(\w+(?:\s*,\s*\w+)*)\s*;", lambda m: m.group(1) + m.group(2) + " " + ", ".join(v.strip() + " = default" for v in m.group(3).split(",")) + ";", src, flags=re.M)

src = re.sub(r"\bconst (\w+)\[\] ", r"\1[] ", src)
src = re.sub(r"(\d)\.F\b", r"\1f", src)
src = re.sub(r"(?<![\w.])(\d+)\.(?![\w.])", r"\1.0", src)

body = "\n".join("    " + l if l.strip() else "" for l in src.strip().splitlines())
print(f"""// Port of test/api/{src_path.split('/')[-1]} (first pass by scripts/port-api-test.py).
using static HarfBuzz.Tests.Upstream.HbApi;

namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822, xUnit1013

public sealed class {cls}
{{
{body}
}}""")
if data_facts:
    print("// data tests: " + "; ".join(data_facts), file=sys.stderr)
