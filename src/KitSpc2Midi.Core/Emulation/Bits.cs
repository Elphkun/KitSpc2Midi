namespace KitSpc2Midi.Core.Emulation;

// Small value types that behave like C's uint8_t, uint16_t and bool, so the SPC700 core
// ported from LakeSnes (C) keeps its arithmetic exactly: assigning an int wraps it to the
// type's width, and a flag assigned any non-zero value is true.

internal readonly struct U8
{
    private readonly byte _v;
    private U8(int v) => _v = (byte)v;
    public static implicit operator U8(int v) => new(v);
    public static implicit operator int(U8 v) => v._v;
    public static U8 operator ++(U8 v) => new(v._v + 1);
    public static U8 operator --(U8 v) => new(v._v - 1);
    public override string ToString() => _v.ToString("X2");
}

internal readonly struct U16
{
    private readonly ushort _v;
    private U16(int v) => _v = (ushort)v;
    public static implicit operator U16(int v) => new(v);
    public static implicit operator int(U16 v) => v._v;
    public static U16 operator ++(U16 v) => new(v._v + 1);
    public static U16 operator --(U16 v) => new(v._v - 1);
    public override string ToString() => _v.ToString("X4");
}

internal readonly struct B
{
    private readonly bool _v;
    private B(bool v) => _v = v;
    public static implicit operator B(int v) => new(v != 0);
    public static implicit operator B(bool v) => new(v);
    public static implicit operator bool(B v) => v._v;
    public static implicit operator int(B v) => v._v ? 1 : 0;
    public static B operator !(B v) => new(!v._v);
    public static bool operator true(B v) => v._v;
    public static bool operator false(B v) => !v._v;
}
