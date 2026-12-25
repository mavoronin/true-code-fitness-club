using Application;
using Application.Schedule.GetSchedule;
using Application.Shared;
using Common.Messaging;
using DataAccessLayer.UnitOfWork;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace WebApi.Tests;

[TestClass]
public class HandlerTests
{
    private static ServiceProvider CreateProvider(IUnitOfWork unit) =>
        new ServiceCollection().AddApplication().AddSingleton(unit).BuildServiceProvider();

    [TestMethod]
    public async Task InvalidScheduleReportsBothFieldsBeforeReadingClasses()
    {
        var unit = new Mock<IUnitOfWork>(MockBehavior.Strict);
        using var provider = CreateProvider(unit.Object);
        using var scope = provider.CreateScope();
        var handler = scope.ServiceProvider
            .GetRequiredService<IQueryHandler<GetScheduleQuery, Result<SchedulePage>>>();
        var from = DateTime.UtcNow;
        var query = new GetScheduleQuery(1, from, from, null, 0, null);

        var result = await handler.HandleAsync(query, default);

        var invalid = result.ShouldBeOfType<Result<SchedulePage>.Invalid>();
        invalid.Errors.Keys.Order().ShouldBe(["Limit", "To"]);
        unit.Invocations.ShouldBeEmpty();
    }
}
