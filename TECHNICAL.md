# Technical Documentation — app-foundation

`app-foundation` is a set of reusable NuGet packages providing the backend wiring and a
Blazor management frontend for .NET 10 apps. Identity is delegated to the companion
[marten-identity](https://github.com/andregoepel/marten-identity) packages; a host app
(e.g. [andregoepel.dev](https://github.com/andregoepel/andregoepel-dev)) composes these
packages into a runnable application.

## Table of contents

1. [Solution structure](#1-solution-structure)
2. [Technology stack](#2-technology-stack)
3. [The hosting seam](#3-the-hosting-seam)
4. [Management frontend](#4-management-frontend)
5. [Mail service](#5-mail-service)
6. [Service defaults](#6-service-defaults)
7. [Configuration](#7-configuration)
8. [Identity (delegated)](#8-identity-delegated)
9. [Testing](#9-testing)
10. [Build, packaging & release](#10-build-packaging--release)

---

## 1. Solution structure

```
src/
  AndreGoepel.AppFoundation/             # Razor Class Library — management frontend
  AndreGoepel.AppFoundation.Hosting/     # umbrella backend seam (AddAppFoundation/UseAppFoundation)
  AndreGoepel.AppFoundation.MailService/ # Wolverine + MailKit email
  AndreGoepel.AppFoundation.ServiceDefaults/ # .NET Aspire service defaults
tests/
  AndreGoepel.AppFoundation.Tests/
  AndreGoepel.AppFoundation.MailService.Tests/
```

### Package dependencies

```
Hosting (umbrella)
  ├── AppFoundation          (management UI)
  ├── MailService
  ├── ServiceDefaults
  └── AndreGoepel.Marten.Identity.Blazor   (NuGet, separate repo)

AppFoundation
  ├── AndreGoepel.Marten.Identity.Blazor
  ├── Marten
  └── Radzen.Blazor

MailService
  ├── WolverineFx.Marten
  ├── MailKit
  └── Marten
```

A host references `AndreGoepel.AppFoundation.Hosting` (transitively pulls everything) and
usually `AndreGoepel.AppFoundation` directly because it renders the UI components.

---

## 2. Technology stack

| Concern | Technology |
|---|---|
| Runtime | .NET 10 |
| Web / UI | ASP.NET Core, Blazor (Interactive Server), Radzen Blazor |
| Data / events | Marten (PostgreSQL document + event store) |
| Messaging | Wolverine (Marten-backed durable outbox) |
| Scheduling | Quartz.NET (PostgreSQL-persisted job store) |
| Email | MailKit |
| Identity | ASP.NET Core Identity, event-sourced (marten-identity) |
| Observability | OpenTelemetry (traces, metrics, logs) |
| Orchestration | .NET Aspire (in the host) |
| Testing | xUnit v3, bUnit, NSubstitute |

---

## 3. The hosting seam

`AndreGoepel.AppFoundation.Hosting` reduces a host's `Program.cs` to two calls plus its own
UI mapping. `src/AndreGoepel.AppFoundation.Hosting/Initialization.cs`.

### `AddAppFoundation(this WebApplicationBuilder, Action<AppFoundationOptions>?)`

In order:

1. Build `AppFoundationOptions` from the optional `configure` delegate.
2. **Secrets** — `AddKeyPerFile(options.SecretsDirectory, optional: true)` (from 1.1.0; see §7).
3. `AddServiceDefaults()` (§6).
4. `AddMartenIdentity()` / `AddMartenIdentityBlazor()` / `AddMartenIdentityCleanup()` — the
   latter also calls `AddQuartz(...)` + `AddQuartzHostedService(...)` to schedule identity's
   deleted-user cleanup job (see "Scheduling" below).
5. Resolve the connection string (`options.DatabaseConnectionName`, throws if missing) and
   the resolved `AutoCreate` schema-creation mode (`options.SchemaCreation`, or
   `All`/`CreateOrUpdate` by environment — see §7).
6. A second `AddQuartz(...)` call layers a PostgreSQL persistent job store onto the same
   `QuartzOptions` (merges with step 4's registration) — see "Scheduling" below.
7. Register `IEmailSender<TUser>` → `IdentityEmailSender` (§5).
8. `AddMarten(...)` with `InitializeIdentity()` and `AutoCreateSchemaObjects` set to step 5's
   resolved mode, `IntegrateWithWolverine()`.
9. Memory cache, `IHttpContextAccessor`, Radzen `NotificationService`.
10. `UseWolverine(...)` — durability enrolled on all listeners, all sending endpoints, **and all local queues** (the first two exclude local queues, and the mail handler runs off one — §5), handler discovery of the MailService assembly, service name `options.WolverineServiceName`.
11. `AddEmailService()` (§5), DataProtection with a Marten-persisted key ring and optional
    certificate encryption at rest (§7), `AddRadzenComponents()`, `AddHeaderPropagation()`.

### `UseAppFoundation(this WebApplication)`

Idempotently provisions Quartz's `qrtz_*` schema (see "Scheduling" below), then the shared
request pipeline: `MapDefaultEndpoints()`, forwarded headers (`X-Forwarded-For`/`-Proto`,
known proxies/networks cleared), exception handler + HSTS (non-development), HTTPS redirection,
static files, header propagation, antiforgery, authentication, authorization, then
`UseMartenIdentityMiddleware()`.

### Scheduling (Quartz, from #129)

`AddQuartz` is called twice — once inside `AddMartenIdentityCleanup()` (registers identity's
`DeletedUserCleanup` job/trigger), once in `AddAppFoundation` itself (configures the store).
Multiple `AddQuartz` calls merge into one `QuartzOptions`, so this works without a special
extension point; a host app hangs its own jobs/triggers on the same scheduler by calling
`services.AddQuartz(...)` again in its own `Program.cs` — never a second
`AddQuartzHostedService`.

The store is `UsePersistentStore` against the same PostgreSQL database Marten uses:
`UsePostgres(connectionString)`, table prefix explicitly `"qrtz_"` (Postgres folds unquoted
identifiers to lowercase; Quartz's own default is `"QRTZ_"`), and
`UseSystemTextJsonSerializer()` — required, not just preferred: Quartz's default
(`BinaryObjectSerializer`) uses `BinaryFormatter`, unusable on .NET 8+.

`QuartzSchemaProvisioner` (`src/AndreGoepel.AppFoundation.Hosting/Quartz/`) idempotently runs
a vendored, `IF NOT EXISTS`-adapted copy of Quartz's official `tables_postgres.sql` via raw
Npgsql — mirroring Marten's own schema posture, it's skipped under
`AutoCreate.None`. Runs in `UseAppFoundation` (not `AddAppFoundation`), so `AddAppFoundation`
stays side-effect-free against the connection string, matching `AddMarten`, and so it runs
before Quartz's own hosted service starts and queries these tables.

### What the host keeps

The host owns rendering: `AddRazorComponents().AddInteractiveServerComponents()`,
`MapStaticAssets()`, `MapRazorComponents<App>().AddInteractiveServerRenderMode().AddAdditionalAssemblies(...)`,
and `MapAdditionalIdentityEndpoints()` — plus its own root `App.razor` and `Routes.razor`.

### `AppFoundationOptions`

| Option | Default | Purpose |
|---|---|---|
| `DatabaseConnectionName` | `appfoundation-database` | Connection-string name |
| `WolverineServiceName` | `AppFoundation` | Durable inbox/outbox service name |
| `SecretsDirectory` | `/run/secrets` | Key-per-file secrets directory (from 1.1.0) |
| `DataProtectionApplicationDiscriminator` | `null` (→ `WolverineServiceName`) | DataProtection app isolation (from 1.1.0) |
| `ConfigureDataProtection` | `null` | Extension point on `IDataProtectionBuilder`, e.g. Key Vault or certificate rotation (from 1.1.0) |
| `ConfigureWolverine` | `null` | Extension point on `WolverineOptions`, invoked inside the foundation's `UseWolverine`; opt handler assemblies into discovery, e.g. `w => w.Discovery.IncludeAssembly(typeof(SomeHandler).Assembly)` (from 1.1.2) |

`IdentityEmailSender` (internal) bridges ASP.NET Identity's `IEmailSender<TUser>` to a
Wolverine `MailMessage` published via `IMessageBus`, decoupling email from the request.

---

## 4. Management frontend

`AndreGoepel.AppFoundation` is a Razor Class Library providing the authenticated management
shell. The host's router uses it as the default layout and includes its assembly so its
routable pages are discovered.

| Component | Role |
|---|---|
| `Layout/MainLayout` | Radzen layout: header (profile menu + logout), sidebar (brand, `NavMenu`, copyright), body |
| `Layout/NavMenu` | Setup-gated menu: authenticated **Account** submenu; **Administrator** section with an injectable admin slot + Users / Roles / User Cleanup |
| `Layout/EmptyLayout` | Bare layout for setup/errors |
| `Pages/Home` | Dashboard landing (`/dashboard`) |
| `Pages/Setup` | First-run setup page |
| `Administration/Pages/EmailSettingsPage` | Admin-only email settings editor (`/Administration/EmailSettings`, from 1.1.0; §5) |
| `Pages/Error`, `Pages/NotFound`, `Shared/ErrorPage` | Generic error surfaces |

### Branding & extension — `AppFoundationLayoutOptions`

| Property | Purpose |
|---|---|
| `BrandName` | Sidebar brand text |
| `LogoPath` | Brand logo (default `favicon.png`) |
| `Copyright` | Sidebar footer (hidden when empty) |
| `Menu` | A Razor component **type** rendered via `DynamicComponent` between `Home` and `Account` for all users — how a host injects its own nav entries. The component is responsible for gating any role-specific entries (e.g. with `AuthorizeView`) |

The host configures these with `services.Configure<AppFoundationLayoutOptions>(...)`. The
account/administration *identity* pages come from `AndreGoepel.Marten.Identity.Blazor`.

---

## 5. Mail service

Email is decoupled from the web request via Wolverine, backed by a Marten-persisted durable
local queue:

```
IdentityEmailSender (Hosting)
  └── IMessageBus.SendAsync(MailMessage)          [Wolverine → durable local queue]
        └── SendEmailMessageHandler               [WolverineHandler]
              └── IEmailSender.SendAsync(...)
                    └── SmtpEmailSender            [MailKit] → SMTP
```

- `MailMessage(string Recipient, string Subject, string Body)` — the message contract.
- `MailConfiguration` (bound from the `EmailSender` config section, data-annotation
  validated): `SenderName`, `SenderEmail`, `Server`, `Port` (587), `UseSsl`, `Username`,
  `Password`, `Html` (true).
- `AddEmailService()` binds + validates the config and registers `SmtpEmailSender`,
  `IMailSettingsProvider` and `IEmailSettingsStore`.

`MailMessage` has only an in-process handler, so Wolverine routes it to a **local queue**.
Local queues default to `BufferedInMemory` and are deliberately *not* touched by
`UseDurableInboxOnAllListeners()` / `UseDurableOutboxOnAllSendingEndpoints()` — those target
external listeners and senders. `UseDurableLocalQueues()` (step 10 above) is therefore what
enrolls the mail queue into durability: the envelope is persisted to PostgreSQL before SMTP
delivery, which is what makes delivery at-least-once across a crash or restart.

Because a durable `MailMessage` body carries a short-lived token and the recipient's address, two
controls keep it from lingering in the store: `MailMessage` is marked `[DeliverWithin(1h)]` (an
envelope still undelivered after the window is dropped rather than persisted indefinitely), and
`SendEmailMessageHandler.Configure` retries a failed send a few times with a short cooldown and
then **discards** it rather than moving the token-bearing body to the dead-letter table — the
token expires and the user can re-request (#55).

### Database-backed settings (from 1.1.0)

Email settings live in Postgres (`EmailSettingsDocument`, single record) and are editable at
runtime via the admin-only **Email Settings** page (`/Administration/EmailSettings`,
`Administrator` role). Resolution is database-first, per send — saves take effect without a
restart:

- No database record → the `EmailSender` configuration section applies (bootstrap path,
  identical to pre-1.1.0 behaviour). The admin page pre-fills from it and flags the source.
- The SMTP password is stored DataProtection-protected
  (purpose `AndreGoepel.AppFoundation.MailService.EmailSettings`) and never rendered back to
  the UI: leaving the password field blank keeps the current one; the first save without input
  falls back to the configured password.
- `IEmailSettingsStore` (public) is the load/save seam for UIs; the page also offers a
  "send test email" action using the last saved settings.

---

## 6. Service defaults

`AndreGoepel.AppFoundation.ServiceDefaults` (`AddServiceDefaults` / `MapDefaultEndpoints`):

- **OpenTelemetry** — logging, metrics (ASP.NET Core, HTTP client, runtime), tracing; OTLP
  exporter enabled when `OTEL_EXPORTER_OTLP_ENDPOINT` is set.
- **Health checks** — `/health` (all) and `/alive` (liveness), mapped in Development only.
- **HTTP resilience** (standard handler) and **service discovery** on outbound `HttpClient`s.

### Decision: mirrored, not shared, with `marten-identity`'s sample (#159)

`marten-identity/samples/AndreGoepel.Marten.Identity.ServiceDefaults` is a byte-identical copy of
this project's `Extensions.cs`, not a package reference — deliberately, not out of neglect.

**Why not a shared package.** `AndreGoepel.AppFoundation.Hosting` depends on
`AndreGoepel.Marten.Identity.Blazor` (a real `PackageReference`, not just a layering
convention), and the marten-identity sample lives in the same solution/CI build as
`marten-identity`'s own `src/`. A sample project referencing `AndreGoepel.AppFoundation.ServiceDefaults`
would make marten-identity's build graph depend on an app-foundation release that itself depends
on a marten-identity release — a real cycle, not a style violation.

**Why not just accept the drift.** Both files are unmodified output of Microsoft's
`aspire-servicedefaults` template — there's no design authority here to diverge from, only a
copy-paste hazard. CI in both repos diffs the two files byte-for-byte and fails if they've
drifted (see `.github/workflows/ci.yml`, job `servicedefaults-drift`), so unnoticed divergence is
the one failure mode this setup can't produce.

**When to revisit** (any one of these flips the decision to a real shared package,
`AndreGoepel.Aspire.ServiceDefaults`, sitting below `marten-*` with zero AndreGoepel dependencies):

1. A *second* repo outside app-foundation needs its own ServiceDefaults copy.
2. The drift-gate fires a second time because someone edited only one side.
3. This project's ServiceDefaults grows actual custom logic (metrics, enrichers, checks) instead
   of staying template output — at that point there's real content worth sharing.
4. `AppFoundation.Hosting` stops depending on `AndreGoepel.Marten.Identity.Blazor`, which removes
   the cycle and lets the sample reference this package directly.

Full option analysis: `andregoepel/app-foundation#159` and `andregoepel/marten-identity#158`.

---

## 7. Configuration

| Source | Keys |
|---|---|
| Connection string | `ConnectionStrings:appfoundation-database` (name configurable) |
| Email | `EmailSender:*` → `MailConfiguration` |
| Options (code) | `AppFoundationOptions`, `AppFoundationLayoutOptions` |

### Docker secrets (from 1.1.0)

`AddAppFoundation` loads `SecretsDirectory` (default `/run/secrets`) as key-per-file
configuration (`optional: true`, so it's a no-op locally). A secret file named
`ConnectionStrings__appfoundation-database` (content = the connection string; `__` maps to
the `:` section separator) is read straight into configuration and never enters the process
environment.

```yaml
secrets:
  ConnectionStrings__appfoundation-database:
    file: ./secrets/connectionstring   # chmod 600; or external: true under Swarm
```

### Data protection keys (from 1.1.0)

The key ring is persisted in Postgres as Marten documents (`DataProtectionKeyDocument`,
table `mt_doc_dataprotectionkeydocument`), so keys — and with them login cookies and all
`IDataProtector`-encrypted payloads — survive container rebuilds and are shared across
instances.

When `DataProtection__CertificatePath` / `DataProtection__CertificatePassword` are configured
(e.g. as key-per-file secrets), key ring entries are additionally encrypted with the X.509
certificate before being written, so a database dump alone cannot decrypt protected payloads.
Keep the PFX (and its password) backed up separately from database backups — a lost
certificate makes the key ring, and everything encrypted with it, unrecoverable. Certificate
expiry only stops *new* keys from being encrypted; decryption keeps working.

The application discriminator defaults to `WolverineServiceName`
(`DataProtectionApplicationDiscriminator` overrides). For host-specific key protection
(Azure Key Vault, DPAPI) or certificate rotation (`UnprotectKeysWithAnyCertificate`), use
`AppFoundationOptions.ConfigureDataProtection`.

---

## 8. Identity (delegated)

Authentication and user/role storage are provided by
[AndreGoepel.Marten.Identity.Blazor](https://github.com/andregoepel/marten-identity) (and its
dependencies). `app-foundation` only *wires* it (`AddMartenIdentity*`,
`UseMartenIdentityMiddleware`, `MapAdditionalIdentityEndpoints`) and surfaces its account and
administration pages through the management shell.

For identity internals — the event-sourced `UserStore`/`RoleStore`, projections, the
cookie-login handoff middleware, passkeys/2FA/recovery codes — see the marten-identity repo.

---

## 9. Testing

| Project | Scope |
|---|---|
| `AppFoundation.Tests` | Host-wiring: `IdentityEmailSender` (Wolverine handoff) and the `AddAppFoundation` Docker-secrets seam |
| `AppFoundation.MailService.Tests` | `SmtpEmailSender`, `SendEmailMessageHandler`, `InitializerExtension` (DI + data-annotation validation) |

Tests use xUnit v3 with NSubstitute (and bUnit where components are involved). Every test
follows the `// Arrange` / `// Act` / `// Assert` convention.

---

## 10. Build, packaging & release

- **Central Package Management** (`Directory.Packages.props`) with committed
  `packages.lock.json`; CI restores in `--locked-mode`.
- **Supply chain:** a vulnerability gate (`dotnet list package --vulnerable`) fails the build
  on any advisory; GitHub Actions are pinned to commit SHAs; the single package source is
  `nuget.org` (`NuGet.config`).
- **Packaging:** all four libraries are packable (`PackageId`, description, tags, README packed
  into the `.nupkg`); `Hosting` records the other three as dependencies (umbrella).
- **Release:** push a `vX.Y.Z` tag → CI packs all four at that version and publishes to NuGet
  via OIDC **trusted publishing** (no stored API key). Versioning is lockstep.
