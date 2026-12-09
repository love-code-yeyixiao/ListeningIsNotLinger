using LINL.Services;

namespace LINL.Tests;

public sealed class NaturalStringComparerTests
{
    [Fact]
    public void SortsNumericFileNamesLikeAClassroomPlaylist()
    {
        var files = new[] { "10 - wrap up.mp3", "2 - dialogue.mp3", "1 - greeting.mp3" };

        var sorted = files.OrderBy(path => path, NaturalStringComparer.Instance).ToArray();

        Assert.Equal(
            ["1 - greeting.mp3", "2 - dialogue.mp3", "10 - wrap up.mp3"],
            sorted);
    }

    [Fact]
    public void HandlesNamesWithAndWithoutLeadingZeros()
    {
        Assert.True(NaturalStringComparer.Instance.Compare("02.mp3", "10.mp3") < 0);
        Assert.True(NaturalStringComparer.Instance.Compare("02.mp3", "2.mp3") == 0);
        Assert.True(NaturalStringComparer.Instance.Compare("Unit 2", "Unit 10") < 0);
    }
}

public sealed class PlaylistBuilderTests
{
    [Theory]
    [InlineData("01 - listening.mp3", "答案", false)]
    [InlineData("答案页.mp3", "答案", true)]
    [InlineData("听力原文-01.mp3", "原文", true)]
    [InlineData("ANSWER.mp3", "answer", true)]
    [InlineData("notes.txt", "*.txt", true)]
    [InlineData("reading.mp3", "*.txt", false)]
    [InlineData("track.mp3", "答案;原文;*.txt", false)]
    public void ExcludesFilesBySubstringOrWildcard(string fileName, string patterns, bool expected)
    {
        Assert.Equal(expected, PlaylistBuilder.IsExcluded(fileName, patterns));
    }

    [Fact]
    public void ScansFolderInNaturalOrderAndAppliesExclusions()
    {
        var folder = Path.Combine(Path.GetTempPath(), "linl-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);

        try
        {
            foreach (var name in new[]
                     {
                         "10 - wrap up.mp3", "2 - dialogue.mp3", "1 - greeting.mp3",
                         "答案.mp3", "notes.txt"
                     })
            {
                File.WriteAllText(Path.Combine(folder, name), "not real audio");
            }

            var files = PlaylistBuilder.Scan(folder, includeSubfolders: false, excludePatterns: "答案");

            Assert.Equal(3, files.Count);
            Assert.Equal("1 - greeting.mp3", Path.GetFileName(files[0]));
            Assert.Equal("2 - dialogue.mp3", Path.GetFileName(files[1]));
            Assert.Equal("10 - wrap up.mp3", Path.GetFileName(files[2]));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void CustomOrderMovesRequestedFilesFirstAndKeepsOthersNatural()
    {
        var files = new[] { "1.mp3", "2.mp3", "3.mp3", "4.mp3" };
        var custom = new[] { Path.GetFullPath("3.mp3"), Path.GetFullPath("1.mp3") };

        var ordered = PlaylistBuilder.ApplyCustomOrder(
            files.Select(Path.GetFullPath).ToArray(),
            custom);

        Assert.Equal(
            [Path.GetFullPath("3.mp3"), Path.GetFullPath("1.mp3"),
             Path.GetFullPath("2.mp3"), Path.GetFullPath("4.mp3")],
            ordered);
    }
}
