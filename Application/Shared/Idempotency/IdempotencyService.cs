using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Application.Shared.Booking;
using DataAccessLayer.Entities;
using DataAccessLayer.UnitOfWork;

namespace Application.Shared.Idempotency;

internal sealed class IdempotencyService(IUnitOfWork unit)
{
    public const string Enrollment = "enrollment";
    public const string Waitlist = "waitlist";

    public async Task<Result<T>> ExecuteAsync<T>(
        string operation, ICreationRequest request, Func<Task<Result<T>>> create, CancellationToken ct)
        where T : class
    {
        var candidate = new IdempotencyRecord
        {
            UserId = request.UserId,
            Operation = operation,
            KeyHash = SHA256.HashData(Encoding.UTF8.GetBytes(request.Key!)),
            RequestHash = HashRequest(request.ClassId, request.Seats),
            CreatedAt = request.RequestedAt.AtDatabasePrecision()
        };
        var record = await unit.Idempotency.ClaimAsync(candidate, ct);

        // решение: храним первый ответ без ограничения срока. Бронь и место в очереди могут измениться.
        if (record.ResponseJson != null)
        {
            var response = JsonSerializer.Deserialize<T>(record.ResponseJson, JsonSerializerOptions.Web);
            return new Result<T>.Success(response ?? throw new InvalidOperationException("Missing creation response."));
        }

        var result = await create();
        if (result is Result<T>.Success success)
        {
            record.ResponseJson = JsonSerializer.Serialize(success.Value, JsonSerializerOptions.Web);
        }

        return result;
    }

    private static byte[] HashRequest(long classId, int seats)
    {
        // решение: фиксированная ширина чисел исключает зависимость от порядка полей и оформления JSON.
        Span<byte> values = stackalloc byte[sizeof(long) + sizeof(int)];
        BinaryPrimitives.WriteInt64BigEndian(values, classId);
        BinaryPrimitives.WriteInt32BigEndian(values[sizeof(long)..], seats);
        return SHA256.HashData(values);
    }
}
