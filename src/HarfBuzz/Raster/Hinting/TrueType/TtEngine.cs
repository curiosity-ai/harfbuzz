// Port of skrifa 0.40 outline/glyf/hint/engine/*.rs, program.rs, call_stack.rs, value_stack.rs,
// projection.rs and the GraphicsState methods of zone.rs: the TrueType bytecode interpreter
// (FreeType's v40 interpreter, with its backward compatibility mode).
using System.Runtime.CompilerServices;

namespace HarfBuzz.Raster.Hinting.TrueType;

/// <summary>
/// The TrueType bytecode interpreter. One instance belongs to a <see cref="TtHintInstance"/> and is
/// reused for its fpgm/prep runs and every glyph program, so running programs does not allocate.
/// </summary>
internal sealed class TtEngine
{
    private const int MaxRunInstructions = 1_000_000;
    private const int MaxCallDepth = 32;
    private const int MaxDefinitionSize = ushort.MaxValue;
    private const int One14 = 0x4000;

    // FreeType's opcode lengths: negative values mean "count byte follows, |len| bytes per operand".
    private static ReadOnlySpan<sbyte> OpcodeLengths =>
    [
        1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1,
        -1, -2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2, 3, 4, 5, 6, 7, 8, 9, 3, 5, 7, 9, 11, 13, 15, 17,
        1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1,
        1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1,
    ];

    private struct CallRecord
    {
        public TtProgram CallerProgram;
        public int ReturnPc;
        public uint CurrentCount;
        public Definition Definition;
    }

    // Program state.
    private readonly ReadOnlyMemory<byte>[] _bytecode = new ReadOnlyMemory<byte>[3];
    private TtProgram _initial, _current;
    private int _pc;
    private readonly CallRecord[] _callStack = new CallRecord[MaxCallDepth];
    private int _callDepth;

    // Graphics state.
    public RetainedGraphicsState Retained;
    private TtPoint _projVector, _dualProjVector, _freedomVector;
    private CoordAxis _projAxis, _dualProjAxis, _freedomAxis;
    private int _fdotp;
    private RoundState _round;
    private long _rp0, _rp1, _rp2;
    private uint _loopCounter;
    private ZonePointer _zp0, _zp1, _zp2;
    private readonly TtZone[] _zones = [new TtZone(), new TtZone()];
    private bool _isComposite;
    public bool BackwardCompatibility;
    private bool _isPedantic;
    private bool _didIupX, _didIupY;

    // Definitions, CVT, storage, stack.
    private DefinitionMap _functions, _instructions;
    private CowSlice _cvt, _storage;
    private int[] _stack = [];
    private int _stackCapacity, _stackLength;

    // Loop budget.
    private int _loopLimit, _backwardJumps, _loopCalls;

    private int _axisCount;
    private short[] _coords = [];
    private int _coordCount;

    public TtZone Twilight => _zones[0];

    public TtZone Glyph => _zones[1];

    /// <summary>Prepares the engine (skrifa's <c>Engine::new</c>); zones are set up by the caller through <see cref="Twilight"/>/<see cref="Glyph"/> first.</summary>
    public void Setup(
        int cvtLength,
        ReadOnlyMemory<byte> fpgm, ReadOnlyMemory<byte> prep, ReadOnlyMemory<byte> glyphCode, TtProgram initial,
        in RetainedGraphicsState retained,
        DefinitionMap functions, DefinitionMap instructions,
        CowSlice cvt, CowSlice storage,
        int[] stack, int stackCapacity,
        int axisCount, short[] coords, int coordCount, bool isComposite)
    {
        _bytecode[0] = fpgm;
        _bytecode[1] = prep;
        _bytecode[2] = glyphCode;
        _initial = _current = initial;
        _pc = 0;
        _callDepth = 0;
        Retained = retained;
        _isComposite = isComposite;
        _functions = functions;
        _instructions = instructions;
        _cvt = cvt;
        _storage = storage;
        _stack = stack;
        _stackCapacity = stackCapacity;
        _stackLength = 0;
        _isPedantic = false;
        _axisCount = axisCount;
        _coords = coords;
        _coordCount = coordCount;
        int pointCount = Glyph.Count;
        _loopLimit = pointCount != 0
            ? Math.Max(pointCount * 10, 50) + Math.Max(cvtLength / 10, 50)
            : 300 + 22 * cvtLength;
        ResetGraphics();
    }

    public CowSlice Cvt => _cvt;

    // ------------------------------------------------------------------ graphics state

    private void ResetGraphics()
    {
        var vector = new TtPoint(0x4000, 0);
        _projVector = vector;
        _dualProjVector = vector;
        _freedomVector = vector;
        _projAxis = _dualProjAxis = _freedomAxis = CoordAxis.Both;
        _fdotp = 0x4000;
        _round = RoundState.Default;
        _rp0 = _rp1 = _rp2 = 0;
        _loopCounter = 1;
        _zp0 = _zp1 = _zp2 = ZonePointer.Glyph;
        BackwardCompatibility = true;
        _isPedantic = false;
        _didIupX = _didIupY = false;
        UpdateProjectionState();
    }

    private void ResetRetained()
    {
        int scale = Retained.Scale;
        int ppem = Retained.Ppem;
        HintingTarget target = Retained.Target;
        Retained = RetainedGraphicsState.Default;
        Retained.Scale = scale;
        Retained.Ppem = ppem;
        Retained.Target = target;
    }

    private int UnscaledToPixels => _isComposite ? 1 << 16 : Retained.Scale;

    private void UpdateProjectionState()
    {
        if (_freedomVector.X == One14)
        {
            _fdotp = _projVector.X;
        }
        else if (_freedomVector.Y == One14)
        {
            _fdotp = _projVector.Y;
        }
        else
        {
            _fdotp = (_projVector.X * _freedomVector.X + _projVector.Y * _freedomVector.Y) >> 14;
        }
        _projAxis = CoordAxis.Both;
        if (_projVector.X == One14)
        {
            _projAxis = CoordAxis.X;
        }
        else if (_projVector.Y == One14)
        {
            _projAxis = CoordAxis.Y;
        }
        _dualProjAxis = CoordAxis.Both;
        if (_dualProjVector.X == One14)
        {
            _dualProjAxis = CoordAxis.X;
        }
        else if (_dualProjVector.Y == One14)
        {
            _dualProjAxis = CoordAxis.Y;
        }
        _freedomAxis = CoordAxis.Both;
        if (_fdotp == One14)
        {
            if (_freedomVector.X == One14)
            {
                _freedomAxis = CoordAxis.X;
            }
            else if (_freedomVector.Y == One14)
            {
                _freedomAxis = CoordAxis.Y;
            }
        }
        if (Math.Abs(_fdotp) < 0x400)
        {
            _fdotp = One14;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Project(TtPoint v1, TtPoint v2) => _projAxis switch
    {
        CoordAxis.X => v1.X - v2.X,
        CoordAxis.Y => v1.Y - v2.Y,
        _ => HintMath.Dot14(v1.X - v2.X, v1.Y - v2.Y, _projVector.X, _projVector.Y),
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int DualProject(TtPoint v1, TtPoint v2) => _dualProjAxis switch
    {
        CoordAxis.X => v1.X - v2.X,
        CoordAxis.Y => v1.Y - v2.Y,
        _ => HintMath.Dot14(v1.X - v2.X, v1.Y - v2.Y, _dualProjVector.X, _dualProjVector.Y),
    };

    private TtZone Zone(ZonePointer pointer) => _zones[(int)pointer];

    private TtZone Zp0 => _zones[(int)_zp0];

    private TtZone Zp1 => _zones[(int)_zp1];

    private TtZone Zp2 => _zones[(int)_zp2];

    private bool InBounds(ZonePointer zp, long index) => index <= Zone(zp).Count && index >= 0;

    private void MoveOriginal(ZonePointer zone, long pointIx, int distance)
    {
        ref TtPoint point = ref Zone(zone).OriginalRef(pointIx);
        switch (_freedomAxis)
        {
            case CoordAxis.X:
                point.X += distance;
                break;
            case CoordAxis.Y:
                point.Y += distance;
                break;
            case CoordAxis.Both:
                if (_freedomVector.X != 0)
                {
                    point.X += HintMath.MulDiv(distance, _freedomVector.X, _fdotp);
                }
                if (_freedomVector.Y != 0)
                {
                    point.Y += HintMath.MulDiv(distance, _freedomVector.Y, _fdotp);
                }
                break;
        }
    }

    private void MovePoint(ZonePointer zonePointer, long pointIx, int distance)
    {
        bool backCompat = BackwardCompatibility;
        bool backCompatAndDidIup = backCompat && _didIupX && _didIupY;
        TtZone zone = Zone(zonePointer);
        ref TtPoint point = ref zone.PointRef(pointIx);
        switch (_freedomAxis)
        {
            case CoordAxis.X:
                if (!backCompat)
                {
                    point.X += distance;
                }
                zone.Touch(pointIx, CoordAxis.X);
                break;
            case CoordAxis.Y:
                if (!backCompatAndDidIup)
                {
                    point.Y += distance;
                }
                zone.Touch(pointIx, CoordAxis.Y);
                break;
            case CoordAxis.Both:
                if (_freedomVector.X != 0)
                {
                    if (!backCompat)
                    {
                        point.X += HintMath.MulDiv(distance, _freedomVector.X, _fdotp);
                    }
                    zone.Touch(pointIx, CoordAxis.X);
                }
                if (_freedomVector.Y != 0)
                {
                    if (!backCompatAndDidIup)
                    {
                        point.Y += HintMath.MulDiv(distance, _freedomVector.Y, _fdotp);
                    }
                    zone.Touch(pointIx, CoordAxis.Y);
                }
                break;
        }
    }

    private void MoveZp2Point(long pointIx, int dx, int dy, bool doTouch)
    {
        bool backCompat = BackwardCompatibility;
        bool backCompatAndDidIup = backCompat && _didIupX && _didIupY;
        TtZone zone = Zp2;
        if (_freedomVector.X != 0)
        {
            if (!backCompat)
            {
                zone.PointRef(pointIx).X += dx;
            }
            if (doTouch)
            {
                zone.Touch(pointIx, CoordAxis.X);
            }
        }
        if (_freedomVector.Y != 0)
        {
            if (!backCompatAndDidIup)
            {
                zone.PointRef(pointIx).Y += dy;
            }
            if (doTouch)
            {
                zone.Touch(pointIx, CoordAxis.Y);
            }
        }
    }

    private (ZonePointer Zone, long PointIx, int Dx, int Dy) PointDisplacement(int opcode)
    {
        (ZonePointer zone, long pointIx) = (opcode & 1) != 0 ? (_zp0, _rp1) : (_zp1, _rp2);
        TtZone zoneData = Zone(zone);
        TtPoint point = zoneData.Point(pointIx);
        TtPoint original = zoneData.GetOriginal(pointIx);
        int distance = Project(point, original);
        int dx = HintMath.MulDiv(distance, _freedomVector.X, _fdotp);
        int dy = HintMath.MulDiv(distance, _freedomVector.Y, _fdotp);
        return (zone, pointIx, dx, dy);
    }

    // ------------------------------------------------------------------ value stack

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Push(int value)
    {
        if (_stackLength >= _stackCapacity)
        {
            throw new HintException(HintErrorKind.ValueStackOverflow);
        }
        _stack[_stackLength++] = value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int Pop()
    {
        if (_stackLength > 0)
        {
            return _stack[--_stackLength];
        }
        if (_isPedantic)
        {
            throw new HintException(HintErrorKind.ValueStackUnderflow);
        }
        return 0;
    }

    /// <summary><c>pop() as usize</c>: negative values become huge indices that fail every bounds check.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private long PopUsize()
    {
        int v = Pop();
        return v >= 0 ? v : long.MaxValue;
    }

    private long PopCountChecked()
    {
        int value = Pop();
        if (value < 0 && _isPedantic)
        {
            throw new HintException(HintErrorKind.InvalidStackValue);
        }
        return Math.Max(value, 0);
    }

    // ------------------------------------------------------------------ program control

    private void Enter(in Definition definition, uint count)
    {
        if (_callDepth >= MaxCallDepth)
        {
            throw new HintException(HintErrorKind.CallStackOverflow);
        }
        _callStack[_callDepth++] = new CallRecord { CallerProgram = _current, ReturnPc = _pc, CurrentCount = count, Definition = definition };
        _current = definition.Program;
        _pc = (int)definition.Start;
    }

    private void Leave()
    {
        if (_callDepth == 0)
        {
            throw new HintException(HintErrorKind.CallStackUnderflow);
        }
        ref CallRecord record = ref _callStack[_callDepth - 1];
        if (record.CurrentCount > 1)
        {
            record.CurrentCount--;
            _pc = (int)record.Definition.Start;
        }
        else
        {
            _callDepth--;
            _current = record.CallerProgram;
            _pc = record.ReturnPc;
        }
    }

    /// <summary>Runs <paramref name="program"/> from its start (skrifa's <c>run_program</c>).</summary>
    public void RunProgram(TtProgram program, bool isPedantic)
    {
        // reset
        _initial = _current = program;
        _pc = 0;
        _callDepth = 0;
        ResetGraphics();
        _isPedantic = isPedantic;
        _backwardJumps = 0;
        _loopCalls = 0;
        switch (program)
        {
            case TtProgram.Font:
                _functions.Reset();
                _instructions.Reset();
                break;
            case TtProgram.ControlValue:
                BackwardCompatibility = false;
                break;
            case TtProgram.Glyph:
                if ((Retained.InstructControl & 2) != 0)
                {
                    ResetRetained();
                }
                if (Retained.Target.HasPreserveLinearMetrics)
                {
                    BackwardCompatibility = true;
                }
                else if (Retained.Target.IsSmooth)
                {
                    BackwardCompatibility = (Retained.InstructControl & 0x4) == 0;
                }
                else
                {
                    BackwardCompatibility = false;
                }
                break;
        }
        Run();
    }

    private void Run()
    {
        int count = 0;
        while (true)
        {
            ReadOnlySpan<byte> code = _bytecode[(int)_current].Span;
            if ((uint)_pc >= (uint)code.Length)
            {
                return;
            }
            Dispatch(code);
            count++;
            if (count > MaxRunInstructions)
            {
                throw new HintException(HintErrorKind.ExceededExecutionBudget);
            }
        }
    }

    /// <summary>Decodes the instruction at <c>_pc</c>, advancing past it; returns its opcode and inline operand range.</summary>
    private int Decode(ReadOnlySpan<byte> code, out int inlineStart, out int inlineSize)
    {
        int opcode = code[_pc];
        int opcodeLength = OpcodeLengths[opcode];
        int countLength = 0;
        if (opcodeLength < 0)
        {
            if (_pc + 1 >= code.Length)
            {
                throw new HintException(HintErrorKind.UnexpectedEndOfBytecode);
            }
            int inlineCount = code[_pc + 1];
            opcodeLength = -opcodeLength * inlineCount + 2;
            countLength = 1;
        }
        int nextPc = _pc + opcodeLength;
        inlineStart = _pc + 1 + countLength;
        inlineSize = nextPc - inlineStart;
        if (inlineSize > 0 && inlineStart + inlineSize > code.Length)
        {
            throw new HintException(HintErrorKind.UnexpectedEndOfBytecode);
        }
        _pc = nextPc;
        return opcode;
    }

    /// <summary>Decodes the next opcode for skipping (IF/ELSE/FDEF); the end of the code is an error.</summary>
    private int DecodeNextOpcode()
    {
        ReadOnlySpan<byte> code = _bytecode[(int)_current].Span;
        if ((uint)_pc >= (uint)code.Length)
        {
            throw new HintException(HintErrorKind.UnexpectedEndOfBytecode);
        }
        return Decode(code, out _, out _);
    }

    private void Dispatch(ReadOnlySpan<byte> code)
    {
        int opcode = Decode(code, out int inlineStart, out int inlineSize);
        switch (opcode)
        {
            case <= 0x05: OpSvtca(opcode); break;
            case <= 0x09: OpSvtl(opcode); break;
            case 0x0A: OpSpvfs(); break;
            case 0x0B: OpSfvfs(); break;
            case 0x0C: Push(_projVector.X); Push(_projVector.Y); break;
            case 0x0D: Push(_freedomVector.X); Push(_freedomVector.Y); break;
            case 0x0E: _freedomVector = _projVector; UpdateProjectionState(); break;
            case 0x0F: OpIsect(); break;
            case 0x10: _rp0 = PopUsize(); break;
            case 0x11: _rp1 = PopUsize(); break;
            case 0x12: _rp2 = PopUsize(); break;
            case 0x13: _zp0 = ToZone(Pop()); break;
            case 0x14: _zp1 = ToZone(Pop()); break;
            case 0x15: _zp2 = ToZone(Pop()); break;
            case 0x16: _zp0 = _zp1 = _zp2 = ToZone(Pop()); break;
            case 0x17: OpSloop(); break;
            case 0x18: _round.Mode = RoundMode.Grid; break;
            case 0x19: _round.Mode = RoundMode.HalfGrid; break;
            case 0x1A: Retained.MinDistance = Pop(); break;
            case 0x1B: OpElse(); break;
            case 0x1C: DoJump(true); break;
            case 0x1D: Retained.ControlValueCutin = Pop(); break;
            case 0x1E: Retained.SingleWidthCutin = Pop(); break;
            case 0x1F: Retained.SingleWidth = HintMath.Mul(Pop(), Retained.Scale); break;
            case 0x20: OpDup(); break;
            case 0x21: Pop(); break;
            case 0x22: _stackLength = 0; break;
            case 0x23: { int a = Pop(); int b = Pop(); Push(a); Push(b); } break;
            case 0x24: Push(_stackLength); break;
            case 0x25: OpCindex(); break;
            case 0x26: OpMindex(); break;
            case 0x27: OpAlignpts(); break;
            case 0x29: OpUtp(); break;
            case 0x2A: OpLoopcall(); break;
            case 0x2B: DoCall(false, 1, Pop()); break;
            case 0x2C: DoDef(false, Pop()); break;
            case 0x2D: Leave(); break;
            case 0x2E or 0x2F: OpMdap(opcode); break;
            case 0x30 or 0x31: OpIup(opcode); break;
            case 0x32 or 0x33: OpShp(opcode); break;
            case 0x34 or 0x35: OpShc(opcode); break;
            case 0x36 or 0x37: OpShz(opcode); break;
            case 0x38: OpShpix(); break;
            case 0x39: OpIp(); break;
            case 0x3A or 0x3B: OpMsirp(opcode); break;
            case 0x3C: OpAlignrp(); break;
            case 0x3D: _round.Mode = RoundMode.DoubleGrid; break;
            case 0x3E or 0x3F: OpMiap(opcode); break;
            case 0x40 or 0x41: PushInline(code, inlineStart, inlineSize, opcode == 0x41); break;
            case 0x42: OpWs(); break;
            case 0x43: OpRs(); break;
            case 0x44: OpWcvtp(); break;
            case 0x45: OpRcvt(); break;
            case 0x46 or 0x47: OpGc(opcode); break;
            case 0x48: OpScfs(); break;
            case 0x49 or 0x4A: OpMd(opcode); break;
            case 0x4B: Push(Retained.Ppem); break;
            case 0x4C: Push(Retained.Ppem * 64); break;
            case 0x4D: Retained.AutoFlip = true; break;
            case 0x4E: Retained.AutoFlip = false; break;
            case 0x4F: Pop(); break;
            case 0x50: { int b = Pop(); int a = Pop(); Push(a < b ? 1 : 0); } break;
            case 0x51: { int b = Pop(); int a = Pop(); Push(a <= b ? 1 : 0); } break;
            case 0x52: { int b = Pop(); int a = Pop(); Push(a > b ? 1 : 0); } break;
            case 0x53: { int b = Pop(); int a = Pop(); Push(a >= b ? 1 : 0); } break;
            case 0x54: { int b = Pop(); int a = Pop(); Push(a == b ? 1 : 0); } break;
            case 0x55: { int b = Pop(); int a = Pop(); Push(a != b ? 1 : 0); } break;
            case 0x56: { int e = Pop(); Push((_round.Round(e) & 127) == 64 ? 1 : 0); } break;
            case 0x57: { int e = Pop(); Push((_round.Round(e) & 127) == 0 ? 1 : 0); } break;
            case 0x58: OpIf(); break;
            case 0x59: break;
            case 0x5A: { int b = Pop(); int a = Pop(); Push(a != 0 && b != 0 ? 1 : 0); } break;
            case 0x5B: { int b = Pop(); int a = Pop(); Push(a != 0 || b != 0 ? 1 : 0); } break;
            case 0x5C: Push(Pop() == 0 ? 1 : 0); break;
            case 0x5D: OpDeltap(0); break;
            case 0x5E: Retained.DeltaBase = (ushort)Pop(); break;
            case 0x5F: OpSds(); break;
            case 0x60: { int b = Pop(); int a = Pop(); Push(unchecked(a + b)); } break;
            case 0x61: { int b = Pop(); int a = Pop(); Push(unchecked(a - b)); } break;
            case 0x62:
                {
                    int b = Pop();
                    int a = Pop();
                    if (b == 0)
                    {
                        throw new HintException(HintErrorKind.DivideByZero);
                    }
                    Push(HintMath.MulDivNoRound(a, 64, b));
                }
                break;
            case 0x63: { int b = Pop(); int a = Pop(); Push(HintMath.MulDiv(a, b, 64)); } break;
            case 0x64: { int n = Pop(); Push(n == int.MinValue ? n : Math.Abs(n)); } break;
            case 0x65: Push(unchecked(-Pop())); break;
            case 0x66: Push(HintMath.Floor(Pop())); break;
            case 0x67: Push(HintMath.Ceil(Pop())); break;
            case >= 0x68 and <= 0x6B: Push(_round.Round(Pop())); break;
            case >= 0x6C and <= 0x6F: break;
            case 0x70: OpWcvtf(); break;
            case 0x71: OpDeltap(16); break;
            case 0x72: OpDeltap(32); break;
            case 0x73: OpDeltac(0); break;
            case 0x74: OpDeltac(16); break;
            case 0x75: OpDeltac(32); break;
            case 0x76: SuperRound(0x4000, Pop()); _round.Mode = RoundMode.Super; break;
            case 0x77: SuperRound(0x2D41, Pop()); _round.Mode = RoundMode.Super45; break;
            case 0x78: { int e = Pop(); DoJump(e != 0); } break;
            case 0x79: { int e = Pop(); DoJump(e == 0); } break;
            case 0x7A: _round.Mode = RoundMode.Off; break;
            case 0x7C: _round.Mode = RoundMode.UpToGrid; break;
            case 0x7D: _round.Mode = RoundMode.DownToGrid; break;
            case 0x7E: Pop(); break;
            case 0x7F: break;
            case 0x80: OpFlippt(); break;
            case 0x81: SetOnCurveForRange(true); break;
            case 0x82: SetOnCurveForRange(false); break;
            case 0x85: OpScanctrl(); break;
            case 0x86 or 0x87: OpSdpvtl(opcode); break;
            case 0x88: OpGetinfo(); break;
            case 0x89: DoDef(true, Pop()); break;
            case 0x8A: { int a = Pop(); int b = Pop(); int c = Pop(); Push(b); Push(a); Push(c); } break;
            case 0x8B: { int b = Pop(); int a = Pop(); Push(Math.Max(a, b)); } break;
            case 0x8C: { int b = Pop(); int a = Pop(); Push(Math.Min(a, b)); } break;
            case 0x8D: Retained.ScanType = Pop() & 0xFFFF; break;
            case 0x8E: OpInstctrl(); break;
            case 0x91: OpGetvariation(); break;
            case 0x92:
                if (_axisCount != 0)
                {
                    Push(17);
                }
                else
                {
                    DoCall(true, 1, 0x92);
                }
                break;
            default:
                if (opcode >= 0xE0)
                {
                    OpMirp(opcode);
                }
                else if (opcode >= 0xC0)
                {
                    OpMdrp(opcode);
                }
                else if (opcode >= 0xB0)
                {
                    PushInline(code, inlineStart, inlineSize, opcode >= 0xB8);
                }
                else
                {
                    DoCall(true, 1, opcode);
                }
                break;
        }
    }

    private static ZonePointer ToZone(int value) => value switch
    {
        0 => ZonePointer.Twilight,
        1 => ZonePointer.Glyph,
        _ => throw new HintException(HintErrorKind.InvalidZoneIndex),
    };

    // ------------------------------------------------------------------ stack ops

    private void PushInline(ReadOnlySpan<byte> code, int start, int size, bool words)
    {
        int count = words ? size / 2 : size;
        if (_stackLength + count > _stackCapacity)
        {
            throw new HintException(HintErrorKind.ValueStackOverflow);
        }
        if (words)
        {
            for (int i = 0; i < count; i++)
            {
                _stack[_stackLength + i] = (short)((code[start + 2 * i] << 8) | code[start + 2 * i + 1]);
            }
        }
        else
        {
            for (int i = 0; i < count; i++)
            {
                _stack[_stackLength + i] = code[start + i];
            }
        }
        _stackLength += count;
    }

    private void OpDup()
    {
        if (_stackLength > 0)
        {
            Push(_stack[_stackLength - 1]);
        }
        else if (_isPedantic)
        {
            throw new HintException(HintErrorKind.ValueStackUnderflow);
        }
        else
        {
            Push(0);
        }
    }

    private void OpCindex()
    {
        if (_stackLength == 0)
        {
            throw new HintException(HintErrorKind.ValueStackUnderflow);
        }
        int top = _stackLength - 1;
        long index = _stack[top] >= 0 ? _stack[top] : long.MaxValue;
        if (index > top)
        {
            throw new HintException(HintErrorKind.ValueStackUnderflow);
        }
        _stack[top] = _stack[top - (int)index];
    }

    private void OpMindex()
    {
        if (_stackLength == 0)
        {
            throw new HintException(HintErrorKind.ValueStackUnderflow);
        }
        int top = _stackLength - 1;
        long index = _stack[top] >= 0 ? _stack[top] : long.MaxValue;
        if (index > top || top == 0)
        {
            throw new HintException(HintErrorKind.ValueStackUnderflow);
        }
        int element = top - (int)index;
        int value = _stack[element];
        _stack.AsSpan(element + 1, _stackLength - element - 1).CopyTo(_stack.AsSpan(element));
        _stack[top - 1] = value;
        _stackLength--;
    }

    // ------------------------------------------------------------------ control flow

    private void OpIf()
    {
        if (Pop() == 0)
        {
            int nestDepth = 1;
            bool done = false;
            while (!done)
            {
                switch (DecodeNextOpcode())
                {
                    case 0x58:
                        nestDepth++;
                        break;
                    case 0x1B:
                        done = nestDepth == 1;
                        break;
                    case 0x59:
                        nestDepth--;
                        done = nestDepth == 0;
                        break;
                }
            }
        }
    }

    private void OpElse()
    {
        int nestDepth = 1;
        while (nestDepth != 0)
        {
            switch (DecodeNextOpcode())
            {
                case 0x58:
                    nestDepth++;
                    break;
                case 0x59:
                    nestDepth--;
                    break;
            }
        }
    }

    private void DoJump(bool test)
    {
        int jumpOffset = unchecked(Pop() - 1);
        if (test)
        {
            if (jumpOffset < 0)
            {
                if (jumpOffset == -1)
                {
                    throw new HintException(HintErrorKind.InvalidJump);
                }
                if (++_backwardJumps > _loopLimit)
                {
                    throw new HintException(HintErrorKind.ExceededExecutionBudget);
                }
            }
            long pc = (long)_pc + jumpOffset;
            // usize wrapping_add_signed: a negative pc wraps to a huge value, which ends the program.
            _pc = pc < 0 || pc > int.MaxValue ? int.MaxValue : (int)pc;
        }
    }

    private void OpLoopcall()
    {
        int f = Pop();
        int count = Pop();
        if (count > 0)
        {
            _loopCalls += count;
            if (_loopCalls > _loopLimit || _loopCalls < 0)
            {
                throw new HintException(HintErrorKind.ExceededExecutionBudget);
            }
            DoCall(false, (uint)count, f);
        }
    }

    private void DoDef(bool instruction, int key)
    {
        if (_initial == TtProgram.Glyph)
        {
            throw new HintException(HintErrorKind.DefinitionInGlyphProgram);
        }
        ref Definition def = ref (instruction ? ref _instructions : ref _functions).Allocate(key);
        int start = _pc;
        ReadOnlySpan<byte> code = _bytecode[(int)_current].Span;
        while ((uint)_pc < (uint)code.Length)
        {
            int insPc = _pc;
            int opcode = Decode(code, out _, out _);
            switch (opcode)
            {
                case 0x2C or 0x89:
                    throw new HintException(HintErrorKind.NestedDefinition);
                case 0x2D:
                    int end = insPc + 1;
                    if (_isPedantic && end - start > MaxDefinitionSize)
                    {
                        def = default;
                        throw new HintException(HintErrorKind.DefinitionTooLarge);
                    }
                    def = Definition.Create(_current, start, end, key);
                    return;
            }
        }
        throw new HintException(HintErrorKind.UnexpectedEndOfBytecode);
    }

    private void DoCall(bool instruction, uint count, int key)
    {
        if (count == 0)
        {
            return;
        }
        if (!(instruction ? _instructions : _functions).TryGet(key, out Definition def))
        {
            throw new HintException(instruction ? HintErrorKind.UnhandledOpcode : HintErrorKind.InvalidDefinition);
        }
        Enter(def, count);
    }

    // ------------------------------------------------------------------ graphics state ops

    private void OpSvtca(int opcode)
    {
        int x = (opcode & 1) << 14;
        int y = x ^ 0x4000;
        if (opcode < 4)
        {
            _projVector = new TtPoint(x, y);
            _dualProjVector = new TtPoint(x, y);
        }
        if ((opcode & 2) == 0)
        {
            _freedomVector = new TtPoint(x, y);
        }
        UpdateProjectionState();
    }

    private void OpSvtl(int opcode)
    {
        long index1 = PopUsize();
        long index2 = PopUsize();
        bool isParallel = (opcode & 1) == 0;
        TtPoint p1 = Zp1.Point(index2);
        TtPoint p2 = Zp2.Point(index1);
        TtPoint vector = LineVector(p1, p2, isParallel);
        if (opcode < 8)
        {
            _projVector = vector;
            _dualProjVector = vector;
        }
        else
        {
            _freedomVector = vector;
        }
        UpdateProjectionState();
    }

    private void OpSdpvtl(int opcode)
    {
        long index1 = PopUsize();
        long index2 = PopUsize();
        bool isParallel = (opcode & 1) == 0;
        TtPoint p1 = Zp1.GetOriginal(index2);
        TtPoint p2 = Zp2.GetOriginal(index1);
        _dualProjVector = LineVector(p1, p2, isParallel);
        p1 = Zp1.Point(index2);
        p2 = Zp2.Point(index1);
        _projVector = LineVector(p1, p2, isParallel);
        UpdateProjectionState();
    }

    private void OpSpvfs()
    {
        int y = (short)Pop();
        int x = (short)Pop();
        TtPoint vector = x == 0 && y == 0 ? _projVector : Normalized(x, y);
        _projVector = vector;
        _dualProjVector = vector;
        UpdateProjectionState();
    }

    private void OpSfvfs()
    {
        int y = (short)Pop();
        int x = (short)Pop();
        _freedomVector = x == 0 && y == 0 ? _freedomVector : Normalized(x, y);
        UpdateProjectionState();
    }

    private static TtPoint Normalized(int x, int y)
    {
        var (nx, ny) = HintMath.Normalize14(x, y);
        return new TtPoint(nx, ny);
    }

    private static TtPoint LineVector(TtPoint p1, TtPoint p2, bool isParallel)
    {
        int a = p1.X - p2.X;
        int b = p1.Y - p2.Y;
        if (a == 0 && b == 0)
        {
            a = 0x4000;
        }
        else if (!isParallel)
        {
            int c = b;
            b = a;
            a = unchecked(-c);
        }
        return Normalized(a, b);
    }

    private void SuperRound(int gridPeriod, int selector)
    {
        int period = (selector & 0xC0) switch
        {
            0 => gridPeriod / 2,
            0x40 => gridPeriod,
            0x80 => gridPeriod * 2,
            _ => gridPeriod,
        };
        int phase = (selector & 0x30) switch
        {
            0 => 0,
            0x10 => period / 4,
            0x20 => period / 2,
            _ => period * 3 / 4,
        };
        int threshold = (selector & 0x0F) == 0 ? period - 1 : ((selector & 0x0F) - 4) * period / 8;
        _round.Period = period >> 8;
        _round.Phase = phase >> 8;
        _round.Threshold = threshold >> 8;
    }

    private void OpSloop()
    {
        int n = Pop();
        if (n < 0)
        {
            throw new HintException(HintErrorKind.NegativeLoopCounter);
        }
        _loopCounter = Math.Min((uint)n, 0xFFFF);
    }

    private void OpInstctrl()
    {
        uint selector = (uint)Pop();
        uint value = (uint)Pop();
        if (selector is < 1 or > 3)
        {
            return;
        }
        uint selectorFlag = 1u << (int)(selector - 1);
        if (value != 0 && value != selectorFlag)
        {
            return;
        }
        if (selector == 3 && Retained.Target.HasPreserveLinearMetrics)
        {
            return;
        }
        if (_initial == TtProgram.ControlValue)
        {
            Retained.InstructControl &= (byte)~selectorFlag;
            Retained.InstructControl |= (byte)value;
        }
        else if (_initial == TtProgram.Glyph && selector == 3)
        {
            BackwardCompatibility = value != 4;
        }
    }

    private void OpScanctrl()
    {
        int n = Pop();
        int threshold = n & 0xFF;
        switch (threshold)
        {
            case 0xFF:
                Retained.ScanControl = true;
                break;
            case 0:
                Retained.ScanControl = false;
                break;
            default:
                int ppem = Retained.Ppem;
                if ((n & 0x100) != 0 && ppem <= threshold)
                {
                    Retained.ScanControl = true;
                }
                if ((n & 0x200) != 0 && Retained.IsRotated)
                {
                    Retained.ScanControl = true;
                }
                if ((n & 0x400) != 0 && Retained.IsStretched)
                {
                    Retained.ScanControl = true;
                }
                if ((n & 0x800) != 0 && ppem > threshold)
                {
                    Retained.ScanControl = false;
                }
                if ((n & 0x1000) != 0 && Retained.IsRotated)
                {
                    Retained.ScanControl = false;
                }
                if ((n & 0x2000) != 0 && Retained.IsStretched)
                {
                    Retained.ScanControl = false;
                }
                break;
        }
    }

    private void OpSds()
    {
        int n = Pop();
        if ((uint)n > 6)
        {
            throw new HintException(HintErrorKind.InvalidStackValue);
        }
        Retained.DeltaShift = (ushort)n;
    }

    // ------------------------------------------------------------------ misc

    private void OpGetinfo()
    {
        int selector = Pop();
        int result = 0;
        if ((selector & (1 << 0)) != 0)
        {
            result = 40;
        }
        if ((selector & (1 << 1)) != 0 && Retained.IsRotated)
        {
            result |= 1 << 8;
        }
        if ((selector & (1 << 2)) != 0 && Retained.IsStretched)
        {
            result |= 1 << 9;
        }
        if ((selector & (1 << 3)) != 0 && _axisCount != 0)
        {
            result |= 1 << 10;
        }
        HintingTarget target = Retained.Target;
        if (target.IsSmooth)
        {
            if ((selector & (1 << 6)) != 0)
            {
                result |= 1 << 13;
            }
            if ((selector & (1 << 8)) != 0 && target.IsVerticalLcd)
            {
                result |= 1 << 15;
            }
            if ((selector & (1 << 10)) != 0)
            {
                result |= 1 << 17;
            }
            if ((selector & (1 << 11)) != 0 && target.HasSymmetricRendering)
            {
                result |= 1 << 18;
            }
            if ((selector & (1 << 12)) != 0 && target.IsGrayscaleCleartype)
            {
                result |= 1 << 19;
            }
        }
        Push(result);
    }

    private void OpGetvariation()
    {
        if (_axisCount != 0)
        {
            for (int i = 0; i < _axisCount; i++)
            {
                Push(i < _coordCount ? _coords[i] : 0);
            }
        }
        else
        {
            DoCall(true, 1, 0x91);
        }
    }

    // ------------------------------------------------------------------ cvt and storage

    private void OpWcvtp()
    {
        int value = Pop();
        long location = PopUsize();
        if (!_cvt.TrySet(location, value) && _isPedantic)
        {
            throw new HintException(HintErrorKind.InvalidCvtIndex);
        }
    }

    private void OpWcvtf()
    {
        int value = Pop();
        long location = PopUsize();
        if (!_cvt.TrySet(location, HintMath.Mul(value, Retained.Scale)) && _isPedantic)
        {
            throw new HintException(HintErrorKind.InvalidCvtIndex);
        }
    }

    private void OpRcvt()
    {
        long location = PopUsize();
        if (!_cvt.TryGet(location, out int value) && _isPedantic)
        {
            throw new HintException(HintErrorKind.InvalidCvtIndex);
        }
        Push(value);
    }

    private int CvtGet(long index) => _cvt.TryGet(index, out int value) ? value : throw new HintException(HintErrorKind.InvalidCvtIndex);

    private void OpRs()
    {
        long location = PopUsize();
        if (!_storage.TryGet(location, out int value) && _isPedantic)
        {
            throw new HintException(HintErrorKind.InvalidStorageIndex);
        }
        Push(value);
    }

    private void OpWs()
    {
        int value = Pop();
        long location = PopUsize();
        if (!_storage.TrySet(location, value) && _isPedantic)
        {
            throw new HintException(HintErrorKind.InvalidStorageIndex);
        }
    }

    // ------------------------------------------------------------------ data

    private void OpGc(int opcode)
    {
        long p = PopUsize();
        if (!_isPedantic && !InBounds(_zp2, p))
        {
            Push(0);
            return;
        }
        int value = (opcode & 1) != 0 ? DualProject(Zp2.GetOriginal(p), default) : Project(Zp2.Point(p), default);
        Push(value);
    }

    private void OpScfs()
    {
        int value = Pop();
        long p = PopUsize();
        int projection = Project(Zp2.Point(p), default);
        MovePoint(_zp2, p, unchecked(value - projection));
        if (_zp2 == ZonePointer.Twilight)
        {
            TtZone twilight = Zone(ZonePointer.Twilight);
            twilight.OriginalRef(p) = twilight.Point(p);
        }
    }

    private void OpMd(int opcode)
    {
        long p1 = PopUsize();
        long p2 = PopUsize();
        if (!_isPedantic && (!InBounds(_zp0, p2) || !InBounds(_zp1, p1)))
        {
            Push(0);
            return;
        }
        int distance;
        if ((opcode & 1) != 0)
        {
            distance = Project(Zp0.Point(p2), Zp1.Point(p1));
        }
        else if (_zp0 == ZonePointer.Twilight || _zp1 == ZonePointer.Twilight)
        {
            distance = DualProject(Zp0.GetOriginal(p2), Zp1.GetOriginal(p1));
        }
        else
        {
            distance = HintMath.Mul(DualProject(Zp0.GetUnscaled(p2), Zp1.GetUnscaled(p1)), UnscaledToPixels);
        }
        Push(distance);
    }

    // ------------------------------------------------------------------ deltas

    private void OpDeltap(int bias)
    {
        uint ppem = (uint)Retained.Ppem;
        int pointCount = Zp0.Count;
        long n = PopCountChecked();
        n = Math.Min(n, _stackLength / 2);
        uint fullBias = (uint)bias + Retained.DeltaBase;
        bool backCompat = BackwardCompatibility;
        bool didIup = _didIupX && _didIupY;
        for (long i = 0; i < n; i++)
        {
            long pointIx = PopUsize();
            int b = Pop();
            if (pointIx >= pointCount)
            {
                continue;
            }
            uint c = ((uint)b & 0xF0) >> 4;
            c += fullBias;
            if (ppem == c)
            {
                b = (b & 0xF) - 8;
                if (b >= 0)
                {
                    b++;
                }
                b *= 1 << (6 - Retained.DeltaShift);
                if (backCompat)
                {
                    if (!didIup && ((_isComposite && _freedomVector.Y != 0) || Zp0.IsTouched(pointIx, CoordAxis.Y)))
                    {
                        MovePoint(_zp0, pointIx, b);
                    }
                }
                else
                {
                    MovePoint(_zp0, pointIx, b);
                }
            }
        }
    }

    private void OpDeltac(int bias)
    {
        uint ppem = (uint)Retained.Ppem;
        long n = PopCountChecked();
        n = Math.Min(n, _stackLength / 2);
        uint fullBias = (uint)bias + Retained.DeltaBase;
        for (long i = 0; i < n; i++)
        {
            long cvtIx = PopUsize();
            int b = Pop();
            uint c = ((uint)b & 0xF0) >> 4;
            c += fullBias;
            if (ppem == c)
            {
                b = (b & 0xF) - 8;
                if (b >= 0)
                {
                    b++;
                }
                b *= 1 << (6 - Retained.DeltaShift);
                int cvtValue = CvtGet(cvtIx);
                if (!_cvt.TrySet(cvtIx, unchecked(cvtValue + b)))
                {
                    throw new HintException(HintErrorKind.InvalidCvtIndex);
                }
            }
        }
    }

    // ------------------------------------------------------------------ outline ops

    private void OpFlippt()
    {
        uint count = _loopCounter;
        _loopCounter = 1;
        if (BackwardCompatibility && _didIupX && _didIupY)
        {
            for (uint i = 0; i < count; i++)
            {
                Pop();
            }
            return;
        }
        TtZone zone = Zone(ZonePointer.Glyph);
        for (uint i = 0; i < count; i++)
        {
            zone.FlipOnCurve(PopUsize());
        }
    }

    private void SetOnCurveForRange(bool on)
    {
        long highPoint = PopUsize();
        long lowPoint = PopUsize();
        if (highPoint == long.MaxValue)
        {
            throw new HintException(HintErrorKind.InvalidPointIndex);
        }
        highPoint++;
        if (BackwardCompatibility && _didIupX && _didIupY)
        {
            return;
        }
        Zone(ZonePointer.Glyph).SetOnCurve(lowPoint, highPoint, on);
    }

    private void OpShp(int opcode)
    {
        var (_, _, dx, dy) = PointDisplacement(opcode);
        uint count = _loopCounter;
        _loopCounter = 1;
        for (uint i = 0; i < count; i++)
        {
            MoveZp2Point(PopUsize(), dx, dy, true);
        }
    }

    private void OpShc(int opcode)
    {
        long contourIx = PopUsize();
        if (!_isPedantic && contourIx >= Zp2.ContourCount)
        {
            return;
        }
        var disp = PointDisplacement(opcode);
        int start = contourIx != 0 ? Zp2.Contour(contourIx - 1) + 1 : 0;
        int end = _zp2 == ZonePointer.Twilight ? Zp2.Count : Zp2.Contour(contourIx) + 1;
        for (int i = start; i < end; i++)
        {
            if (disp.Zone != _zp2 || disp.PointIx != i)
            {
                MoveZp2Point(i, disp.Dx, disp.Dy, true);
            }
        }
    }

    private void OpShz(int opcode)
    {
        ToZone(Pop());
        var disp = PointDisplacement(opcode);
        int end;
        if (_zp2 == ZonePointer.Twilight)
        {
            end = Zp2.Count;
        }
        else if (Zp2.ContourCount != 0)
        {
            end = Zp2.Contour(Zp2.ContourCount - 1) + 1;
        }
        else
        {
            end = 0;
        }
        for (int i = 0; i < end; i++)
        {
            if (disp.Zone != _zp2 || i != disp.PointIx)
            {
                MoveZp2Point(i, disp.Dx, disp.Dy, false);
            }
        }
    }

    private void OpShpix()
    {
        bool inTwilight = _zp0 == ZonePointer.Twilight || _zp1 == ZonePointer.Twilight || _zp2 == ZonePointer.Twilight;
        int amount = Pop();
        int dx = HintMath.Mul14(amount, _freedomVector.X);
        int dy = HintMath.Mul14(amount, _freedomVector.Y);
        uint count = _loopCounter;
        _loopCounter = 1;
        bool didIup = _didIupX && _didIupY;
        for (uint i = 0; i < count; i++)
        {
            long p = PopUsize();
            if (BackwardCompatibility)
            {
                if (inTwilight || (!didIup && ((_isComposite && _freedomVector.Y != 0) || Zp2.IsTouched(p, CoordAxis.Y))))
                {
                    MoveZp2Point(p, dx, dy, true);
                }
            }
            else
            {
                MoveZp2Point(p, dx, dy, true);
            }
        }
    }

    private void OpMsirp(int opcode)
    {
        int distance = Pop();
        long pointIx = PopUsize();
        if (!_isPedantic && (!InBounds(_zp1, pointIx) || !InBounds(_zp0, _rp0)))
        {
            return;
        }
        if (_zp1 == ZonePointer.Twilight)
        {
            Zp1.PointRef(pointIx) = Zp0.GetOriginal(_rp0);
            MoveOriginal(_zp1, pointIx, distance);
            Zp1.PointRef(pointIx) = Zp1.GetOriginal(pointIx);
        }
        int d = Project(Zp1.Point(pointIx), Zp0.Point(_rp0));
        MovePoint(_zp1, pointIx, unchecked(distance - d));
        _rp1 = _rp0;
        _rp2 = pointIx;
        if ((opcode & 1) != 0)
        {
            _rp0 = pointIx;
        }
    }

    private void OpMdap(int opcode)
    {
        long p = PopUsize();
        if (!_isPedantic && !InBounds(_zp0, p))
        {
            _rp0 = p;
            _rp1 = p;
            return;
        }
        int distance = 0;
        if ((opcode & 1) != 0)
        {
            int curDist = Project(Zp0.Point(p), default);
            distance = _round.Round(curDist) - curDist;
        }
        MovePoint(_zp0, p, distance);
        _rp0 = p;
        _rp1 = p;
    }

    private void OpMiap(int opcode)
    {
        long cvtEntry = PopUsize();
        long pointIx = PopUsize();
        int distance = CvtGet(cvtEntry);
        if (_zp0 == ZonePointer.Twilight)
        {
            TtZone z = Zp0;
            ref TtPoint original = ref z.OriginalRef(pointIx);
            original.X = HintMath.Mul14(distance, _freedomVector.X);
            original.Y = HintMath.Mul14(distance, _freedomVector.Y);
            z.PointRef(pointIx) = original;
        }
        int originalDistance = Project(Zp0.Point(pointIx), default);
        if ((opcode & 1) != 0)
        {
            int delta = Math.Abs(unchecked(distance - originalDistance));
            if (delta > Retained.ControlValueCutin)
            {
                distance = originalDistance;
            }
            distance = _round.Round(distance);
        }
        MovePoint(_zp0, pointIx, unchecked(distance - originalDistance));
        _rp0 = pointIx;
        _rp1 = pointIx;
    }

    private void OpMdrp(int opcode)
    {
        long p = PopUsize();
        if (!_isPedantic && (!InBounds(_zp1, p) || !InBounds(_zp0, _rp0)))
        {
            _rp1 = _rp0;
            _rp2 = p;
            if ((opcode & 16) != 0)
            {
                _rp0 = p;
            }
            return;
        }
        int originalDistance;
        if (_zp0 == ZonePointer.Twilight || _zp1 == ZonePointer.Twilight)
        {
            originalDistance = DualProject(Zp1.GetOriginal(p), Zp0.GetOriginal(_rp0));
        }
        else
        {
            int dist = DualProject(Zp1.GetUnscaled(p), Zp0.GetUnscaled(_rp0));
            originalDistance = HintMath.Mul(dist, UnscaledToPixels);
        }
        int cutin = Retained.SingleWidthCutin;
        int value = Retained.SingleWidth;
        if (cutin > 0 && originalDistance < value + cutin && originalDistance > value - cutin)
        {
            originalDistance = originalDistance >= 0 ? value : -value;
        }
        int distance = (opcode & 4) != 0 ? _round.Round(originalDistance) : originalDistance;
        if ((opcode & 8) != 0)
        {
            int minDistance = Retained.MinDistance;
            if (originalDistance >= 0)
            {
                if (distance < minDistance)
                {
                    distance = minDistance;
                }
            }
            else if (distance > -minDistance)
            {
                distance = -minDistance;
            }
        }
        originalDistance = Project(Zp1.Point(p), Zp0.Point(_rp0));
        MovePoint(_zp1, p, unchecked(distance - originalDistance));
        _rp1 = _rp0;
        _rp2 = p;
        if ((opcode & 16) != 0)
        {
            _rp0 = p;
        }
    }

    private void OpMirp(int opcode)
    {
        long n = (long)Pop() + 1;
        long p = PopUsize();
        // (pop() + 1) as usize: a negative sum is a huge index.
        if (n < 0)
        {
            n = long.MaxValue;
        }
        if (!_isPedantic && (!InBounds(_zp1, p) || !InBounds(_zp0, _rp0) || n > _cvt.Length))
        {
            _rp1 = _rp0;
            if ((opcode & 16) != 0)
            {
                _rp0 = p;
            }
            _rp2 = p;
            return;
        }
        int cvtDistance = n == 0 ? 0 : CvtGet(n - 1);
        int cutin = Retained.SingleWidthCutin;
        int value = Retained.SingleWidth;
        int delta = Math.Abs(unchecked(cvtDistance - value));
        if (delta < cutin)
        {
            cvtDistance = cvtDistance >= 0 ? value : -value;
        }
        if (_zp1 == ZonePointer.Twilight)
        {
            int d = cvtDistance;
            TtPoint p2 = Zp0.GetOriginal(_rp0);
            ref TtPoint p1 = ref Zp1.OriginalRef(p);
            p1.X = p2.X + HintMath.Mul(d, _freedomVector.X);
            p1.Y = p2.Y + HintMath.Mul(d, _freedomVector.Y);
            Zp1.PointRef(p) = p1;
        }
        int originalDistance = DualProject(Zp1.GetOriginal(p), Zp0.GetOriginal(_rp0));
        int currentDistance = Project(Zp1.Point(p), Zp0.Point(_rp0));
        if (Retained.AutoFlip && (originalDistance ^ cvtDistance) < 0)
        {
            cvtDistance = unchecked(-cvtDistance);
        }
        int distance;
        if ((opcode & 4) != 0)
        {
            if (_zp0 == _zp1)
            {
                delta = Math.Abs(unchecked(cvtDistance - originalDistance));
                if (delta > Retained.ControlValueCutin)
                {
                    cvtDistance = originalDistance;
                }
            }
            distance = _round.Round(cvtDistance);
        }
        else
        {
            distance = cvtDistance;
        }
        if ((opcode & 8) != 0)
        {
            int minDistance = Retained.MinDistance;
            if (originalDistance >= 0)
            {
                if (distance < minDistance)
                {
                    distance = minDistance;
                }
            }
            else if (distance > -minDistance)
            {
                distance = -minDistance;
            }
        }
        MovePoint(_zp1, p, unchecked(distance - currentDistance));
        _rp1 = _rp0;
        if ((opcode & 16) != 0)
        {
            _rp0 = p;
        }
        _rp2 = p;
    }

    private void OpAlignrp()
    {
        uint count = _loopCounter;
        _loopCounter = 1;
        for (uint i = 0; i < count; i++)
        {
            long p = PopUsize();
            int distance = Project(Zp1.Point(p), Zp0.Point(_rp0));
            MovePoint(_zp1, p, unchecked(-distance));
        }
    }

    private void OpIsect()
    {
        long b1 = PopUsize();
        long b0 = PopUsize();
        long a1 = PopUsize();
        long a0 = PopUsize();
        long pointIx = PopUsize();
        TtPoint pa0 = Zp1.Point(a0), pa1 = Zp1.Point(a1);
        TtPoint pb0 = Zp0.Point(b0), pb1 = Zp0.Point(b1);
        unchecked
        {
            int dbx = pb1.X - pb0.X;
            int dby = pb1.Y - pb0.Y;
            int dax = pa1.X - pa0.X;
            int day = pa1.Y - pa0.Y;
            int dx = pb0.X - pa0.X;
            int dy = pb0.Y - pa0.Y;
            int discriminant = HintMath.MulDiv(dax, -dby, 0x40) + HintMath.MulDiv(day, dbx, 0x40);
            int dotproduct = HintMath.MulDiv(dax, dbx, 0x40) + HintMath.MulDiv(day, dby, 0x40);
            int absDisc = discriminant == int.MinValue ? int.MinValue : Math.Abs(discriminant);
            int absDot = dotproduct == int.MinValue ? int.MinValue : Math.Abs(dotproduct);
            ref TtPoint point = ref Zp2.PointRef(pointIx);
            if (absDisc * 19 > absDot)
            {
                int v = HintMath.MulDiv(dx, -dby, 0x40) + HintMath.MulDiv(dy, dbx, 0x40);
                int x = HintMath.MulDiv(v, dax, discriminant);
                int y = HintMath.MulDiv(v, day, discriminant);
                point.X = pa0.X + x;
                point.Y = pa0.Y + y;
            }
            else
            {
                point.X = (pa0.X + pa1.X + pb0.X + pb1.X) / 4;
                point.Y = (pa0.Y + pa1.Y + pb0.Y + pb1.Y) / 4;
            }
        }
        Zp2.Touch(pointIx, CoordAxis.Both);
    }

    private void OpAlignpts()
    {
        long p2 = PopUsize();
        long p1 = PopUsize();
        int distance = Project(Zp0.Point(p2), Zp1.Point(p1)) / 2;
        MovePoint(_zp1, p1, distance);
        MovePoint(_zp0, p2, unchecked(-distance));
    }

    private void OpIp()
    {
        uint count = _loopCounter;
        _loopCounter = 1;
        if (!_isPedantic && (!InBounds(_zp0, _rp1) || !InBounds(_zp1, _rp2)))
        {
            return;
        }
        bool inTwilight = _zp0 == ZonePointer.Twilight || _zp1 == ZonePointer.Twilight || _zp2 == ZonePointer.Twilight;
        TtPoint orusBase = inTwilight ? Zp0.GetOriginal(_rp1) : Zp0.GetUnscaled(_rp1);
        TtPoint curBase = Zp0.Point(_rp1);
        int oldRange = inTwilight ? DualProject(Zp1.GetOriginal(_rp2), orusBase) : DualProject(Zp1.GetUnscaled(_rp2), orusBase);
        int curRange = Project(Zp1.Point(_rp2), curBase);
        for (uint i = 0; i < count; i++)
        {
            long point = PopUsize();
            if (!_isPedantic && !InBounds(_zp2, point))
            {
                continue;
            }
            int originalDistance = inTwilight ? DualProject(Zp2.GetOriginal(point), orusBase) : DualProject(Zp2.GetUnscaled(point), orusBase);
            int curDistance = Project(Zp2.Point(point), curBase);
            int newDistance = originalDistance != 0
                ? oldRange != 0 ? HintMath.MulDiv(originalDistance, curRange, oldRange) : originalDistance
                : 0;
            MovePoint(_zp2, point, unchecked(newDistance - curDistance));
        }
    }

    private void OpIup(int opcode)
    {
        CoordAxis axis = (opcode & 1) != 0 ? CoordAxis.X : CoordAxis.Y;
        bool run = true;
        if (BackwardCompatibility)
        {
            if (_didIupX && _didIupY)
            {
                run = false;
            }
            if (axis == CoordAxis.X)
            {
                _didIupX = true;
            }
            else
            {
                _didIupY = true;
            }
        }
        if (run)
        {
            Zone(ZonePointer.Glyph).Iup(axis);
        }
    }

    private void OpUtp()
    {
        long p = PopUsize();
        bool fx = _freedomVector.X != 0, fy = _freedomVector.Y != 0;
        if (fx || fy)
        {
            Zp0.Untouch(p, fx && fy ? CoordAxis.Both : fx ? CoordAxis.X : CoordAxis.Y);
        }
    }
}
