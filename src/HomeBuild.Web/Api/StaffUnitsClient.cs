using System.Net;
using System.Net.Http.Json;

namespace HomeBuild.Web.Api;

/// <summary>C5 Lab 5: admin edits to a unit, through the API's v2 (the signed-in user's token is attached).</summary>
public interface IStaffUnitsClient
{
    /// <summary>Null when saved; otherwise the API's problem.</summary>
    Task<ApiProblem?> UpdateAsync(Guid unitId, decimal price, string description, CancellationToken cancellationToken);
}

internal sealed class StaffUnitsClient(HomeBuild.Web.Auth.UserApi api) : IStaffUnitsClient
{
    public async Task<ApiProblem?> UpdateAsync(Guid unitId, decimal price, string description, CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        using var response = await http.PutAsJsonAsync($"v2/units/{unitId}", new { price, description }, cancellationToken);
        return response.StatusCode == HttpStatusCode.NoContent ? null : await ProblemReader.ReadAsync(response, cancellationToken);
    }
}
