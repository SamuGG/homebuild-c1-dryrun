using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;

using HomeBuild.Api.Modules.Notifications;
using HomeBuild.Domain;
using HomeBuild.Api.Tenancy;

using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBuild.Api.Tests;

/// <summary>C9 Lab 6: My Home's notifications come only from the signed-in buyer's own units, in their own tenant.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class NotificationsEndpointTests(PostgresFixture postgres)
{
    private const string Plot2 = "0199a4f0-0000-7000-8001-000000000002";
    private const string Plot1 = "0199a4f0-0000-7000-8001-000000000001";

    private sealed class RecordingReader : INotificationReader
    {
        public ConcurrentQueue<(Guid Tenant, Guid Unit)> Reads { get; } = new();

        public Task<IReadOnlyList<BuyerNotification>> ForUnitAsync(Guid tenantId, UnitId unitId, CancellationToken cancellationToken)
        {
            Reads.Enqueue((tenantId, unitId.Value));
            return Task.FromResult<IReadOnlyList<BuyerNotification>>([new BuyerNotification(unitId.Value, "ContractIssued", "Your contract is ready", DateTimeOffset.UtcNow)]);
        }
    }

    [Test]
    public async Task Buyer_reads_only_own_units(CancellationToken cancellationToken)
    {
        var reader = new RecordingReader();
        await using var api = await postgres.NewApiAsync(b => b.ConfigureTestServices(s => s.AddSingleton<INotificationReader>(reader)));
        using var buyer = api.CreateClient();
        buyer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("buyer", TestTokens.BuyerA));
        using var other = api.CreateClient();
        other.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("buyer", TestTokens.OtherBuyer));
        using (var r = await buyer.PostAsJsonAsync($"/v1/units/{Plot2}/reservations", new { deposit = 1_000m, currency = "GBP" }, cancellationToken)) { }
        using (var r = await other.PostAsJsonAsync($"/v1/units/{Plot1}/reservations", new { deposit = 1_000m, currency = "GBP" }, cancellationToken)) { }

        var mine = await buyer.GetFromJsonAsync<List<BuyerNotification>>("/v2/me/notifications", cancellationToken);

        await Assert.That(reader.Reads.ToList()).IsEquivalentTo([(Tenants.Demo, Guid.Parse(Plot2))]);
        await Assert.That(mine!.Select(n => n.UnitId)).IsEquivalentTo([Guid.Parse(Plot2)]);
    }
}