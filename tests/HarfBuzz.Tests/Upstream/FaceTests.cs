// Port of test/api/test-face.c: faces from files and blobs, by loader, with a named-instance index.
namespace HarfBuzz.Tests.Upstream;

#pragma warning disable IDE1006, CA1822

public sealed class FaceTests
{
    private const string FontFile = "fonts/Roboto-Regular.ac.ttf";
    private const int FaceIndex = 0;
    private static readonly Tag s_headTag = Tag.Create('h', 'e', 'a', 'd');

    private static string Path => ApiFonts.PathOf(FontFile);

    private static byte[] MasterHead()
    {
        byte[] head = ApiFonts.Face(FontFile).ReferenceTable(s_headTag).ToArray();
        Assert.True(head.Length > 0);
        return head;
    }

    private static void CheckFace(Face? face)
    {
        Assert.NotNull(face);
        Assert.Equal(MasterHead(), face.ReferenceTable(s_headTag).ToArray());
    }

    public static TheoryData<string?> LoaderNames()
    {
        var data = new TheoryData<string?> { "" };
        foreach (string loader in Face.Loaders)
        {
            data.Add(loader);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(LoaderNames))]
    public void test_create_from_file_using(string? loader)
    {
        Assert.True(Face.TryCreateFromFile(Path, FaceIndex, loader, out Face? face));
        CheckFace(face);
    }

    [Theory]
    [MemberData(nameof(LoaderNames))]
    public void test_create_from_blob_using(string? loader)
    {
        byte[] blob = File.ReadAllBytes(Path);
        Assert.True(Face.TryCreate(blob, FaceIndex, loader, out Face? face));
        CheckFace(face);
    }

    [Fact]
    public void test_create_or_fail_named_instance_index()
    {
        byte[] blob = File.ReadAllBytes(Path);
        int index = FaceIndex | (1 << 16);
        Assert.True(Face.TryCreate(blob, index, out Face? face));
        Assert.Equal(index, face.Index);
        CheckFace(face);

        Assert.False(Face.TryCreate(blob, Face.Count(blob) | (1 << 16), out face));
        Assert.Null(face);
    }

    [Fact]
    public void test_default_loader_environment()
    {
        // HB_FACE_LOADER only picks among native loaders; the default (null) loader is the OpenType one.
        byte[] blob = File.ReadAllBytes(Path);
        Assert.True(Face.TryCreateFromFile(Path, FaceIndex, null, out Face? face));
        CheckFace(face);
        Assert.True(Face.TryCreate(blob, FaceIndex, null, out face));
        CheckFace(face);
    }

    [Fact]
    public void UnknownLoaderAndMissingFileFail()
    {
        byte[] blob = File.ReadAllBytes(Path);
        Assert.False(Face.TryCreate(blob, FaceIndex, "ft", out _));
        Assert.False(Face.TryCreateFromFile(Path + ".missing", FaceIndex, null, out _));
    }
}
