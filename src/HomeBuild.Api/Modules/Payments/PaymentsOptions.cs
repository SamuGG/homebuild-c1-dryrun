namespace HomeBuild.Api.Modules.Payments;

/// <summary>The <c>Payments</c> configuration section. Keys come from user-secrets locally.</summary>
internal sealed class PaymentsOptions
{
    public string? SecretKey { get; set; }

    public string? WebhookSecret { get; set; }

    public Uri? WebBaseUrl { get; set; }

    /// <summary>
    /// Where Stripe calls go; blank means Stripe itself. The race script's instances point it at a local address so
    /// a scenario never calls Stripe (stripe-mock would go here too).
    /// </summary>
    public Uri? ApiBase { get; set; }
}