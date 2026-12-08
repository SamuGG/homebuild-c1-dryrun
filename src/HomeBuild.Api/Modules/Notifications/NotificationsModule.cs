using System.Security.Claims;
using System.Text.Json;

using Amazon;
using Amazon.S3;
using Amazon.S3.Model;

using HomeBuild.Api.Modules.Sales;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;
using HomeBuild.Messaging;

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace HomeBuild.Api.Modules.Notifications;

/// <summary>
/// C9 Lab 6: notifications are written by the <c>homebuild-notifications</c> Lambda to S3, one object per message under
/// <c>notifications/{tenantId}/units/{unitId}/</c> (it replaced C7's in-process stub). The API only reads them for My Home.
/// C10 adds email from the same function.
/// </summary>
internal static class NotificationsModule
{
    public const string Name = "Notifications";

    public static IServiceCollection AddNotificationsModule(this IServiceCollection services)
    {
        services.AddSingleton<INotificationReader>(sp => string.IsNullOrEmpty(sp.GetRequiredService<IConfiguration>()["Storage:BucketName"])
            ? new NoNotifications()
            : ActivatorUtilities.CreateInstance<S3NotificationReader>(sp));
        return services;
    }

    public static IEndpointRouteBuilder MapNotificationsModule(this IEndpointRouteBuilder app)
    {
        app.MapGroup("").WithTags(Name)
            .MapGet("/me/notifications", GetMine)
            .WithName("GetMyNotifications")
            .WithSummary("The signed-in buyer's notifications for their units, newest first")
            .RequireAuthorization(Policies.CanReadOwnProgress)
            .MapToApiVersion(2);
        return app;
    }

    static async Task<Ok<List<BuyerNotification>>> GetMine(ClaimsPrincipal user, TenantContext tenant, IReservationQueries reservations,
        INotificationReader reader, CancellationToken cancellationToken)
    {
        if (ReservationOperations.BuyerOf(user) is not { } buyer || tenant.TenantId is not { } tenantId)
        {
            return TypedResults.Ok(new List<BuyerNotification>());
        }

        var all = new List<BuyerNotification>();
        // Only the buyer's own units' prefixes, in the tenant the token's membership chose: never a prefix from the request.
        foreach (var unit in await reservations.UnitsOfBuyerAsync(buyer, cancellationToken))
        {
            all.AddRange(await reader.ForUnitAsync(tenantId, unit, cancellationToken));
        }

        return TypedResults.Ok(all.OrderByDescending(n => n.At).Take(50).ToList());
    }
}

/// <summary>What a buyer sees: plain words, the unit and when. No internal fields.</summary>
public sealed record BuyerNotification(Guid UnitId, string Type, string Text, DateTimeOffset At);

internal interface INotificationReader
{
    Task<IReadOnlyList<BuyerNotification>> ForUnitAsync(Guid tenantId, UnitId unitId, CancellationToken cancellationToken);
}

/// <summary>No bucket configured (tests, CI): nothing to read.</summary>
internal sealed class NoNotifications : INotificationReader
{
    public Task<IReadOnlyList<BuyerNotification>> ForUnitAsync(Guid tenantId, UnitId unitId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<BuyerNotification>>([]);
}

/// <summary>Reads with the API's role (homebuild-api-messaging), which the notifications stack lets read <c>notifications/*</c>.</summary>
internal sealed class S3NotificationReader(IConfiguration configuration, IOptions<MessagingOptions> messaging) : INotificationReader, IDisposable
{
    private readonly AmazonS3Client s3 = new(MessagingCredentials.For(messaging.Value), RegionEndpoint.GetBySystemName(messaging.Value.Region));

    public async Task<IReadOnlyList<BuyerNotification>> ForUnitAsync(Guid tenantId, UnitId unitId, CancellationToken cancellationToken)
    {
        var bucket = configuration["Storage:BucketName"];
        var listed = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = $"notifications/{tenantId}/units/{unitId.Value}/", MaxKeys = 50 }, cancellationToken);
        var result = new List<BuyerNotification>();
        foreach (var item in listed.S3Objects ?? [])
        {
            using var response = await s3.GetObjectAsync(bucket, item.Key, cancellationToken);
            using var document = await JsonDocument.ParseAsync(response.ResponseStream, cancellationToken: cancellationToken);
            if (!BuyerWords.IsForBuyer(document.RootElement))
            {
                continue; // C10 Lab 5: the site manager's reminders are stored by unit too, but aren't the buyer's to read
            }

            result.Add(BuyerWords.For(unitId.Value, document.RootElement, item.LastModified ?? DateTime.UtcNow));
        }

        return result;
    }

    public void Dispose() => s3.Dispose();
}

internal static class BuyerWords
{
    // Buyer words, as on the buyer's progress view: no site detail.
    private static readonly Dictionary<string, string> Milestones = new(StringComparer.Ordinal)
    {
        ["Foundations"] = "Groundwork is done",
        ["Frame"] = "The frame is up",
        ["Roof"] = "The roof is on",
        ["FirstFix"] = "Wiring and plumbing are in",
        ["Plastering"] = "The walls are plastered",
        ["SecondFix"] = "The inside is finished",
        ["UtilitiesConnected"] = "Utilities are connected",
        ["PracticalCompletion"] = "Your home is ready to hand over",
    };

    public static bool IsForBuyer(JsonElement notification) => notification.GetProperty("type").GetString() != "SnagAcknowledgementOverdue";

    public static BuyerNotification For(Guid unitId, JsonElement notification, DateTime written)
    {
        var type = notification.GetProperty("type").GetString() ?? "";
        var e = notification.GetProperty("event");
        var text = type switch
        {
            "MilestoneCompleted" => Milestones.GetValueOrDefault(e.GetProperty("milestone").GetString() ?? "", "Building work has moved on"),
            "ContractIssued" => "Your contract is ready",
            "ReservationExpired" => "Your reservation has expired",
            // C10 Labs 1 and 2: the "case" the doc asks the notifications function to gain.
            "ExtrasUnlocked" => $"New extras are open for your home: {string.Join(", ", e.GetProperty("extras").EnumerateArray().Select(x => x.GetString()))}",
            "ExtrasPaid" => $"Thank you: your extras are paid ({string.Join(", ", e.GetProperty("extras").EnumerateArray().Select(x => x.GetString()))})",
            "SnagVisitTomorrow" => $"Reminder: we're visiting tomorrow ({e.GetProperty("visitOn").GetString()}) about your snag: {e.GetProperty("area").GetString()}",
            _ => "An update about your home",
        };
        return new BuyerNotification(unitId, type, text, new DateTimeOffset(written.ToUniversalTime()));
    }
}