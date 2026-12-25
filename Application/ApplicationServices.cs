using Application.Analytics.GetRoomLoad;
using Application.Enrollments;
using Application.Enrollments.CancelEnrollment;
using Application.Enrollments.ChangeSeats;
using Application.Enrollments.CreateEnrollment;
using Application.Enrollments.GetEnrollment;
using Application.Schedule.GetSchedule;
using Application.Shared;
using Application.Shared.Idempotency;
using Application.Shared.Validation;
using Application.Waitlist;
using Application.Waitlist.ExpireWaitlist;
using Application.Waitlist.FindExpirationCandidates;
using Application.Waitlist.JoinWaitlist;
using Application.Waitlist.LeaveWaitlist;
using Common.Messaging;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace Application;

public static class ApplicationServices
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(typeof(ApplicationServices).Assembly, includeInternalTypes: true);
        services.AddScoped<IdempotencyService>();
        services.AddScoped<WaitlistProcessor>();
        services.AddCommand<CreateEnrollmentCommand, EnrollmentCreated, CreateEnrollmentHandler>();
        services.AddCommand<ChangeSeatsCommand, EnrollmentCard, ChangeSeatsHandler>();
        services.AddCommand<CancelEnrollmentCommand, EnrollmentCancelled, CancelEnrollmentHandler>();
        services.AddCommand<JoinWaitlistCommand, WaitlistJoined, JoinWaitlistHandler>();
        services.AddCommand<LeaveWaitlistCommand, WaitlistCancelled, LeaveWaitlistHandler>();
        services.AddQuery<GetScheduleQuery, SchedulePage, GetScheduleHandler>();
        services.AddQuery<GetRoomLoadQuery, RoomLoadReport, GetRoomLoadHandler>();
        services.AddQuery<GetEnrollmentQuery, EnrollmentCard, GetEnrollmentHandler>();
        services.AddQuery<FindExpirationCandidatesQuery, long[], FindExpirationCandidatesHandler>();
        services.AddCommand<ExpireWaitlistCommand, int, ExpireWaitlistHandler>();
        return services;
    }

    // решение: контейнер передаёт обработчик напрямую. Тип команды или запроса определяет единственный сценарий.
    public static IServiceCollection AddCommand<TCommand, TResponse, THandler>(this IServiceCollection services)
        where TCommand : ICommand<Result<TResponse>>
        where THandler : class, ICommandHandler<TCommand, Result<TResponse>>
    {
        services.AddScoped<THandler>();
        return services.AddScoped<ICommandHandler<TCommand, Result<TResponse>>,
            ValidatedCommandHandler<TCommand, TResponse, THandler>>();
    }

    public static IServiceCollection AddQuery<TQuery, TResponse, THandler>(this IServiceCollection services)
        where TQuery : IQuery<Result<TResponse>>
        where THandler : class, IQueryHandler<TQuery, Result<TResponse>>
    {
        services.AddScoped<THandler>();
        return services.AddScoped<IQueryHandler<TQuery, Result<TResponse>>,
            ValidatedQueryHandler<TQuery, TResponse, THandler>>();
    }
}
