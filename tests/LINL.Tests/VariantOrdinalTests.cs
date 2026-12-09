using LINL.Services;

namespace LINL.Tests;

public sealed class VariantOrdinalTests
{
    [Fact]
    public void SortsChineseStandardOrdinalsNumerically()
    {
        var files = new[] { "十.mp3", "二.mp3", "一.mp3", "九.mp3", "三.mp3" };

        var sorted = files.OrderBy(path => path, NaturalStringComparer.Instance).ToArray();

        Assert.Equal(
            ["一.mp3", "二.mp3", "三.mp3", "九.mp3", "十.mp3"],
            sorted);
    }

    [Fact]
    public void SortsFormalChineseOrdinalsNumerically()
    {
        var files = new[] { "拾.mp3", "叁.mp3", "壹.mp3", "贰.mp3" };

        var sorted = files.OrderBy(path => path, NaturalStringComparer.Instance).ToArray();

        Assert.Equal(["壹.mp3", "贰.mp3", "叁.mp3", "拾.mp3"], sorted);
    }

    [Fact]
    public void SortsHeavenlyStemOrdinalsNumerically()
    {
        var files = new[] { "丙.mp3", "甲.mp3", "丁.mp3", "乙.mp3" };

        var sorted = files.OrderBy(path => path, NaturalStringComparer.Instance).ToArray();

        Assert.Equal(["甲.mp3", "乙.mp3", "丙.mp3", "丁.mp3"], sorted);
    }

    [Fact]
    public void SortsMultiCharacterChineseNumbersNumerically()
    {
        var files = new[] { "十二.mp3", "九.mp3", "十一.mp3", "十.mp3", "一百二十三.mp3" };

        var sorted = files.OrderBy(path => path, NaturalStringComparer.Instance).ToArray();

        Assert.Equal(
            ["九.mp3", "十.mp3", "十一.mp3", "十二.mp3", "一百二十三.mp3"],
            sorted);
    }

    [Fact]
    public void SortsMixedArabicAndChineseOrdinalsNumerically()
    {
        var files = new[] { "第10题.mp3", "第一题.mp3", "第九题.mp3", "第2题.mp3", "第十二题.mp3" };

        var sorted = files.OrderBy(path => path, NaturalStringComparer.Instance).ToArray();

        Assert.Equal(
            ["第一题.mp3", "第2题.mp3", "第九题.mp3", "第10题.mp3", "第十二题.mp3"],
            sorted);
    }

    [Theory]
    [InlineData("一", "壹")]
    [InlineData("一", "1")]
    [InlineData("二", "两")]
    [InlineData("二", "兩")]
    [InlineData("贰", "貳")]
    [InlineData("十", "拾")]
    [InlineData("十", "10")]
    [InlineData("十万", "100000")]
    [InlineData("一百二十三", "123")]
    [InlineData("甲", "一")]
    public void TreatsEquivalentOrdinalFormsAsEqual(string left, string right)
    {
        Assert.Equal(0, NaturalStringComparer.Instance.Compare(left, right));
    }

    [Fact]
    public void SortsLargeChineseNumbersUsingTenThousandUnits()
    {
        var files = new[] { "十一万.mp3", "一万.mp3", "十万.mp3", "二万.mp3" };

        var sorted = files.OrderBy(path => path, NaturalStringComparer.Instance).ToArray();

        Assert.Equal(["一万.mp3", "二万.mp3", "十万.mp3", "十一万.mp3"], sorted);
    }

    [Fact]
    public void CanDisableVariantOrdinalRecognition()
    {
        var comparer = new NaturalStringComparer(recognizeVariantOrdinals: false);

        Assert.True(comparer.Compare("十", "二") > 0);
        Assert.True(comparer.Compare("一", "1") > 0);
        Assert.True(comparer.Compare("2", "10") < 0);
    }

    [Fact]
    public void ScansFolderWithChineseOrdinalFileNamesInNumericOrder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "linl-cn-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);

        try
        {
            foreach (var name in new[] { "十.mp3", "二.mp3", "一.mp3", "叁.mp3" })
                File.WriteAllText(Path.Combine(folder, name), "not real audio");

            var files = PlaylistBuilder.Scan(
                folder,
                includeSubfolders: false,
                excludePatterns: null,
                recognizeVariantOrdinals: true);

            Assert.Equal(
                ["一.mp3", "二.mp3", "叁.mp3", "十.mp3"],
                files.Select(path => Path.GetFileName(path)!).ToArray());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
