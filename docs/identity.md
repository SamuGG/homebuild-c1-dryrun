# Identity (C4 Lab 2)

The `HomeBuild-Identity` stack (`infra/src/Infra/IdentityStack.cs`) is supplied; this is what each part is for.

| Part | What it is for |
| --- | --- |
| User pool `homebuild-dev` | The identity provider: signs people in by email and issues their ID, access and refresh tokens. Essentials tier, because managed login needs it. |
| Groups `admin`, `sales-agent`, `site-manager`, `buyer` | HomeBuild's four roles; a user's groups arrive in the access token as `cognito:groups`, which the API maps to roles. |
| App client `homebuild-dev-tools` | Bruno's client: public (no secret), authorisation code with PKCE, callbacks for Bruno's system-browser mode and its own window. |
| Domain `homebuild-<name>` | Hosts managed login and the OAuth endpoints (`/oauth2/authorize`, `/oauth2/token`). The prefix is unique across AWS. |
| Managed login branding | Managed login shows nothing for a client until it has a style; Cognito's default style is used. |

## Fixed when the pool is created

Changing any of these means a new pool, and a new pool loses every user (and their `sub`s):

- sign-in aliases (`SignInAliases`: email here) — `cdk diff` shows an **update**, not a replacement, so it won't warn you (Lab 2 Break);
- `SignInCaseSensitive`;
- required standard attributes, and custom attributes once added (they can be added, never removed or changed);
- the pool name (`UserPoolName`) is a replacement too.

## Production

The dev pool has `RemovalPolicy.DESTROY` and no deletion protection, so `cdk destroy` deletes it with every user. Production would use `RemovalPolicy.RETAIN` and `DeletionProtection = true`, so that neither a stack deletion nor a mistaken replacement can delete users who cannot be recreated (their `sub` is their identity in HomeBuild's data), and would back up users out of band.

## Users

`scripts/cognito-users.sh` creates one user per role in each of two tenants (`example.com` addresses) with generated passwords, written only to `~/homebuild-c4-users.local`. Never create users in the console.
