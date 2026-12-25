using System.Globalization;
using System.Text.RegularExpressions;

namespace WebApi.Requests;

public static partial class QueryDates
{
    // решение: стандартный разбор .NET допускает пустую дробную часть и одну цифру часа в смещении.
    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}(?::[0-9]{2}(?:\.[0-9]{1,7})?)?(?:Z|[+-][0-9]{2}:?[0-9]{2})?\z")]
    private static partial Regex MomentFormat();

    public static bool TryParseMoment(string? value, out DateTime utc)
    {
        if (value == null || !MomentFormat().IsMatch(value))
        {
            utc = default;
            return false;
        }

        var parsed = DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var moment);
        utc = moment.UtcDateTime;
        return parsed;
    }

    public static bool TryParseDate(string? value, out DateOnly date) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}
