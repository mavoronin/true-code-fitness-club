namespace Application.Enrollments;

public sealed record EnrollmentPass(int RemainingVisits, DateOnly ValidUntil);
