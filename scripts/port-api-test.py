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
src = re.sub(r"\b(uint|int|float|bool)\s+(\w+)\s*\[\s*\w*\s*\]\s*=\s*\{([^;]*)\}\s*;", r"\1[] \2 = [\3];", src)
src = re.sub(r"\b(uint|int|float|bool)\s+(\w+)\s*\[\s*(\w+)\s*\]\s*;", r"\1[] \2 = new \1[\3];", src)
src = re.sub(r"G_N_ELEMENTS\s*\(\s*(\w+)\s*\)", r"(uint)\1.Length", src)

# Uninitialized locals get their default (C# requires definite assignment).
src = re.sub(r"^(\s*)(uint|int|bool|float|double)\s+(\w+(?:\s*,\s*\w+)*)\s*;", lambda m: m.group(1) + m.group(2) + " " + ", ".join(v.strip() + " = default" for v in m.group(3).split(",")) + ";", src, flags=re.M)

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
