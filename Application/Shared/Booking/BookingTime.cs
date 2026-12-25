namespace Application.Shared.Booking;

internal static class BookingTime
{
    // решение: PostgreSQL хранит микросекунды. Усекаем время при записи, чтобы ответ совпал с карточкой.
    public static DateTime AtDatabasePrecision(this DateTime utc) =>
        utc.AddTicks(-(utc.Ticks % TimeSpan.TicksPerMicrosecond));
}
