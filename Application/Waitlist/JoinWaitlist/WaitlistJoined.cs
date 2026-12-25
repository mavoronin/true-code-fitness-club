namespace Application.Waitlist.JoinWaitlist;

public sealed record WaitlistJoined(long Id, long ClassId, int Seats, int Position, DateTime CreatedAt);
