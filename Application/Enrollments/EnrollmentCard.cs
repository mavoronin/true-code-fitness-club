namespace Application.Enrollments;

public sealed record EnrollmentCard(
    long Id,
    string Status,
    int Seats,
    DateTime CreatedAt,
    EnrollmentClass Class,
    EnrollmentPass Pass);
