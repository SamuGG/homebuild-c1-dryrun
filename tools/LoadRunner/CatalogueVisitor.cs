using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;

namespace LoadRunner;

/// <summary>
/// Opens the web app's two catalogue pages as API calls, in the order the pages make them: the list reads the developments,
/// then their numbers of available homes; a development's page reads the development, then its
/// units. Pages alternate, and the development pages go round the builder's developments.
/// </summary>
internal sealed class CatalogueVisitor(HttpClient http, IReadOnlyList<Guid> developments, RunClock clock)
{
    public const string TenantHeader = "X-Tenant-Id";

    public ConcurrentBag<Sample> Samples { get; } = [];

    public static async Task<IReadOnlyList<Guid>> FindDevelopmentsAsync(HttpClient http, CancellationToken cancellationToken)
    {
        var bytes = await http.GetByteArrayAsync(new Uri("v1/developments?size=100", UriKind.Relative), cancellationToken);
        using var json = JsonDocument.Parse(bytes);
        return [.. json.RootElement.GetProperty("items").EnumerateArray().Select(d => d.GetProperty("id").GetGuid())];
    }

    public async Task OpenPageAsync(int number, TimeSpan planned)
    {
        if (number % 2 == 0)
        {
            var listed = await CallAsync(number, "list", "developments", "v1/developments?size=100", planned);
            await CallAsync(number, "list", "counts", "v1/developments/available-units", listed);
        }
        else
        {
            var id = developments[number / 2 % developments.Count];
            var found = await CallAsync(number, "development", "development", $"v1/developments/{id}", planned);
            await CallAsync(number, "development", "units", $"v1/developments/{id}/units", found);
        }
    }

    /// <summary>Makes one call, records it and returns when it was answered: the time the page's next call is planned for.</summary>
    private async Task<TimeSpan> CallAsync(int number, string page, string call, string path, TimeSpan planned)
    {
        var sent = clock.Elapsed;
        var status = 0;
        string? error;
        try
        {
            using var response = await http.GetAsync(new Uri(path, UriKind.Relative));
            var body = await response.Content.ReadAsByteArrayAsync();
            status = (int)response.StatusCode;
            error = response.IsSuccessStatusCode ? (HasContent(call, response.Content.Headers.ContentType, body) ? null : "empty") : "status";
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or SocketException)
        {
            error = e switch { HttpRequestException { HttpRequestError: var kind } => kind.ToString(), JsonException => "not JSON", SocketException => "socket", _ => "timeout" };
        }

        var answered = clock.Elapsed;
        Samples.Add(new Sample(number, page, call, planned, sent, answered, status, error));
        return answered;
    }

    /// <summary>Without the right tenant the API answers 200 with nothing in it, and quickly: that must not look like a good result.</summary>
    private static bool HasContent(string call, MediaTypeHeaderValue? type, byte[] body)
    {
        if (type?.MediaType != "application/json")
        {
            return false;
        }

        using var json = JsonDocument.Parse(body);
        return call switch
        {
            "units" or "counts" => json.RootElement.GetArrayLength() > 0,
            "developments" => json.RootElement.TryGetProperty("items", out var items) && items.GetArrayLength() > 0,
            _ => json.RootElement.TryGetProperty("id", out _),
        };
    }
}