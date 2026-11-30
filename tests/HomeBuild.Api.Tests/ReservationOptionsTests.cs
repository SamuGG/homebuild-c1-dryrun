using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace HomeBuild.Api.Tests;

public sealed class ReservationOptionsTests
{
    private static readonly Dictionary<string, string?> Valid = new()
    {
        ["Reservation:HoldPeriod"] = "7.00:00:00",
        ["Reservation:MinimumDeposit"] = "1000",
        ["Reservation:Currency"] = "GBP",
    };

    private static Dictionary<string, string?> With(params (string Key, string? Value)[] changes)
    {
        var settings = new Dictionary<string, string?>(Valid);
        foreach (var (key, value) in changes)
        {
            if (value is null)
            {
                settings.Remove(key);
            }
            else
            {
                settings[key] = value;
            }
        }

        return settings;
    }

    private static IHost BuildHost(Dictionary<string, string?> settings, bool validateOnStart = true)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(settings);
        if (validateOnStart)
        {
            builder.Services.AddReservationOptions();
        }
        else
        {
            builder.Services.AddOptions<ReservationOptions>().BindConfiguration(ReservationOptions.Section);
            builder.Services.AddSingleton<IValidateOptions<ReservationOptions>, ValidateReservationOptions>();
        }

        return builder.Build();
    }

    [Fact]
    public async Task Host_fails_to_start_when_hold_period_is_missing()
    {
        using var host = BuildHost(With(("Reservation:HoldPeriod", null)));

        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync(TestContext.Current.CancellationToken));
        Assert.Contains("HoldPeriod", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Host_fails_to_start_when_minimum_deposit_is_zero()
    {
        using var host = BuildHost(With(("Reservation:MinimumDeposit", "0")));

        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync(TestContext.Current.CancellationToken));
        Assert.Contains("MinimumDeposit", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Validation_error_names_every_invalid_setting()
    {
        using var host = BuildHost(With(("Reservation:HoldPeriod", "00:10:00"), ("Reservation:MinimumDeposit", "0"), ("Reservation:Currency", "gbp")));

        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync(TestContext.Current.CancellationToken));
        Assert.Contains("HoldPeriod", error.Message, StringComparison.Ordinal);
        Assert.Contains("MinimumDeposit", error.Message, StringComparison.Ordinal);
        Assert.Contains("Currency", error.Message, StringComparison.Ordinal);
    }

    // Break: without ValidateOnStart the host starts, and the bad setting fails only when something first reads it.
    [Fact]
    public async Task Without_ValidateOnStart_the_failure_moves_to_first_use()
    {
        using var host = BuildHost(With(("Reservation:MinimumDeposit", "0")), validateOnStart: false);

        await host.StartAsync(TestContext.Current.CancellationToken);

        var options = host.Services.GetRequiredService<IOptions<ReservationOptions>>();
        Assert.Throws<OptionsValidationException>(() => options.Value);
        await host.StopAsync(TestContext.Current.CancellationToken);
    }
}
