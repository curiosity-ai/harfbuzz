// Port of skrifa 0.40 outline/glyf/hint/instance.rs.
namespace HarfBuzz.Raster.Hinting.TrueType;

/// <summary>
/// A TrueType hinting instance for one size: the function and instruction definitions from fpgm, and
/// the CVT, storage area, twilight zone and graphics state left by prep. Reconfiguring reuses its buffers.
/// </summary>
internal sealed class TtHintInstance
{
    private Definition[] _functions = [];
    private Definition[] _instructions = [];
    private int _functionCount, _instructionCount;
    private int[] _cvt = [];
    private int _cvtCount;
    private int[] _storage = [];
    private int _storageCount;
    private RetainedGraphicsState _graphics = RetainedGraphicsState.Default;
    private TtPoint[] _twilightScaled = [];
    private TtPoint[] _twilightOriginal = [];
    private byte[] _twilightFlags = [];
    private int _twilightCount;
    private readonly ushort[] _twilightContours = new ushort[1];
    private int _axisCount;
    private int _maxStack;
    private int[] _stackBuffer = [];
    public readonly TtEngine Engine = new();

    public int CvtCount => _cvtCount;

    public int StorageCount => _storageCount;

    public int TwilightCount => _twilightCount;

    public int MaxStack => _maxStack;

    /// <summary>Runs fpgm and prep for the given 16.16 scale and ppem; false when either fails (skrifa then does not hint).</summary>
    public bool Reconfigure(TtOutlines outlines, int scale, int ppem, HintingTarget target, short[] coords, int coordCount)
    {
        Setup(outlines, scale, coords.AsSpan(0, coordCount));
        Engine.Twilight.Set([], 0, _twilightOriginal, _twilightScaled, _twilightFlags, 0, _twilightCount, _twilightContours, 0, 1);
        _twilightContours[0] = (ushort)_twilightCount;
        Engine.Glyph.Clear();
        Grow(ref _stackBuffer, _maxStack);
        Array.Clear(_stackBuffer, 0, _maxStack);
        var graphics = RetainedGraphicsState.Create(scale, ppem, target);
        Engine.Setup(
            outlines.CvtLength,
            outlines.Fpgm, outlines.Prep, default, TtProgram.Font,
            graphics,
            new DefinitionMap { Defs = _functions, Count = _functionCount, IsMutable = true },
            new DefinitionMap { Defs = _instructions, Count = _instructionCount, IsMutable = true },
            CowSlice.NewMut(_cvt, _cvtCount),
            CowSlice.NewMut(_storage, _storageCount),
            _stackBuffer, _maxStack,
            _axisCount, coords, coordCount, false);
        try
        {
            Engine.RunProgram(TtProgram.Font, false);
            Engine.RunProgram(TtProgram.ControlValue, false);
        }
        catch (HintException)
        {
            return false;
        }
        catch (IndexOutOfRangeException)
        {
            return false;
        }
        _graphics = Engine.Retained;
        return true;
    }

    public bool IsEnabled => (_graphics.InstructControl & 1) == 0;

    public bool BackwardCompatibility =>
        _graphics.Target.HasPreserveLinearMetrics || (_graphics.Target.IsSmooth && (_graphics.InstructControl & 0x4) == 0);

    /// <summary>
    /// Runs a glyph program over the glyph zone already set up in <c>Engine.Glyph</c>. The scratch arrays
    /// receive the per-glyph copies of the twilight zone, CVT and storage. Returns false on a program error
    /// (the points keep what the program did up to it).
    /// </summary>
    public bool Hint(TtOutlines outlines, TtGlyphScratch scratch, ReadOnlyMemory<byte> bytecode, bool isComposite, short[] coords, int coordCount, out bool backwardCompatibility)
    {
        int n = _twilightCount;
        _twilightOriginal.AsSpan(0, n).CopyTo(scratch.TwilightOriginal);
        _twilightScaled.AsSpan(0, n).CopyTo(scratch.TwilightScaled);
        _twilightFlags.AsSpan(0, n).CopyTo(scratch.TwilightFlags);
        Engine.Twilight.Set([], 0, scratch.TwilightOriginal, scratch.TwilightScaled, scratch.TwilightFlags, 0, n, _twilightContours, 0, 1);
        Engine.Setup(
            outlines.CvtLength,
            outlines.Fpgm, outlines.Prep, bytecode, TtProgram.Glyph,
            _graphics,
            new DefinitionMap { Defs = _functions, Count = _functionCount, IsMutable = false },
            new DefinitionMap { Defs = _instructions, Count = _instructionCount, IsMutable = false },
            CowSlice.New(_cvt, scratch.Cvt, _cvtCount),
            CowSlice.New(_storage, scratch.Storage, _storageCount),
            scratch.Stack, _maxStack,
            _axisCount, coords, coordCount, isComposite);
        bool ok = true;
        try
        {
            Engine.RunProgram(TtProgram.Glyph, false);
        }
        catch (HintException)
        {
            ok = false;
        }
        catch (IndexOutOfRangeException)
        {
            ok = false;
        }
        backwardCompatibility = Engine.BackwardCompatibility;
        return ok;
    }

    private void Setup(TtOutlines outlines, int scale, ReadOnlySpan<short> coords)
    {
        _axisCount = outlines.AxisCount;
        _functionCount = outlines.MaxFunctionDefs;
        Grow(ref _functions, _functionCount);
        Array.Clear(_functions, 0, _functionCount);
        // skrifa resizes (without clearing) the instruction definitions; fpgm's reset clears them anyway.
        _instructionCount = outlines.MaxInstructionDefs;
        Grow(ref _instructions, _instructionCount);
        Array.Clear(_instructions, 0, _instructionCount);
        _cvtCount = outlines.CvtLength;
        Grow(ref _cvt, _cvtCount);
        var cvt = outlines.Cvt.Span;
        if (!outlines.Cvar.IsEmpty)
        {
            // cvar: accumulate the 16.16 deltas, then add them (as 26.6) to the 26.6 base values.
            Array.Clear(_cvt, 0, _cvtCount);
            TtCvar.Deltas(outlines.Cvar.Span, _axisCount, coords, _cvt.AsSpan(0, _cvtCount));
            for (int i = 0; i < _cvtCount; i++)
            {
                _cvt[i] = unchecked(BigEndian.I16(cvt, i * 2) * 64 + ((_cvt[i] + 0x200) >> 10));
            }
        }
        else
        {
            for (int i = 0; i < _cvtCount; i++)
            {
                _cvt[i] = BigEndian.I16(cvt, i * 2) * 64;
            }
        }
        int cvtScale = scale >> 6;
        for (int i = 0; i < _cvtCount; i++)
        {
            _cvt[i] = HintMath.Mul(_cvt[i], cvtScale);
        }
        _storageCount = outlines.MaxStorage;
        Grow(ref _storage, _storageCount);
        Array.Clear(_storage, 0, _storageCount);
        _twilightCount = outlines.MaxTwilightPoints;
        Grow(ref _twilightScaled, _twilightCount);
        Grow(ref _twilightOriginal, _twilightCount);
        Grow(ref _twilightFlags, _twilightCount);
        Array.Clear(_twilightScaled, 0, _twilightCount);
        Array.Clear(_twilightOriginal, 0, _twilightCount);
        Array.Clear(_twilightFlags, 0, _twilightCount);
        _maxStack = outlines.MaxStackElements;
        _graphics = RetainedGraphicsState.Default;
    }

    internal static void Grow<T>(ref T[] array, int length)
    {
        if (array.Length < length)
        {
            array = new T[Math.Max(length, array.Length * 2)];
        }
    }
}
