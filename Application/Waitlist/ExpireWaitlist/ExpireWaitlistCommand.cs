using Application.Shared;
using Common.Messaging;

namespace Application.Waitlist.ExpireWaitlist;

public sealed record ExpireWaitlistCommand(long ClassId) : ICommand<Result<int>>;
