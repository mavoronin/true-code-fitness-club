namespace Application.Shared.Booking;

public interface ICreationRequest
{
    long UserId { get; }

    long ClassId { get; }

    int Seats { get; }

    string? Key { get; }

    DateTime RequestedAt { get; }
}
