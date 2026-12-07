using System.Globalization;

namespace Island.Core;

internal static class TimePickerValue
{
    public static bool TryParse(string input, out TimeOnly value)
    {
        var text = input.Trim();
        if (text.Length is 3 or 4 && text.All(char.IsAsciiDigit))
            text = text.Insert(text.Length - 2, ":");
        var parts = text.Split(':');
        if (parts.Length == 2 && Part(parts[0], 23, out var hours) && Part(parts[1], 59, out var minutes))
        {
            value = new(hours, minutes);
            return true;
        }
        value = default;
        return false;
    }

    public static bool Part(string text, int limit, out int value)
    {
        value = 0;
        return text.Length is 1 or 2 && text.All(char.IsAsciiDigit) &&
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value <= limit;
    }
}
