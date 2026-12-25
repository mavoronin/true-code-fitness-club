using Common.Database.Interfaces;

namespace DataAccessLayer.Entities;

public class WaitlistEntry : IEntity
{
    public long Id { get; set; }

    public long ClassId { get; set; }

    public long UserId { get; set; }

    public int Seats { get; set; }

    public DateTime CreatedAt { get; set; }

    public string Status { get; set; } = WaitlistStatus.Waiting;

    public long? EnrollmentId { get; set; }

    public Enrollment? Enrollment { get; set; }
}

public static class WaitlistStatus
{
    public const string Waiting = "waiting";
    public const string Promoted = "promoted";
    public const string Cancelled = "cancelled";
    public const string Rejected = "rejected";
    public const string Expired = "expired";
    public const string ClassCancelled = "class-cancelled";
}
