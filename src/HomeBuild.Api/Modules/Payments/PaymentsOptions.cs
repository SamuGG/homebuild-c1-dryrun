namespace HomeBuild.Api.Modules.Payments;

/// <summary>C8: the <c>Payments</c> configuration section. Keys come from user-secrets locally (C4 Lab 7).</summary>
internal sealed class PaymentsOptions
{
    public string? SecretKey { get; set; }

    public string? WebhookSecret { get; set; }

    public Uri? WebBaseUrl { get; set; }
}
