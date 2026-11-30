namespace HomeBuild.Api;

/// <summary>HomeBuild's four roles: Cognito groups, read from <c>cognito:groups</c>.</summary>
internal static class Roles
{
    public const string Admin = "admin";
    public const string SalesAgent = "sales-agent";
    public const string SiteManager = "site-manager";
    public const string Buyer = "buyer";
}

/// <summary>C4 Lab 4: named role policies.</summary>
internal static class Policies
{
    public const string CanManageCatalogue = nameof(CanManageCatalogue);
    public const string CanReserve = nameof(CanReserve);
    public const string CanReserveForOthers = nameof(CanReserveForOthers);
    public const string CanReadReservations = nameof(CanReadReservations);
    public const string CanReadDeposits = nameof(CanReadDeposits);
    public const string CanViewBoard = nameof(CanViewBoard);
    public const string CanReadOwnProgress = nameof(CanReadOwnProgress);
}
