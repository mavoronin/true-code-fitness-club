using Application.Shared;
using Application.Shared.Booking;
using Common.Messaging;

namespace Application.Waitlist.JoinWaitlist;

public sealed record JoinWaitlistCommand(long UserId, long ClassId, int Seats, string? Key, DateTime RequestedAt)
    : ICreationRequest, ICommand<Result<WaitlistJoined>>;
