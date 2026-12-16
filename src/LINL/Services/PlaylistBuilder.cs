using System.Text.RegularExpressions;

namespace LINL.Services;

public static partial class PlaylistBuilder
{
    public static readonly string[] AudioExtensions =
    [
        ".mp3", ".wav", ".flac", ".m4a", ".aac", ".ogg", ".opus", ".wma", ".ape", ".alac", ".aiff", ".aif"
    ];

    public static List<string> Scan(
        string folder,
        bool includeSubfolders,
        string? excludePatterns,
        bool recognizeVariantOrdinals = true)
    {
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException($"找不到文件夹：{folder}");

        var option = includeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        var pathComparer = new NaturalPathComparer(new NaturalStringComparer(recognizeVariantOrdinals));
        var files = Directory.EnumerateFiles(folder, "*", option)
            .Where(path => AudioExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .Where(path => !IsExcluded(Path.GetFileName(path), excludePatterns))
            .OrderBy(path => path, pathComparer)
            .ToList();

        return files;
    }

    public static bool IsExcluded(string fileName, string? patterns)
    {
        if (string.IsNullOrWhiteSpace(patterns))
            return false;

        foreach (var rawPattern in patterns.Split([';', '；', ',', '，', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var pattern = rawPattern.Trim();
            if (pattern.Length == 0)
                continue;

            if (pattern.IndexOfAny(['*', '?']) >= 0)
            {
                var regex = "^" + Regex.Escape(pattern)
                    .Replace(@"\*", ".*", StringComparison.Ordinal)
                    .Replace(@"\?", ".", StringComparison.Ordinal) + "$";
                if (Regex.IsMatch(fileName, regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    return true;
            }
            else if (fileName.Contains(pattern, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static List<string> ApplyCustomOrder(
        IEnumerable<string> files,
        IReadOnlyList<string> customOrder,
        bool recognizeVariantOrdinals = true)
    {
        var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < customOrder.Count; i++)
            rank[customOrder[i]] = i;

        var pathComparer = new NaturalPathComparer(new NaturalStringComparer(recognizeVariantOrdinals));

        return files
            .OrderBy(path => rank.TryGetValue(path, out var index) ? index : int.MaxValue)
            .ThenBy(path => path, pathComparer)
            .ToList();
    }

    private sealed class NaturalPathComparer(NaturalStringComparer comparer) : IComparer<string>
    {
        public int Compare(string? x, string? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return -1;
            if (y is null) return 1;

            // Compare the full path so files in the same subfolder stay
            // together (textbook A before textbook B) and only then order
            // the file names inside that folder naturally.
            var comparison = comparer.Compare(x, y);
            return comparison != 0 ? comparison : StringComparer.OrdinalIgnoreCase.Compare(x, y);
        }
    }
}
