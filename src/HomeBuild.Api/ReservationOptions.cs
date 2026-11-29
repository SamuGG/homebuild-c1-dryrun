using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace HomeBuild.Api;

public sealed class ReservationOptions
{
    public const string Section = "Reservation";

    [Range(typeof(TimeSpan), "01:00:00", "14.00:00:00")]
    public TimeSpan HoldPeriod { get; set; }

    [Range(typeof(decimal), "0.01", "1000000", ParseLimitsInInvariantCulture = true)]
    public decimal MinimumDeposit { get; set; }

    [Required, RegularExpression("^[A-Z]{3}$")]
    public string Currency { get; set; } = "";
}

[OptionsValidator]
public sealed partial class ValidateReservationOptions
    : IValidateOptions<ReservationOptions>;

public static class ReservationOptionsRegistration
{
    /// <summary>Binds and validates <see cref="ReservationOptions"/> at startup, and maps them to the domain's policy.</summary>
    public static IServiceCollection AddReservationOptions(this IServiceCollection services)
    {
        services.AddOptions<ReservationOptions>()
            .BindConfiguration(ReservationOptions.Section)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<ReservationOptions>, ValidateReservationOptions>();
        services.AddSingleton(sp =>
        {
            var options = sp.GetRequiredService<IOptions<ReservationOptions>>().Value;
            return new HomeBuild.Domain.ReservationPolicy(
                new HomeBuild.Domain.Money(options.MinimumDeposit, options.Currency), options.HoldPeriod);
        });
        return services;
    }
}
