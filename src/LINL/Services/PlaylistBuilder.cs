using System.Text.RegularExpressions;

namespace LINL.Services;

public static partial class PlaylistBuilder
{
    public static readonly string[] AudioExtensions =
    [
        ".mp3", ".wav", ".flac", ".m4a", ".aac", ".ogg", ".opus", ".wma", ".ape", ".alac", ".aiff", ".aif"
    ];

    public static List<string> Scan(string folder, bool includeSubfolders, string? excludePatterns)
    {
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException($"找不到文件夹：{folder}");

        var option = includeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        var files = Directory.EnumerateFiles(folder, "*", option)
            .Where(path => AudioExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .Where(path => !IsExcluded(Path.GetFileName(path), excludePatterns))
            .OrderBy(path => path, NaturalPathComparer.Instance)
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

    public static List<string> ApplyCustomOrder(IEnumerable<string> files, IReadOnlyList<string> customOrder)
    {
        var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < customOrder.Count; i++)
            rank[customOrder[i]] = i;

        return files
            .OrderBy(path => rank.TryGetValue(path, out var index) ? index : int.MaxValue)
            .ThenBy(path => path, NaturalPathComparer.Instance)
            .ToList();
    }

    private sealed class NaturalPathComparer : IComparer<string>
    {
        public static NaturalPathComparer Instance { get; } = new();

        public int Compare(string? x, string? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return -1;
            if (y is null) return 1;

            var comparison = NaturalStringComparer.Instance.Compare(Path.GetFileName(x), Path.GetFileName(y));
            return comparison != 0 ? comparison : NaturalStringComparer.Instance.Compare(x, y);
        }
    }
}
