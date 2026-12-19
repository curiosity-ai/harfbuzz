// Port of the kern parts of hb-ot-layout.cc (hb_ot_layout_has_kerning, has_machine_kerning,
// has_cross_kerning, hb_ot_layout_kern). The table itself (OT::kern over AAT::KerxTable, formats 0-3)
// lives in OT/Aat/Kerx.cs.
using HarfBuzz.OT.Aat;
using HarfBuzz.OT.Shape;

namespace HarfBuzz.OT.Layout;

internal static class Kern
{
    /// <summary><c>hb_ot_layout_has_kerning</c>.</summary>
    public static bool HasData(Face face) => R.U32(face.Aat.Kern.Span, 0) != 0;

    /// <summary><c>hb_ot_layout_has_machine_kerning</c>.</summary>
    public static bool HasStateMachine(Face face) => KerxTable.KernHasStateMachine(face.Aat.Kern.Span);

    /// <summary><c>hb_ot_layout_has_cross_kerning</c>.</summary>
    public static bool HasCrossStream(Face face) => KerxTable.KernHasCrossStream(face.Aat.Kern.Span);

    /// <summary><c>hb_ot_layout_kern</c>.</summary>
    public static void Apply(ShapePlan plan, Font font, Buffer buffer)
    {
        if (buffer.Messaging && !buffer.Message(font, "start table kern"))
        {
            return;
        }
        var c = new AatApplyContext(plan, font, buffer, font.Face.Aat.Kern.Span);
        KerxTable.ApplyKern(ref c, font.Face.Aat.KernAccel);
        if (buffer.Messaging)
        {
            buffer.Message(font, "end table kern");
        }
    }
}
