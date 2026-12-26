using System.Globalization;
using System.Text.Json;

namespace PuppyWorkbooks.Integration.Engine.WorksheetSteps;

public sealed class SortValueComparer : IComparer<object?>
{
    public static SortValueComparer Instance { get; } = new();

    public int Compare(object? x, object? y)
    {
        x = NormalizeJsonValue(x);
        y = NormalizeJsonValue(y);
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        if (TryGetNumericValue(x, out var numericX) && TryGetNumericValue(y, out var numericY))
            return numericX.CompareTo(numericY);

        if (x is string textX && y is string textY)
            return StringComparer.OrdinalIgnoreCase.Compare(textX, textY);

        if (x is IComparable comparable && x.GetType().IsInstanceOfType(y))
            return comparable.CompareTo(y);

        return StringComparer.OrdinalIgnoreCase.Compare(
            Convert.ToString(x, CultureInfo.InvariantCulture),
            Convert.ToString(y, CultureInfo.InvariantCulture));
    }

    private static object? NormalizeJsonValue(object? value)
    {
        if (value is not JsonElement json) return value;
        return json.ValueKind switch
        {
            JsonValueKind.String => json.GetString(),
            JsonValueKind.Number when json.TryGetDecimal(out var number) => number,
            JsonValueKind.Number => json.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            _ => json.ToString()
        };
    }

    private static bool TryGetNumericValue(object? value, out decimal numeric)
    {
        var text = value switch
        {
            string stringValue => stringValue,
            IConvertible convertible when value is not bool =>
                Convert.ToString(convertible, CultureInfo.InvariantCulture),
            _ => null
        };
        return decimal.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands,
            CultureInfo.InvariantCulture, out numeric);
    }
}