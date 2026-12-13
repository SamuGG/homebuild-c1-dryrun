using Amazon.CDK;
using Amazon.CDK.AWS.Cognito;
using Amazon.CDK.AWS.SecretsManager;

using Constructs;

namespace Infra;

#pragma warning disable CA1711 // CDK names stacks "...Stack" by convention
public sealed class IdentityStack : Stack
#pragma warning restore CA1711
{
    /// <summary>C12 Lab 3: every CfnOutput value, for other stacks (Compute) to reference.</summary>
    public Dictionary<string, string> Outputs { get; } = [];

    /// <summary>C12 Lab 3: a deployed web app's client secret (dev's comes from user-secrets, so dev has none).</summary>
    public Secret? WebClientSecret { get; }

    public static readonly string[] Roles = ["admin", "sales-agent", "site-manager", "buyer"];

    public IdentityStack(Construct scope, string id, IStackProps props, string domainPrefix, HomeBuildEnvironment environment,
        string webUrl = "http://localhost:5266")
        : base(scope, id, props)
    {
        var pool = new UserPool(this, "UserPool", new UserPoolProps
        {
            UserPoolName = $"homebuild-{environment.Name}",
            FeaturePlan = FeaturePlan.ESSENTIALS, // managed login needs Essentials or Plus
            SignInAliases = new SignInAliases { Email = true },
            SignInCaseSensitive = false,
            SelfSignUpEnabled = false, // users come from scripts/cognito-users.sh
            Mfa = Mfa.OPTIONAL,
            MfaSecondFactor = new MfaSecondFactor { Otp = true, Sms = false },
            PasswordPolicy = new PasswordPolicy
            {
                MinLength = 14,
                RequireLowercase = true,
                RequireUppercase = true,
                RequireDigits = true,
                RequireSymbols = true,
                TempPasswordValidity = Duration.Days(3),
            },
            AccountRecovery = AccountRecovery.EMAIL_ONLY,
            RemovalPolicy = RemovalPolicy.DESTROY, // dev only: see docs/identity.md for production
            DeletionProtection = false,
        });

        Guardrails.Acknowledge(pool, "COG8", "Essentials, not Plus: threat protection costs more per active user than a demo "
            + "with test users needs.");
        Guardrails.Acknowledge(pool, "COG2", "MFA is optional by design: buyers sign in rarely; staff MFA is a C4 decision.");

        foreach (var role in Roles)
        {
            _ = new UserPoolGroup(this, "Group-" + role, new UserPoolGroupProps
            {
                UserPool = pool,
                GroupName = role,
                Description = "HomeBuild role " + role,
            });
        }

        var devTools = pool.AddClient("DevToolsClient", new UserPoolClientOptions
        {
            UserPoolClientName = environment.ResourceName("dev-tools"),
            GenerateSecret = false, // public client: Bruno cannot keep a secret, so it uses PKCE
            AuthFlows = new AuthFlow { UserSrp = true },
            OAuth = new OAuthSettings
            {
                Flows = new OAuthFlows { AuthorizationCodeGrant = true },
                Scopes = [OAuthScope.OPENID, OAuthScope.EMAIL, OAuthScope.PROFILE],
                CallbackUrls = ["https://oauth.usebruno.com/callback", "http://localhost:8080/callback"],
                LogoutUrls = ["http://localhost:8080/logout"],
            },
            SupportedIdentityProviders = [UserPoolClientIdentityProvider.COGNITO],
            AccessTokenValidity = Duration.Minutes(60),
            IdTokenValidity = Duration.Minutes(60),
            RefreshTokenValidity = Duration.Days(1),
            PreventUserExistenceErrors = true,
        });

        // C5 Lab 4: the web front end's BFF. A confidential client: the code exchange and the secret stay on the
        // web server; the browser only ever holds a session cookie.
        var web = pool.AddClient("WebClient", new UserPoolClientOptions
        {
            UserPoolClientName = environment.ResourceName("web"),
            GenerateSecret = true,
            AuthFlows = new AuthFlow(), // no direct password or SRP sign-in: managed login only
            OAuth = new OAuthSettings
            {
                Flows = new OAuthFlows { AuthorizationCodeGrant = true },
                Scopes = [OAuthScope.OPENID, OAuthScope.EMAIL, OAuthScope.PROFILE],
                CallbackUrls = [$"{webUrl}/signin-oidc"],
                LogoutUrls = [$"{webUrl}/"],
            },
            SupportedIdentityProviders = [UserPoolClientIdentityProvider.COGNITO],
            AccessTokenValidity = Duration.Minutes(60),
            IdTokenValidity = Duration.Minutes(60),
            RefreshTokenValidity = Duration.Days(1),
            EnableTokenRevocation = true,
            PreventUserExistenceErrors = true,
        });

        var domain = pool.AddDomain("Domain", new UserPoolDomainOptions
        {
            CognitoDomain = new CognitoDomainOptions { DomainPrefix = domainPrefix },
            ManagedLoginVersion = ManagedLoginVersion.NEWER_MANAGED_LOGIN,
        });

        // Managed login shows nothing for a client until it has a style; Cognito's default style is enough.
        _ = new CfnManagedLoginBranding(this, "DevToolsBranding", new CfnManagedLoginBrandingProps
        {
            UserPoolId = pool.UserPoolId,
            ClientId = devTools.UserPoolClientId,
            UseCognitoProvidedValues = true,
        });

        _ = new CfnManagedLoginBranding(this, "WebBranding", new CfnManagedLoginBrandingProps
        {
            UserPoolId = pool.UserPoolId,
            ClientId = web.UserPoolClientId,
            UseCognitoProvidedValues = true,
        });
        _ = new CfnOutput(this, "WebClientId", new CfnOutputProps { Value = web.UserPoolClientId });
        Outputs["WebClientId"] = web.UserPoolClientId;
        if (!environment.IsDev)
        {
            // The secret is read at deploy time by CDK's custom resource and never appears in the template.
            WebClientSecret = new Secret(this, "WebClientSecret", new SecretProps
            {
                SecretName = environment.ResourceName("web-client-secret"),
                SecretStringValue = web.UserPoolClientSecret,
                RemovalPolicy = RemovalPolicy.DESTROY,
            });
            Guardrails.Acknowledge(WebClientSecret, "SMG4", "Cognito owns this value: rotating it means a new app client, not a rotation Lambda.");
            // UserPoolClientSecret reads the secret through CDK's AwsCustomResource singleton Lambda, which CDK owns.
            var reader = Node.FindChild("AWS679f53fac002430cb0da5b7982bd2287");
            Guardrails.Acknowledge(reader, "IAM4[Policy::arn:<AWS::Partition>:iam::aws:policy/service-role/AWSLambdaBasicExecutionRole]",
                "CDK's AwsCustomResource Lambda (reads the client secret at deploy time) comes with this role.");
            Guardrails.Acknowledge(reader, "L1", "CDK pins the AwsCustomResource Lambda's runtime; it runs only during deploys.");
        }

        _ = new CfnOutput(this, "UserPoolId", new CfnOutputProps { Value = pool.UserPoolId });
        Outputs["UserPoolId"] = pool.UserPoolId;
        _ = new CfnOutput(this, "DevToolsClientId", new CfnOutputProps { Value = devTools.UserPoolClientId });
        Outputs["DevToolsClientId"] = devTools.UserPoolClientId;
        _ = new CfnOutput(this, "Issuer", new CfnOutputProps { Value = pool.UserPoolProviderUrl });
        Outputs["Issuer"] = pool.UserPoolProviderUrl;
        _ = new CfnOutput(this, "ManagedLoginDomain", new CfnOutputProps { Value = domain.BaseUrl() });
        Outputs["ManagedLoginDomain"] = domain.BaseUrl();
    }
}