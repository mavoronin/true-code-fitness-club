using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace WebApi.Requests;

// решение: типы параметров задают формат в OpenAPI. При разборе применяем одинаковые правила UTC во всех часовых поясах.
public sealed class QueryDateBinder : IModelBinder
{
    public Task BindModelAsync(ModelBindingContext bindingContext)
    {
        var name = bindingContext.ModelName;
        var value = bindingContext.ValueProvider.GetValue(name);
        if (value == ValueProviderResult.None)
        {
            return Task.CompletedTask;
        }

        bindingContext.ModelState.SetModelValue(name, value);
        if (bindingContext.ModelType == typeof(DateTime) && QueryDates.TryParseMoment(value.FirstValue, out var time))
        {
            bindingContext.Result = ModelBindingResult.Success(time);
        }
        else if (bindingContext.ModelType == typeof(DateOnly) && QueryDates.TryParseDate(value.FirstValue, out var date))
        {
            bindingContext.Result = ModelBindingResult.Success(date);
        }
        else
        {
            bindingContext.ModelState.AddModelError(name, "Invalid date or time");
        }

        return Task.CompletedTask;
    }
}
