using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace WebApi.Auth;

public static class JwtAuthenticationExtensions
{
    public static IServiceCollection AddJwtAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var jwtOptions = configuration.GetSection("Jwt").Get<JwtOptions>()!;

        services.AddSingleton(jwtOptions);
        services.AddSingleton<AccessTokenService>();

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.Events = new JwtBearerEvents { OnTokenValidated = ValidateUserId };
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = jwtOptions.Issuer,
                    ValidAudience = jwtOptions.Audience,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Key)),
                    ClockSkew = TimeSpan.Zero
                };
            });

        return services;
    }

    private static Task ValidateUserId(TokenValidatedContext context)
    {
        var ids = context.Principal!.FindAll(ClaimTypes.NameIdentifier).ToArray();
        if (ids.Length != 1 || !long.TryParse(ids[0].Value, NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out _))
        {
            context.Fail("Invalid user identifier");
        }

        return Task.CompletedTask;
    }
}
