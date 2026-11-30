using System.Net.Http.Json;

namespace HomeBuild.Web.Api;

/// <summary>C5 Lab 7: asks the API for a pre-signed POST and to confirm an upload. The web app itself has no AWS access.</summary>
public sealed class FloorPlanClient(HomeBuild.Web.Auth.UserApi api)
{
    public async Task<HttpResponseMessage> PresignAsync(Guid unitId, CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        return await http.PostAsync($"v2/units/{unitId}/floor-plan/upload", null, cancellationToken);
    }

    public async Task<HttpResponseMessage> ConfirmAsync(Guid unitId, string key, CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        return await http.PostAsJsonAsync($"v2/units/{unitId}/floor-plan/confirm", new { key }, cancellationToken);
    }
}
