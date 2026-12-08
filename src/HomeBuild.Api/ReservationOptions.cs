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
    public static IServiceCollection AddReservationOptions(this IServiceCollection services)
    {
        // IOptions<T> is a singleton: read once at startup, validated by ValidateOnStart.
        services.AddOptions<ReservationOptions>()
            .BindConfiguration(ReservationOptions.Section)
            .ValidateOnStart();
        // Singleton: the generated validator is stateless.
        services.AddSingleton<IValidateOptions<ReservationOptions>, ValidateReservationOptions>();
        // Lab 4 step 4: the domain gets plain values, built once from the validated options.
        // Singleton: built once from the validated options, never changes while the app runs.
        services.AddSingleton(sp =>
        {
            var options = sp.GetRequiredService<IOptions<ReservationOptions>>().Value;
            return new HomeBuild.Domain.ReservationPolicy(new HomeBuild.Domain.Money(options.MinimumDeposit, options.Currency), options.HoldPeriod);
        });
        return services;
    }
}