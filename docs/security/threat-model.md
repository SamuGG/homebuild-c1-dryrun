# Threat model: the reservation flow (C4 Lab 6)

One row per STRIDE letter. "Proved by" names a C# test (`tests/HomeBuild.Api.Tests`) or a red-team request (`api-tests/red-team`, run in CI).

| STRIDE | Threat to the reservation flow | Mitigation | Proved by |
| --- | --- | --- | --- |
| Spoofing | A caller presents a token from another client, or an ID token | JWT bearer validates issuer, signature, lifetime; `OnTokenValidated` requires `token_use=access` and a `client_id` in the allow list | `Token_from_other_client_returns_401`, `Id_token_used_as_access_token_returns_401`, `Expired_token_returns_401`; red team `11 ID token used as an access token` |
| Tampering | A buyer edits a token's groups, or sends `status` in a body | The signature covers the whole payload, so an edited token fails validation; request records carry only `buyerId`, `deposit`, `currency`, so unknown members (`status`, `state`, `tenantId`, `id`, `expiresAt`) are ignored, and a buyer may not send `buyerId` | red team `12 Role escalation - token payload edited to add admin` (401), `06`/`07` mass assignment (still `Held`, own id and expiry), `08` (not in tenant B); `Role_by_action(buyer, reserve-for-buyer, 400)` |
| Repudiation | A buyer denies cancelling a reservation | **Accepted risk for C4**: C1's structured logs record reservations and rejections, but cancellations are not attributed to a `sub` and logs are not tamper-evident. Revisit with the audit trail (an append-only cancellation record with `sub`, time and trace ID) | — (reasoned acceptance) |
| Information disclosure | A buyer reads another buyer's or tenant's reservation | Resource-based `ReservationAccessHandler` after loading, 404 for non-owners; tenant from the membership claim, never the header; RLS in PostgreSQL as `homebuild_app` | `Buyer_cannot_read_other_buyers_reservation_returns_404`, `Tenant_A_buyer_token_cannot_reach_tenant_B_data`, `Header_tenant_is_ignored`; red team `02`–`05` (same tenant), `03` (other tenant), `09`/`10` (SQL injection in search is a parameter) |
| Denial of service | One client floods reservations or sends huge bodies | C2's fixed-window limiter on reservations (10 per minute per IP); **finding, fixed**: a 2 MB body was accepted (`201`), now Kestrel's `MaxRequestBodySize` is 64 KB (`413`). Per-IP limiting is weak behind a shared proxy (accepted until C12 puts a WAF in front) | `RateLimitTests` (C2); red team `14 Oversized body` (413) |
| Elevation of privilege | A buyer reaches an `admin` action | Named role policies (`CanManageCatalogue` etc.) on every write; roles only from the signed `cognito:groups` | `Role_by_action` (33 rows: every role × action); red team `13 Role escalation - a valid buyer token on an admin action` (403), `12` (401) |

## Findings from the red team

1. **Oversized body accepted** (Denial of service). `POST /v1/units/{id}/reservations` with a 2 MB JSON body returned `201 Created`. Fixed with a 64 KB request body limit; the request stays in the collection.
