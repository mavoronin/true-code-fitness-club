namespace Application.Enrollments.CreateEnrollment;

public sealed record EnrollmentCreated(long Id, long ClassId, int Seats, string Status, DateTime CreatedAt);
