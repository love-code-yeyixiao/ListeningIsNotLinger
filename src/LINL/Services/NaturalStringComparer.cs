using System.Numerics;

namespace LINL.Services;

/// <summary>
/// Sorts file names the way a teacher expects: 1, 2, 3, 10 instead of 1, 10, 2.
/// Optionally recognises Chinese ordinal forms such as 一/壹/甲.
/// </summary>
public sealed class NaturalStringComparer : IComparer<string>
{
    public static NaturalStringComparer Instance { get; } = new(recognizeVariantOrdinals: true);
    public static NaturalStringComparer ArabicOnlyInstance { get; } = new(recognizeVariantOrdinals: false);

    private readonly bool _recognizeVariantOrdinals;

    public NaturalStringComparer(bool recognizeVariantOrdinals = true)
    {
        _recognizeVariantOrdinals = recognizeVariantOrdinals;
    }

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        var ix = 0;
        var iy = 0;

        while (ix < x.Length && iy < y.Length)
        {
            if (TryReadNumber(x, ix, out var numberX, out var lengthX)
                && TryReadNumber(y, iy, out var numberY, out var lengthY))
            {
                var numberComparison = numberX.CompareTo(numberY);
                if (numberComparison != 0)
                    return numberComparison;

                ix += lengthX;
                iy += lengthY;
                continue;
            }

            var cx = char.ToUpperInvariant(x[ix]);
            var cy = char.ToUpperInvariant(y[iy]);
            if (cx != cy)
                return cx.CompareTo(cy);

            ix++;
            iy++;
        }

        return (x.Length - ix).CompareTo(y.Length - iy);
    }

    private bool TryReadNumber(string text, int index, out BigInteger value, out int length)
    {
        value = BigInteger.Zero;
        length = 0;

        if (index < 0 || index >= text.Length)
            return false;

        var first = text[index];

        if (char.IsDigit(first))
        {
            var end = index;
            while (end < text.Length && char.IsDigit(text[end]))
            {
                var digit = (int)char.GetNumericValue(text[end]);
                if (digit is < 0 or > 9)
                    break;

                value = value * 10 + digit;
                end++;
            }

            length = end - index;
            return length > 0;
        }

        if (!_recognizeVariantOrdinals)
            return false;

        if (TryGetHeavenlyStemValue(first, out var stemValue))
        {
            value = stemValue;
            length = 1;
            return true;
        }

        if (!IsChineseNumeralCharacter(first))
            return false;

        var numeralEnd = index;
        while (numeralEnd < text.Length && IsChineseNumeralCharacter(text[numeralEnd]))
            numeralEnd++;

        var token = text[index..numeralEnd];
        if (!TryParseChineseNumber(token, out value))
            return false;

        length = token.Length;
        return true;
    }

    private static bool TryParseChineseNumber(string token, out BigInteger value)
    {
        value = BigInteger.Zero;
        var total = BigInteger.Zero;
        var section = BigInteger.Zero;
        var number = BigInteger.Zero;
        var found = false;

        foreach (var character in token)
        {
            if (TryGetChineseDigit(character, out var digit))
            {
                number = number * 10 + digit;
                found = true;
                continue;
            }

            if (!TryGetChineseUnit(character, out var unit))
                return false;

            found = true;

            if (unit >= 10_000)
            {
                var baseValue = section + number;
                if (baseValue.IsZero)
                    baseValue = BigInteger.One;

                total += baseValue * unit;
                section = BigInteger.Zero;
                number = BigInteger.Zero;
            }
            else
            {
                section += (number.IsZero ? BigInteger.One : number) * unit;
                number = BigInteger.Zero;
            }
        }

        if (!found)
            return false;

        value = total + section + number;
        return true;
    }

    private static bool IsChineseNumeralCharacter(char character) =>
        TryGetChineseDigit(character, out _) || TryGetChineseUnit(character, out _);

    private static bool TryGetChineseDigit(char character, out BigInteger digit)
    {
        digit = character switch
        {
            '零' or '〇' => 0,
            '一' or '壹' => 1,
            '二' or '两' or '兩' or '贰' or '貳' => 2,
            '三' or '叁' or '參' => 3,
            '四' or '肆' => 4,
            '五' or '伍' => 5,
            '六' or '陆' or '陸' => 6,
            '七' or '柒' => 7,
            '八' or '捌' => 8,
            '九' or '玖' => 9,
            _ => -1
        };
        return digit >= 0;
    }

    private static bool TryGetChineseUnit(char character, out BigInteger unit)
    {
        unit = character switch
        {
            '十' or '拾' => 10,
            '百' or '佰' => 100,
            '千' or '仟' or '阡' => 1_000,
            '万' or '萬' => 10_000,
            '亿' or '億' => 100_000_000,
            _ => -1
        };
        return unit > 0;
    }

    private static bool TryGetHeavenlyStemValue(char character, out int value)
    {
        value = character switch
        {
            '甲' => 1,
            '乙' => 2,
            '丙' => 3,
            '丁' => 4,
            '戊' => 5,
            '己' => 6,
            '庚' => 7,
            '辛' => 8,
            '壬' => 9,
            '癸' => 10,
            _ => -1
        };
        return value > 0;
    }
}
