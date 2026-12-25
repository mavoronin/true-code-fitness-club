using Application.Shared;
using Common.Messaging;

namespace Application.Waitlist.LeaveWaitlist;

public sealed record LeaveWaitlistCommand(long UserId, long Id) : ICommand<Result<WaitlistCancelled>>;
