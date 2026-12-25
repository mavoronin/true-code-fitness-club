using System.Buffers.Text;
using System.Globalization;
using System.Text;

namespace Application.Schedule.GetSchedule;

public sealed record ScheduleCursor(DateTime StartsAt, long ClassId)
{
    // решение: курсор хранит только позицию в расписании. Фильтры и пользователя определяет текущий запрос.
    public string Encode()
    {
        var value = FormattableString.Invariant($"{StartsAt.Ticks}:{ClassId}");
        return Base64Url.EncodeToString(Encoding.ASCII.GetBytes(value));
    }

    public static bool TryParse(string? token, out ScheduleCursor? cursor)
    {
        cursor = null;
        // решение: 19 цифр времени, разделитель и до 20 знаков идентификатора дают не больше 54 символов Base64Url.
        if (string.IsNullOrEmpty(token) || token.Length > 54 || !Base64Url.IsValid(token))
        {
            return false;
        }

        var parts = Encoding.ASCII.GetString(Base64Url.DecodeFromChars(token)).Split(':');
        if (parts.Length != 2 ||
            !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) ||
            ticks > DateTime.MaxValue.Ticks || ticks % TimeSpan.TicksPerMicrosecond != 0 ||
            !long.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var id))
        {
            return false;
        }

        var position = new ScheduleCursor(new DateTime(ticks, DateTimeKind.Utc), id);
        if (position.Encode() != token)
        {
            return false;
        }

        cursor = position;
        return true;
    }
}
