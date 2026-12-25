using DataAccessLayer.Entities;

namespace Application.Shared.Booking;

internal static class BookingRules
{
    // решение: при нескольких причинах сначала сообщаем об отмене, затем о начале занятия.
    public static string? ClassConflict(Class session, DateTime at) =>
        session.IsCancelled ? "class-cancelled" : at >= session.StartsAt ? "class-started" : null;

    public static string? PassConflict(Pass pass, int seats, DateTime at) =>
        DateOnly.FromDateTime(at) > pass.ValidUntil ? "pass-expired" :
        seats > pass.RemainingVisits ? "pass-exhausted" : null;
}
