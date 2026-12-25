namespace WebApi.Waitlist;

public static class WaitlistExpirationExtensions
{
    public static IServiceCollection AddWaitlistExpiration(this IServiceCollection services)
    {
        services.AddOptionsWithValidateOnStart<WaitlistExpirationOptions, WaitlistExpirationOptionsValidator>()
            .BindConfiguration("WaitlistExpiration");
        services.AddHostedService<WaitlistExpirationService>();

        return services;
    }
}
