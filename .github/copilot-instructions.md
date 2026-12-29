# UdoWcl — Copilot Session Context

## Solution Overview
**UdoWcl** is the white-label product edition of the loyalty platform, at `C:\.NET\UdoWcl`. Public brand: **"udo"**.
It is a general Greek fiscal-receipt loyalty product: members scan the QR code on the receipt they already get, so **no POS integration is needed**. It is not tied to fuel; fuel codes/rules are the first use of what should become product codes/rules driven by receipt line items.

- It was split from `C:\.NET\UdoCl` at git tag `split-udowcl-2026.12.19` (UdoCl commit `5df22b7`).
- **UdoCl stays the first customer's dedicated solution and must not be changed from here.** All new customers and new product features go into UdoWcl.
- **No customer may be named in this solution** — not in code, resources, seed data, tests or docs. Use "udo" or neutral placeholders ("Demo", `example.gr`).
- The old solution at `C:\Udo` is used only as a reference — do not modify it.

## Two sources — porting rule
The user maintains two copies of the code: UdoCl (one customer) and UdoWcl (the product). They are not linked by git.
- When a fix in either solution is about **receipt parsing (EngineNo9/AADE/Epsilon/S1), security, auth/OTP, GDPR/consent, Greek legal or fiscal rules, the points ledger, or .NET/package updates**, tell the user that it should also go into the other solution, and offer to port it.
- Product features, branding and new customer work belong only in UdoWcl; do not port them to UdoCl unless asked.
- Keep namespaces and file layout aligned (`UdoCl.X` ↔ `UdoWcl.X`, `UdoCl.Antamivi` ↔ `UdoWcl.Site`) so fixes can be copied file-by-file.

## Branding — never hard-code a brand
- API: `Options/BrandOptions.cs`, bound from the `Brand` section (`Name`, `SupportEmail`, `WebsiteUrl`). Use it for any brand text in SMS, email or legal content.
- Site: `Services/SiteBrandOptions.cs` (`Name`, `Tagline`, `LogoUrl`, `IosStoreUrl`, `AndroidStoreUrl`); store badges render only when a URL is set (`Components/Layout/StoreBadges.razor`).
- Admin Web: logo `wwwroot/udo_logo.svg`; titles come from the `MainLayout` resx `AppTitle`.
- Mobile: `ApplicationTitle`/`ApplicationId` in the csproj, `AppName` in `AppResources`, icon `app_ico.png`, splash `udo_splash.png`. A per-customer app build changes only these, the images and `appsettings.json` `BaseUrl`.
- Customer-specific policies (welcome-bonus amounts, expiry periods, delivery promises, earning rates) must come from configuration (`RewardScheme`, `PointsRule`, `Brand`), never from fixed text.
- Placeholder domains/emails (`udo.gr`, `api.udo.gr`, `support@udo.gr`, `accounts@udo.gr`, `privacy@udo.gr`) and the app id `gr.udo.app` are not yet confirmed by the user.

## Documentation
- Product/marketing docs go in `docs/product/`, English first (Greek later). Call the product "the Platform" or "udo"; never name a customer.
- Every knowledge-base statement about what the Platform does must be verified against the code; mark anything unverified as such rather than guessing.

## Tech Stack
- **.NET 10 / Aspire 13.3.5** — `UdoWcl.AppHost` wires local PostgreSQL (`udowcldb`) and API
- **EF Core 10 + PostgreSQL (Npgsql)** — `UdoWcl.Models` project, `AppDbContext`
- **ASP.NET Core Identity + JWT** — operator/admin via `AppUser`; members via separate OTP flow
- **Blazor Web (Interactive Server)** — `UdoWcl.Web`, Fluent UI components
- **API** — `UdoWcl.ApiService`, REST controllers under `api/companies/{companyId}/...`
- **Mobile App** — localized XAML text in `UdoWcl.MobileApp` should use the custom `{loc:Translate Key}` markup extension (backed by `LocalizationResourceManager`) instead of `x:Static res:AppResources.*`, so language switches update the UI live without needing an app/page restart.

## Local Environment
- Windows, PowerShell 5.1. **Python 3.12.10** is installed and on PATH (`python`, or `py -3.12`) for helper scripts and data checks. No project depends on it: do not add Python to the build or the product.

## Projects
| Project | Purpose |
|---|---|
| `UdoWcl.AppHost` | Aspire host — wires DB connection string and API |
| `UdoWcl.ApiService` | REST API — controllers, services, DTOs, EngineNo9 receipt parser, Hangfire jobs |
| `UdoWcl.Web` | Blazor Server UI — dashboard, CRUD pages, JWT auth state |
| `UdoWcl.Models` | EF Core entities, `AppDbContext`, `QivosDbContext`, migrations |
| `UdoWcl.ServiceDefaults` | Shared Aspire service defaults (OpenTelemetry, health checks, resilience) |
| `UdoWcl.MobileApp` | .NET MAUI mobile client (member-facing) |
| `UdoWcl.Site` | Public member website (brand from the `Brand` config section) |
| `UdoWcl.Tests` | xUnit v3 test project — ~720 unit tests (see Testing Notes below) |

## Domain Model (key entities)
- `Company` — top-level tenant
- `Store` — belongs to company; has `TaxMachine`s (string PK = serial number); can belong to `StoreGroup`s
- `Member` — loyalty member, scoped to company, Greek mobile `69XXXXXXXX`, OTP login, `Version` (xmin) for optimistic concurrency
- `AppUser` — platform admin (`PlatformAdmin`) or operator (`Operator`), has optional `CompanyId`
- `Receipt` — string PK (transaction ID from QR), FK to `TaxMachine` via `TaxMachineSerial`
- `ReceiptLine`, `CompanyProduct` — what was bought on a receipt, and the company's list of product names (see Receipt Parsing)
- `PendingReceipt` — AADE receipts not yet forwarded
- `RewardScheme` — one active per company; configures earning rate, rounding mode, redemption thresholds, expiry policy, tier auto-upgrade
- `PointsRule`, `PointsRuleFuelCode`, `MemberTransaction`, `PointsExpiry` — points engine
- `RewardType`, `Redemption` — reward catalog and redemption/coupon lifecycle
- `MemberCategory` — loyalty tiers (lifetime or rolling-window qualification)
- `Campaign`, `CampaignAudience`, `CampaignResult`, `NotificationLog` — segmented SMS/email messaging; `CampaignResult` holds post-hoc holdout/lift measurement
- `Promotion` — in-app home-screen promo cards (not messaging; no points interaction)
- `SpecialOffer`, `SpecialOfferCoupon`, `SpecialOfferFuelCode`, `SpecialOfferStore` — coupon-based offer engine
- `ProductCategory` — fuel/product grouping referenced by `Receipt` and `PointsRule`
- `AuditLog` — append-only config change trail (see Audit Trail below)
- `MemberConsentEvent` — append-only marketing-consent trail (see Consent below)
- `BannedVat`, `CompanyFuelCode`, `GreekPostalCode`, `LegalDocument`, `FaqItem`, `IdempotencyKey`, `CouponOrderTracking` — supporting entities
- `Qivos*` entities (`QivosMember`, `QivosTransaction`, `QivosCoupon`, `QivosPointLog`) — legacy migration source data, read via separate `QivosDbContext`

## Receipt Parsing
- **`ReceiptFuelClassifier` (`ApiService/Services/`) is the single place that decides which receipt lines are fuel** and the litres/fuel code used for the `Receipt`, points and offers. Parsers only return `ScanResult.Lines`; `ScanResult.FuelCode`/`Litres` are raw values. With a fuel registry (`CompanyFuelCode`), only exact description matches count, so a fuel missing from the list gives 0 litres. Without a registry or lines (AADE), the parser values are kept.
- Two different fuels on one receipt: only ESKAP rejects (`MixedFuelCodes`); the other providers count the first fuel.
- Credit notes are refused (`ReceiptDocumentTypes`). S1 accepts only 1.x, 2.x, 11.1, 11.2, 11.3, 11.5; Epsilon/Parochos refuse only recognised credit notes and log a warning when the type is unreadable.
- `ReceiptProviders:EpsilonBranchVats` lists Epsilon issuers whose branches share one VAT (serial `EPSILON_{vat}_{NN}`). Changing it changes the serials its receipts resolve to, so update the tax machines at the same time.
- **`ReceiptLineCapture.ApplyAsync` is the only place that stores receipt lines.** `RewardScheme.LineCaptureMode` (`Off` by default, `WithoutDescriptions`, `Full`) decides what is kept; `Receipt.DocumentType` is always kept. Capture never changes points and never refuses a receipt. `Receipt.LineCount` is null when capture was off and 0 when the provider gave no lines (AADE).
- New product names are inserted with `ON CONFLICT DO NOTHING`, before the scan's transaction. Keep it there: a unique violation inside the transaction would refuse a valid receipt.
- `CompanyProduct.NameHash` comes from `ProductNameNormalizer`. Changing the normaliser changes every hash, so existing rows must be rehashed in the same release. A removed name leaves the row and hash with null names, so later scans don't add it back.
- `ReceiptLineRetentionJob` deletes lines older than `ReceiptLineRetentionMonths`, even when capture is off. Capture can't be turned on without a period. Do not turn it on for real members until the privacy policy covers it.
- Test fixtures must use made-up VATs, MARKs, names and receipt links, never real ones.
- Basket / product-category work follows `docs/Basket-Implementation-Plan.md`; keep its status table current.

## Points Engine — IMPORTANT
- **`PointsEngine.EarnAsync()`** (`UdoWcl.ApiService/Services/PointsEngine.cs`) is the single authoritative place for **rule-based** point calculation (priority-ordered `PointsRule` matching, fuel-code routing, `PerLitre`/`PerEuro`/bonus formulas, rounding mode from `RewardScheme.PointsRoundingMode`).
- **`PointsEngine.ApplyDeltaAsync()` is the single authoritative primitive for mutating a balance.** Every flow that awards or deducts points — earning, welcome bonus (`MemberService`), birthday bonus (`Jobs/BirthdayPointsJob`), manual adjustment, expiry (`Jobs/PointsExpiryJob`) — goes through it, so the balance change and its `MemberTransaction` ledger row can never drift apart. **Never** assign to `Member.TotalUsablePoints`/`LifeTimePoints` directly; the only legitimate direct writes are inside `ApplyDeltaAsync` itself and the initial `QivosMigrationService` import.
- This makes `MemberTransaction` a complete, replayable ledger — any historical balance can be reconstructed from it. Preserve that property: a new flow that mutates points without a ledger row silently breaks all historical and analytical reporting.
- `PointsEngine.RedeemAsync`/`TryRedeemAsync` use an explicit DB transaction + optimistic concurrency (`Member.Version`/xmin) + idempotency-key replay — this is the most robustly engineered flow in the codebase; follow this pattern (explicit transaction) when adding new money/points-affecting operations.
- `PointsEngine.EarnAsync` does **not** call `SaveChangesAsync` itself — callers (e.g. `ReceiptService`) are responsible for committing atomically alongside the triggering entity (e.g. the `Receipt`).
- **Expiry lots are FIFO.** Each `PointsExpiry` lot tracks `RemainingPoints`; every negative `ApplyDeltaAsync` (redemption, negative adjustment) consumes open lots soonest-expiring first, and `PointsExpiryJob` expires only `RemainingPoints`. A NULL `RemainingPoints` marks a legacy lot not yet rebuilt by `PointsExpiryBackfillService` (`POST api/migration/points-expiry-backfill?dryRun=true`) — such lots are neither consumed nor expired. Never deduct points outside `ApplyDeltaAsync`, or lots and balance drift apart.

## Consent — IMPORTANT
- **`ConsentService.ApplyAsync()` (`ApiService/Services/ConsentService.cs`) is the single authoritative primitive for mutating marketing consent**, exactly as `PointsEngine.ApplyDeltaAsync` is for points. It updates the `Member.ConsentSms`/`ConsentEmail`/`ConsentViber` flags, `ConsentDate` and the per-channel `SmsOptOutDate`/`EmailOptOutDate`/`ViberOptOutDate`, and appends one `MemberConsentEvent` per actual change. **Never** assign to those flags or timestamps directly.
- Like `EarnAsync`, it does **not** call `SaveChangesAsync` — the caller commits, so the flag change and its history row land in the same transaction.
- `Member.Consent*` booleans are only a **materialised view of the latest event per channel**. `MemberConsentEvent` is the authoritative history: every current consent state must be explainable by it.
- Call sites: `MemberService.RegisterAsync`/`UpdateAsync`/`RequestDeletionAsync`, `ProfileTokenService.CompleteAsync`, `QivosMigrationService`.
- **Consent fields on `UpdateMemberRequest` are `bool?` by design** — null means "leave unchanged". A non-nullable default of `false` silently revoked (and would now permanently record revoking) consent on every partial profile update.
- **Never stamp `PolicyVersion` on a decision the member did not make against this platform's policy.** `Migration` and `Backfill` events deliberately carry no policy slug/version; doing otherwise manufactures GDPR evidence.
- GDPR: `MemberService.HardDeleteAsync` deletes consent events (full erasure), while `DeletionPurgeJob` retains them and redacts only `IpAddress` (the anonymised member keeps proof that consent was withdrawn).

## Auth
- **JWT** — all API calls require Bearer token
- **PlatformAdmin** — sees all companies; no `CompanyId` claim
- **Operator** — scoped to one company; `companyId` in JWT claim
- **Member** — OTP-based, separate token, not `AppUser`
- **Company isolation has two layers; every endpoint needs both.**
  1. `CompanyAccessFilter` (`ApiService/Infrastructure/`, global) returns 403 when the token's company isn't the `{companyId}` in the route. New controllers are covered automatically, so always name the route value and the parameter `companyId`. Only `[AllowAnonymous]` endpoints are skipped.
  2. The filter can't see record IDs. Every query must also match the company (`x.Id == id && x.CompanyId == companyId`, never `FindAsync(id)` alone), and every ID in a request body (store, tier, scheme, product category) must be checked against the company → `...NotInCompany`. Another company's record answers exactly like a missing one (404).
- Idempotency keys are unique across companies: check `IdempotencyKey.BelongsTo(companyId, memberId)` before replaying a stored response.
- Members may only read their own record (`ForbidIfNotOwnMember`), including lookups by mobile or card number.
- `CompanyIsolationTests` enforces these rules; add a case there for each new entity.
- `JwtAuthStateProvider` in Blazor reads token from `localStorage` via `udowclAuth.getToken()`
- Pages must call `await AuthProvider.GetTokenAsync()` then `ApiClient.SetToken(token)` in `OnAfterRenderAsync`
- **OTP Verification** — enforce mobile/member OTP verification server-side (atomic check-and-consume) at the point of consequential actions (login, registration). Never trust a client-side 'verify then separately call' flow, as the second call can silently skip validation.

## Blazor Patterns
- Layout: `DashboardLayout.razor` — guards auth, wraps `<FluentDialogProvider />`, `<FluentToastProvider />`
- Nav: `NavMenu.razor` — `<AuthorizeView Roles="PlatformAdmin">` / `Operator` sections
- API client: `UdoWclApiClient` (typed `HttpClient`) — token must be set per-page before calls
- `AddCascadingAuthenticationState()` registered in `Program.cs`

## Completed Features
- [x] EF Core schema + 30+ migrations (see `UdoWcl.Models/Migrations`) — includes reward scheme, tiering, promotions, refresh tokens, legal docs, FAQ, store groups
- [x] JWT auth — operator login, member OTP login (atomic check-and-consume), role seeding, default PlatformAdmin seed, refresh tokens
- [x] API — Companies, Stores, TaxMachines, Members, Receipts, Auth, Operators, Cashiers, PointsRules, RewardScheme, RewardTypes, Redemptions, Campaigns, Promotions, MemberCategories, BannedVats, FuelCodes, PostalCodes, Faq, Legal, Profile, Qivos migration endpoints
- [x] EngineNo9 receipt parser — AADE, Epsilon, S1 providers; serial extracted from QR only
- [x] Points/Rewards engine — rule-based earning, tiering, redemption with idempotency + optimistic concurrency, points expiry
- [x] Background jobs (Hangfire) — birthday points, points expiry, deletion purge (GDPR), AADE retry, campaign dispatch/attribution, SMS delivery reports, special-offer coupon expiry
- [x] Campaigns — segmented SMS/email messaging with audience filters (spend, tier, activity, RFM-style), control holdouts and post-hoc lift measurement (`CampaignResult`)
- [x] Special offers — coupon issuing/expiry engine
- [x] Special-offer monitoring — `SpecialOfferReportService` (read-only) + `SpecialOffers.razor` list (status, usage, take-up, stock) and `SpecialOfferDetail.razor` (`/companies/{id}/special-offers/{offerId}`: overview, stores, "who used it" with audited CSV export)
- [x] Config audit trail — `AuditSaveChangesInterceptor` over `RewardScheme`/`MemberCategory`/`PointsRule`
- [x] Qivos legacy migration — separate `QivosDbContext`, `QivosMigrationService`, dedicated `Controllers/Qivos/*`
- [x] Blazor — Login, Dashboard, Companies, Stores (drill-down `/companies/{id}/stores`), dialogs for editing companies/stores/tax machines
- [x] Blazor — TestScan page (`/test/scan`) — member lookup, quick register, submit QR URL
- [x] MAUI mobile app project scaffolded (`UdoWcl.MobileApp`)

## Testing Notes
- `UdoWcl.Tests` has ~720 unit tests covering `PointsEngine`, `AuthService`, `ReceiptService`, `MemberService`, `CampaignService`, `SpecialOfferEngine`, `IdempotencyService`, the campaign/deletion jobs, the audit interceptor, and MAUI-side auth helpers. `WebTests.cs` is an Aspire smoke test (slow — needs the AppHost).
- **Run tests with the Microsoft.Testing.Platform runner, not `dotnet test`** (VSTest is unsupported on .NET 10 here):
  - `cd UdoWcl.Tests; dotnet run -- -class "UdoWcl.Tests.PointsEngineTests"`
  - Whole unit suite without the slow Aspire test: `dotnet run -- -class- "UdoWcl.Tests.WebTests"`
- Tests build a real `AppDbContext` over `UseInMemoryDatabase` — see `PointsEngineTests.CreateContext()` for the standard pattern. Code that uses raw SQL or `ExecuteDelete`/`ExecuteUpdate` needs SQLite instead — see `ReceiptLineCaptureTests.CreateContext()`.
- Add a regression test alongside any change to points, redemption, or auth logic.

## Audit Trail
- `AuditSaveChangesInterceptor` (`ApiService/Infrastructure/`) writes `AuditLog` rows automatically on **update and delete** of loyalty-programme configuration only: `RewardScheme`, `MemberCategory`, `PointsRule`, `SpecialOffer`, `SpecialOfferPackage`. Station stock (`SpecialOfferStore`) is not audited. Widen by adding to its `AuditedEntities` allow-list.
- Deliberately **not** audited: high-volume transactional tables. `Receipt` rows are immutable facts, and points changes already carry `MemberTransaction.CreatedByUserId` — use that for "who credited these points", not `AuditLog`.
- Inserts are not audited (PK not yet generated at that point in the save pipeline; the new row carries its own values plus `CreatedAt`).
- **Blind spot:** `ExecuteUpdate`/`ExecuteDelete` bypass the change tracker and are invisible to the interceptor. GDPR purges (`DeletionPurgeJob`) and the fuel-code cleanup in `PointsRulesController` use those APIs — they need explicit audit writes if evidence is required.
- Audit rows are added inside the same `SaveChanges`, so they commit atomically with the change. Interceptor failures are logged and swallowed — auditing must never block a legitimate config edit.
- **Personal-data exports are audited explicitly.** `SpecialOfferReportService.ExportCouponsAsync` writes an `AuditLog` row (`Action = "Export"`, `EntityName = "SpecialOfferCoupon"`, filter + row count in `NewValues`) because the interceptor does not see inserts. Exports over 10,000 rows are refused, never truncated.
- **Removing a product name is audited explicitly** (`Action = "RemoveName"`, `EntityName = "CompanyProduct"`) with the id only. Do not add `CompanyProduct` to `AuditedEntities`: the audit row would keep the name being removed.


## Special-Offer Monitoring
- **All special-offer metrics are defined only in `SpecialOfferReportService`** (`ApiService/Services/`). Pages — and any future AI/MCP tool — display its figures; never recompute take-up, stock or status elsewhere. Endpoints: `GET special-offers/report`, `GET special-offers/{id}/report`, `GET special-offers/coupons/search`, `POST special-offers/coupons/export` (all `OperatorPolicy`, company-scoped).
- Report ranges are **Europe/Athens calendar dates** (`DateOnly`, inclusive, max 366 days, default last 30 days); daily buckets use `ReceiptTime.GetAthensDate`.
- *Issued*/outcome counts describe coupons **issued** in the range; *Used*/cash/unique members describe coupons **used** in the range — so Used can exceed Issued. Take-up = used ÷ (used + expired), excluding open, `SiblingUsed` and voided coupons; hidden below 10 outcomes. An `Issued` coupon past `ExpiresAt` or the offer's `ValidTo` is reported as expired (matches `SpecialOfferCouponExpiryJob`). Cash uses `CashPriceSnapshot`.
- Low stock = an active participating store with ≤ 5 left. Days of cover uses the last 14 days' pace and needs ≥ 5 uses.
- **Coupon expiry is snapshotted at issue:** `ExpiresAt = min(ValidTo, IssuedAt + CouponValidHours)` (`SpecialOfferEngine.CouponExpiry`). `CouponValidHours` is set on the package (copied to options like the rest of the shared rule) or on a standalone offer; changing it never alters issued coupons. Expired coupons free stock and the member's station cycle immediately — `SpecialOfferCouponExpiryJob` only relabels status.
- Operators see full member names and mobile numbers. Hard-deleting a member cascades away their coupons, so historical totals can decrease (accepted; footnoted in the UI).

## Campaign measurement
- **Legacy columns on `CampaignResult` keep the original formula** (`IncrementalRevenue`, `NetValue`, `IsSignificant`, conversion counts). The nightly job still writes them until the result is final. After `FinalizedAt`, later runs leave the whole row alone. For an offer or package campaign those revenue figures value a qualifying fuel receipt and set cost to 0 — they are not the offer result. An agent must use only the version-1 fields (`MeasurementVersion`, `EvidenceLabel`, `OutcomeKind`, the ranges, `NetValueEstimate`, `CampaignGroupMeasure`).
- **New figures are defined in `CampaignMeasurement` and `SpecialOfferReportService`.** Take-up and offer net cost (`product cost − cash collected`, null if any cost is missing) come from `SpecialOfferReportService`. Package purchases are counted once per cycle, never per coupon row. Take-up stays null below 10 settled outcomes. The rate range is 95% Newcombe–Wilson; the spend range is 95% Welch. Both ranges and `NetValueEstimate` are null when the label is `Insufficient` (either group under 30, or fewer than 20 outcomes).
- **The holdout measures the message, not the offer.** Members who were not contacted can still receive the coupon if they qualify. `MeasurementNote = MessageNotOffer` says so. Do not treat "saw the offer card" (`OfferCardViewers`) as a result.
- **Final results are never recalculated.** `FinalizedAt` is set only after the window has ended, a one-day grace has passed, and no audience coupon is still open. A null `ValidTo` is `OpenEnded` and never final. If the promoted window changes after a result is frozen, the API sets `WindowChangedAfterMeasurement` and the figures stay as measured. A new calculation version must not rewrite a final row.
- **History:** non-final results are copied nightly to `CampaignResultSnapshots` (one row per campaign per UTC day). Unambiguous coupon-to-campaign links live in `CampaignCouponLinks`. Coupon rows are never updated by measurement — they carry the cashier row version.
- Groups come from `CampaignAssignments`, falling back to `NotificationLog` for older campaigns. The job name and `RunAsync` entry point are unchanged. One campaign failing does not stop the others.
- **Both groups are measured the same way, from the send.** The evidence window starts at `max(WindowStart, SentAt)` (the legacy rule window starts at the rule's `ValidFrom`). A rule outcome is "earned through the rule in the window" for both groups — never last-touch `MemberTransaction.CampaignId`, which exists only for the treatment group.

## Key Business Rules
- Tax machine serial comes **only from parsed QR data** — never from the caller
- Receipt is only valid if the serial is registered to the company (`taxmachines` table)
- `TaxMachineSerial` on `Receipt` is `NOT NULL` and FK to `taxmachines.SerialNumber`
- Members can only scan receipts — operators/admins manage stores and tax machines

## Planned: AI / MCP Layer (post-release) — design for this now
After release an **MCP server / AI agent** will be added so retailers can ask questions in natural language
("why did loyalty costs increase 18% this month?", "which customers are becoming inactive?",
"how much will this promotion cost if 20% participate?") and create campaigns conversationally.
Nothing is built yet, but keep these constraints in mind when changing code:

- **Never break the ledger.** `MemberTransaction` must remain a complete, replayable record of every points
  mutation, with `ReceiptId`/`PointsRuleId`/`CampaignId` attribution intact. It is the sole basis for
  historical and causal analysis.
- **Never break the config trail.** `AuditLog` is what lets an agent distinguish "customers behaved differently"
  from "an operator changed the rules". Without it, an AI will confidently attribute a config change to
  customer behaviour. When adding a new config entity that affects programme economics, add it to
  `AuditedEntities`.
- **`CampaignResult` holdout measurement is the causal-inference backbone** — preserve `ControlCount`,
  `IsSignificant` and the attribution window semantics. For offer campaigns read the version-1 fields
  described under Campaign measurement, not the legacy revenue columns. Don't retune the frozen `RfmSegment` buckets in
  `CampaignService` after data collection starts; comparability over time matters more than perfect buckets.
- **`CampaignFilterDto` is the de facto tool schema** for agent-driven campaign creation. Keep filters typed,
  declarative and server-side-validated, and keep `PreviewAudienceAsync` side-effect free so an agent can
  show its work before sending. Prefer extending this DTO over adding free-form query paths.
- **Never expose raw SQL / text-to-SQL to an LLM.** Agent access must go through typed, permission-checked,
  company-scoped endpoints that respect the existing JWT `companyId` scoping.
- **Prefer pure, injectable calculation functions.** Point math coupled to a live `Receipt`/`Member` can't be
  used for what-if forecasting; when touching `EarnAsync`, move formula logic toward a side-effect-free core.
- **Metric definitions must be single-sourced.** If you add a derived figure (e.g. "loyalty cost"), define it
  in exactly one place — an agent that recomputes it inconsistently between answers destroys trust.
- **Known data gaps** an agent will eventually need (not blockers today): receipt lines exist only for
  non-AADE receipts scanned while capture was on and within the retention period, and have no category yet, so a missing
  line means "unknown", never "did not buy"; `Member.CategoryId` is
  current-state only, so tier-at-time-of-transaction must be reconstructed from the ledger.

## Configuration — per-server values come from environment variables
- The same published files must run on every customer's server, so `appsettings.json` holds only values that are identical everywhere. There is no `appsettings.Production.json`.
- Per-server values and secrets come from environment variables and are **required at startup with no fallbacks**: `RequiredConfiguration` (`UdoWcl.ServiceDefaults`) collects every missing/invalid value into one error. API checks live in `ApiService/Infrastructure/ApiStartupConfiguration.cs` (run before migration); Web and Site check in `Program.cs`.
- `ApiBaseUrl` is the single API address for all three apps (API uses it for unsubscribe links). `WebBaseUrl` is the admin app (`/join` links). `BackgroundJobs:Enabled` must be explicit `true`/`false`; `false` skips only the Hangfire server and recurring jobs — storage stays registered because `CampaignService` enqueues sends.
- Site `Analytics:GaId` is optional (empty = no GA, no cookie banner); `Notifications:ContactTo` is in `appsettings.json`.
- Locally, `UdoWcl.AppHost` passes `ApiBaseUrl`/`WebBaseUrl` pointing at the Aspire-run projects. Never hard-code a server URL or add a default password.
- Local ports are UdoCl's + 100 (API 7463, Web 7149, Site 7369, AppHost 17168) so both solutions can run side by side. Local DB is `udowcldb`; `appsettings.Development.json` files are gitignored and must never contain the first customer's values.

## Servers / Hosting
- **UdoWcl has no servers yet.** The plan is one separate server (and database) per customer, all built from this one source; per-customer differences live only in environment variables, `Brand` config and images.
- **Never deploy UdoWcl to the first customer's servers** (its production, test and standby environments, including the `udocl-*` units on `dawn`). They run UdoCl and are documented only in UdoCl's instructions.
- When UdoWcl hosting is set up, document it here (server, units, ports, env files, deploy steps).

## Known Patterns / Gotchas
- `AddIdentity` overrides auth defaults — must set all 5 default schemes to `JwtBearerDefaults`
- `HttpClient` from `AddHttpClient<T>` is transient — each page gets its own instance, must call `SetToken` itself
- Blazor navigation must happen in `OnAfterRenderAsync`, not during render
- All `DateTime` values must be `DateTimeKind.Utc` for PostgreSQL `timestamptz`
- `FluentDialogProvider`, `FluentToastProvider`, `FluentTooltipProvider` must be in the layout

## File Locations (key files)

UdoWcl.ApiService/
  Controllers/  AuthController, CompaniesController, StoresController, MembersController,
				ReceiptsController, RedemptionsController, RewardSchemeController, RewardTypesController,
				PointsRulesController, MemberCategoriesController, CampaignsController, PromotionsController,
				SpecialOffersController, OperatorsController, CashiersController, BannedVatsController,
				FuelCodesController, PostalCodesController, FaqController, LegalController, ProfileController,
				PublicController, VersionController, MigrationController, ReceiptLinesController (lines, coverage, products),
				Qivos/QivosMembersController, Qivos/QivosStatsController
  Services/     CompanyService, StoreService, ReceiptService, AuthService, MemberService, PointsEngine,
				SpecialOfferEngine, SpecialOfferReportService, CampaignService, PromotionService, BannedVatService, ProfileTokenService,
				LegalDocumentService, FaqService, IdempotencyService, EasySmsService, SmtpEmailSender,
				ReceiptFuelClassifier, ReceiptLineCapture, ReceiptLineService, ProductNameNormalizer,

				Qivos/QivosService, Qivos/QivosMigrationService
  DTOs/         Dtos.cs (main), SpecialOfferReportDtos.cs, QivosDtos.cs (legacy migration), FaqDtos.cs
  EngineNo9/    QrSelector, ProviderAade, ProviderEpsilon, ProviderEskap, ProviderS1, ReceiptDocumentTypes, ScanResult
  Jobs/         BirthdayPointsJob, PointsExpiryJob, DeletionPurgeJob, AadeRetryJob, CampaignEmailJob,
				CampaignDispatchJob, CampaignAttributionJob, SmsDeliveryReportJob,
				SpecialOfferCouponExpiryJob, ReceiptLineRetentionJob, SmsHealthMonitorJob (Hangfire recurring jobs)
				SmsHealthMonitorJob emails `Alerts:Emails` (appsettings.json; blank in Development) when EasySMS is
				down, accepts but never delivers, or is below `Alerts:SmsLowBalance`; state in `SystemAlertState`
  Middleware/   GlobalExceptionHandler.cs — maps DbUpdateConcurrencyException→409, DbUpdateException→409, else→500, via ApiResponse<T>
  Infrastructure/ DbSeeder.cs, GreekPostalCodeSeeder.cs, HangfireAdminFilter.cs, AuditSaveChangesInterceptor.cs

UdoWcl.Models/
  Entities/     Company, Store, TaxMachine, Member, Receipt, ReceiptLine, CompanyProduct, PendingReceipt, AppUser, RewardScheme, RewardType,
				Redemption, PointsRule, PointsExpiry, MemberCategory, MemberTransaction, Campaign, CampaignAudience,
				Promotion, BannedVat, CompanyFuelCode, StoreGroup, FaqItem, LegalDocument, IdempotencyKey, AuditLog, ...
  Qivos/        QivosMember, QivosTransaction, QivosCoupon, QivosPointLog (legacy source-schema mirror)
  Data/         AppDbContext.cs (primary), QivosDbContext.cs (legacy read-only source)
  Migrations/

UdoWcl.Web/
  Auth/         JwtAuthStateProvider.cs
  Services/     UdoWclApiClient.cs, TokenRefresher.cs, AuthTokenRefreshHandler.cs, CompanyContext.cs
  Models/       StoreModels, CompanyModels, MemberModels, CampaignModels, RewardModels,
				SpecialOfferModels, FaqModels, UserModels, MigrationModels, ...
  Components/
	Layout/     DashboardLayout.razor, NavMenu.razor
	Pages/      Login, Home, Companies, Stores, Members, MemberDetail, Receipts, Redemptions,
				PointsRules, RewardScheme, RewardTypes, MemberCategories, Campaigns, CampaignResults,
				Promotions, SpecialOffers, SpecialOfferDetail, BannedVats, FuelCodes, Products, Faqs, LegalEditor, Users,
				Pos, PosStats, TestScan, Qivos* (migration pages)
	Dialogs/    EditCompanyDialog, EditStoreDialog, TaxMachinesDialog, EditPointsRuleDialog,
				EditMemberCategoryDialog, EditRewardTypeDialog, EditSpecialOfferDialog,
				CampaignDetailDialog, ManageGroupsDialog, ... (18 total)

UdoWcl.MobileApp/   .NET MAUI member-facing client
UdoWcl.Site/        Public member website (SiteBrandOptions, StoreBadges)
UdoWcl.Tests/       PointsEngineTests, AuthServiceTests, ReceiptServiceTests, MemberServiceTests,
				   CampaignServiceTests, CampaignAttributionJobTests, CampaignEmailJobTests,
				   DeletionPurgeJobTests, SpecialOfferEngineTests, SpecialOfferReportServiceTests, IdempotencyServiceTests,
				   AuditSaveChangesInterceptorTests, EasySmsServiceTests, Mobile* tests,
				   Fakes/ (FakeSmsSender, FakeTokenService, FakeMemberAuthApi),
				   WebTests.cs (Aspire smoke test)
