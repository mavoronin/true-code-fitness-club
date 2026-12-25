namespace WebApi.Waitlist;

public sealed class WaitlistExpirationOptions
{
    // решение: по умолчанию проверяем раз в минуту, чтобы завершать ожидания без запросов клиентов.
    public TimeSpan Interval { get; init; } = TimeSpan.FromMinutes(1);
}
