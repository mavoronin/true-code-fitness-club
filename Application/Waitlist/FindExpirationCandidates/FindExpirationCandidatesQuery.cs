using Application.Shared;
using Common.Messaging;

namespace Application.Waitlist.FindExpirationCandidates;

public sealed record FindExpirationCandidatesQuery(long? AfterClassId) : IQuery<Result<long[]>>;
