namespace LINL.Services;

/// <summary>
/// Sorts file names the way a teacher expects: 1, 2, 3, 10 instead of 1, 10, 2.
/// </summary>
public sealed class NaturalStringComparer : IComparer<string>
{
    public static NaturalStringComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        var ix = 0;
        var iy = 0;

        while (ix < x.Length && iy < y.Length)
        {
            if (char.IsDigit(x[ix]) && char.IsDigit(y[iy]))
            {
                var startX = ix;
                var startY = iy;
                while (ix < x.Length && char.IsDigit(x[ix])) ix++;
                while (iy < y.Length && char.IsDigit(y[iy])) iy++;

                var numberX = x[startX..ix].TrimStart('0');
                var numberY = y[startY..iy].TrimStart('0');
                if (numberX.Length == 0) numberX = "0";
                if (numberY.Length == 0) numberY = "0";

                if (numberX.Length != numberY.Length)
                    return numberX.Length.CompareTo(numberY.Length);

                var numberComparison = string.CompareOrdinal(numberX, numberY);
                if (numberComparison != 0)
                    return numberComparison;
            }
            else
            {
                var cx = char.ToUpperInvariant(x[ix]);
                var cy = char.ToUpperInvariant(y[iy]);
                if (cx != cy)
                    return cx.CompareTo(cy);
                ix++;
                iy++;
            }
        }

        return (x.Length - ix).CompareTo(y.Length - iy);
    }
}
