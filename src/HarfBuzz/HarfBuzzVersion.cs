// Port of hb-version.h: the HarfBuzz version this library is a port of.
namespace HarfBuzz;

/// <summary>The version of HarfBuzz this library implements (<c>hb_version*</c>, <c>HB_VERSION_*</c>).</summary>
public static class HarfBuzzVersion
{
    /// <summary><c>HB_VERSION_MAJOR</c>.</summary>
    public const int Major = 15;

    /// <summary><c>HB_VERSION_MINOR</c>.</summary>
    public const int Minor = 2;

    /// <summary><c>HB_VERSION_MICRO</c>.</summary>
    public const int Micro = 0;

    /// <summary><c>HB_VERSION_STRING</c> / <c>hb_version_string</c>.</summary>
    public const string String = "15.2.0";

    /// <summary><c>hb_version_atleast</c>.</summary>
    public static bool AtLeast(int major, int minor, int micro) =>
        major < Major || (major == Major && (minor < Minor || (minor == Minor && micro <= Micro)));
}
