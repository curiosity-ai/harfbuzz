using System.Buffers;
using System.IO.MemoryMappedFiles;

namespace HarfBuzz;

/// <summary>How font files are brought into memory.</summary>
public enum FontDataLoading : byte
{
    /// <summary>Read the whole file into a managed array.</summary>
    ReadAll,
    /// <summary>
    /// Memory-map the file read-only; pages load on demand and are shared with other processes.
    /// The file must not be shortened or replaced in place while the font is in use: reading a page
    /// past the new end of the file faults and ends the process. Use <see cref="ReadAll"/> for files
    /// that other programs may rewrite.
    /// </summary>
    MemoryMap,
}

/// <summary>Helpers that open font files as <see cref="ReadOnlyMemory{T}"/>.</summary>
public static class FontData
{
    /// <summary>
    /// Opens <paramref name="path"/> using <paramref name="loading"/>. With <see cref="FontDataLoading.MemoryMap"/>
    /// the file must stay unchanged while the returned memory is in use (see that value).
    /// </summary>
    public static ReadOnlyMemory<byte> Open(string path, FontDataLoading loading) => loading switch
    {
        FontDataLoading.ReadAll => File.ReadAllBytes(path),
        FontDataLoading.MemoryMap => MappedFontMemory.Create(path),
    };

    /// <summary>Reads a font file asynchronously into memory.</summary>
    public static async ValueTask<ReadOnlyMemory<byte>> ReadAsync(string path, CancellationToken cancellationToken = default) =>
        await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
}

/// <summary>
/// A read-only memory-mapped file exposed as <see cref="Memory{T}"/>. There is deliberately no
/// finalizer (CA2015): a span over the mapping can outlive the last reference to its memory, so the
/// view is unmapped only by an explicit dispose or at process exit. Fonts are long-lived, so this
/// trades a bounded amount of address space for safety.
/// </summary>
internal sealed unsafe class MappedFontMemory : MemoryManager<byte>
{
    private readonly MemoryMappedFile _file;
    private readonly MemoryMappedViewAccessor _view;
    private readonly int _length;
    private byte* _pointer;

    private MappedFontMemory(MemoryMappedFile file, MemoryMappedViewAccessor view, int length)
    {
        _file = file;
        _view = view;
        _length = length;
        byte* p = null;
        // SAFETY: AcquirePointer adds a reference to the view handle so it stays mapped until Dispose.
        _view.SafeMemoryMappedViewHandle.AcquirePointer(ref p);
        _pointer = p + _view.PointerOffset;
    }

    public static ReadOnlyMemory<byte> Create(string path)
    {
        long length = new FileInfo(path).Length;
        if (length == 0)
        {
            return ReadOnlyMemory<byte>.Empty;
        }
        if (length > int.MaxValue)
        {
            throw new FontFormatException("Font file is too large.");
        }
        var file = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
        MemoryMappedViewAccessor? view = null;
        try
        {
            view = file.CreateViewAccessor(0, length, MemoryMappedFileAccess.Read);
            return new MappedFontMemory(file, view, (int)length).Memory;
        }
        catch
        {
            // Nothing holds the mapping yet: release the view and the file instead of leaking their handles.
            view?.Dispose();
            file.Dispose();
            throw;
        }
    }

    public override Span<byte> GetSpan()
    {
        ObjectDisposedException.ThrowIf(_pointer == null, this);
        // SAFETY: the view maps _length readable bytes at _pointer and stays mapped until Dispose.
        return new Span<byte>(_pointer, _length);
    }

    public override MemoryHandle Pin(int elementIndex = 0)
    {
        ObjectDisposedException.ThrowIf(_pointer == null, this);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)elementIndex, (uint)_length, nameof(elementIndex));
        // SAFETY: mapped memory never moves; the handle is valid while this manager is alive.
        return new MemoryHandle(_pointer + elementIndex, default, this);
    }

    public override void Unpin() { }

    protected override void Dispose(bool disposing)
    {
        if (_pointer == null)
        {
            return;
        }
        _pointer = null;
        _view.SafeMemoryMappedViewHandle.ReleasePointer();
        if (disposing)
        {
            _view.Dispose();
            _file.Dispose();
        }
    }
}
