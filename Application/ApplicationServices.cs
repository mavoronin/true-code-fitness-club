using Application.Analytics.GetRoomLoad;
using Application.Enrollments;
using Application.Enrollments.CreateEnrollment;
using Application.Enrollments.GetEnrollment;
using Application.Schedule.GetSchedule;
using Application.Shared;
using Application.Shared.Idempotency;
using Application.Shared.Validation;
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
        services.AddCommand<CreateEnrollmentCommand, EnrollmentCreated, CreateEnrollmentHandler>();
        services.AddQuery<GetScheduleQuery, SchedulePage, GetScheduleHandler>();
        services.AddQuery<GetRoomLoadQuery, RoomLoadReport, GetRoomLoadHandler>();
        services.AddQuery<GetEnrollmentQuery, EnrollmentCard, GetEnrollmentHandler>();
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
