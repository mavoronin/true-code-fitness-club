namespace Application.Enrollments.CancelEnrollment;

public sealed record EnrollmentCancelled(long Id, string Status, int RefundedVisits);
