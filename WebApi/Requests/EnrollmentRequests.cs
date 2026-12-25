using System.Text.Json.Serialization;

namespace WebApi.Requests;

// решение: строгий разбор чисел нужен только новым операциям. Вход по паролю сохраняет прежние настройки JSON.
[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed class CreateEnrollmentRequest
{
    public required long ClassId { get; init; }

    public required int Seats { get; init; }
}

[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed class ChangeSeatsRequest
{
    public required int Seats { get; init; }
}
