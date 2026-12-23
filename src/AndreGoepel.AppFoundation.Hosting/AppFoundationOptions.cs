using AndreGoepel.Marten.Identity.Blazor;
using JasperFx;
using JasperFx.Events.Daemon;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.AspNetCore.RateLimiting;
using Wolverine;

namespace AndreGoepel.AppFoundation.Hosting;

/// <summary>
/// Consumer-facing knobs for the AppFoundation backend seam. Defaults match the
/// in-repo host; downstream apps override the connection name and Wolverine
/// service name as needed.
/// </summary>
public sealed class AppFoundationOptions
{
    /// <summary>
    /// Name of the connection string (in configuration) for the Marten/PostgreSQL store.
    /// </summary>
    public string DatabaseConnectionName { get; set; } = "appfoundation-database";

    /// <summary>
    /// Wolverine service name used for the durable inbox/outbox endpoints.
    /// </summary>
    public string WolverineServiceName { get; set; } = "AppFoundation";

    /// <summary>
    /// Directory scanned for Docker/Kubernetes secrets (key-per-file). Each file's
    /// name becomes a configuration key (with <c>__</c> as the section separator), so a
    /// secret named <c>ConnectionStrings__appfoundation-database</c> supplies the
    /// connection string. Loaded with <c>optional: true</c>, so it is a no-op when the
    /// directory is absent (e.g. local development). Set to <c>null</c> to disable.
    /// </summary>
    public string? SecretsDirectory { get; set; } = "/run/secrets";

    /// <summary>
    /// DataProtection application discriminator, isolating this app's protected
    /// payloads from other apps sharing infrastructure. Defaults to
    /// <see cref="WolverineServiceName"/> when <c>null</c>.
    /// </summary>
    public string? DataProtectionApplicationDiscriminator { get; set; }

    /// <summary>
    /// Optional extension point on the DataProtection builder, invoked after the
    /// foundation's defaults (Marten-persisted key ring, optional certificate
    /// encryption from configuration). Use it for host-specific key protection
    /// such as Azure Key Vault, or for certificate rotation via
    /// <c>UnprotectKeysWithAnyCertificate</c>.
    /// </summary>
    public Action<IDataProtectionBuilder>? ConfigureDataProtection { get; set; }

    /// <summary>
    /// Opt in to storing the DataProtection key ring <b>without</b> at-rest encryption
    /// outside Development. The key ring lives in the same database as the data it
    /// protects, so by default the foundation refuses to start in a non-Development
    /// environment unless key encryption is configured (a certificate via
    /// <c>DataProtection:CertificatePath</c>, or Key Vault/KMS via
    /// <see cref="ConfigureDataProtection"/>). Set this to <c>true</c> only when the
    /// database storage is encrypted at rest by other means (#54).
    /// </summary>
    public bool AllowUnprotectedKeyRing { get; set; }

    /// <summary>
    /// Optional extension point on the Wolverine options, invoked inside the
    /// foundation's single <c>UseWolverine</c> call after its own configuration.
    /// The host owns the one allowed <c>UseWolverine</c>, so consuming apps use
    /// this to contribute Wolverine setup — most commonly opting their handler
    /// assemblies into discovery, e.g.
    /// <c>options.ConfigureWolverine = w =&gt; w.Discovery.IncludeAssembly(typeof(SomeHandler).Assembly)</c>.
    /// </summary>
    public Action<WolverineOptions>? ConfigureWolverine { get; set; }

    /// <summary>
    /// How Marten manages the database schema. When <c>null</c> (the default) the
    /// foundation selects a safe mode by environment: <see cref="AutoCreate.All"/> in
    /// Development (fast inner loop; permits destructive rebuilds) and
    /// <see cref="AutoCreate.CreateOrUpdate"/> everywhere else (additive only — never
    /// drops or rewrites existing objects, so a code/database mismatch cannot destroy
    /// data at runtime).
    /// <para>
    /// Set explicitly to take control — most notably <see cref="AutoCreate.None"/> for a
    /// least-privilege deployment where the schema is provisioned out-of-band (a
    /// migration job / <c>db-apply</c>) and the application runs with a database role
    /// that has no DDL rights.
    /// </para>
    /// </summary>
    public AutoCreate? SchemaCreation { get; set; }

    /// <summary>
    /// Reverse-proxy networks (CIDR, e.g. <c>10.0.0.0/8</c>) whose
    /// <c>X-Forwarded-*</c> headers are trusted. Configure this (and/or
    /// <see cref="KnownProxies"/>) when the app runs behind a reverse proxy so the
    /// real client IP and scheme are honored only from that proxy — never from
    /// arbitrary clients. When both are empty the foundation trusts forwarded
    /// headers from any origin in Development (local convenience) but only from
    /// loopback otherwise, so a client cannot spoof <c>X-Forwarded-For</c>/
    /// <c>-Proto</c> in production (#51).
    /// <para>
    /// Values may also be supplied via configuration under
    /// <c>AppFoundation:KnownProxyNetworks</c> (env var
    /// <c>AppFoundation__KnownProxyNetworks</c>) as a delimited scalar such as
    /// <c>"172.28.0.0/16, 10.0.0.0/8"</c> or a configuration array — handy when the
    /// production proxy CIDR is only known at deploy time. Config values augment any
    /// set here in code.
    /// </para>
    /// </summary>
    public IList<string> KnownProxyNetworks { get; } = new List<string>();

    /// <summary>
    /// Individual reverse-proxy IP addresses whose <c>X-Forwarded-*</c> headers are
    /// trusted. See <see cref="KnownProxyNetworks"/> for the trust model. Also
    /// bindable from configuration under <c>AppFoundation:KnownProxies</c> (env var
    /// <c>AppFoundation__KnownProxies</c>).
    /// </summary>
    public IList<string> KnownProxies { get; } = new List<string>();

    /// <summary>
    /// Optional extension point on the <see cref="ForwardedHeadersOptions"/>, invoked
    /// after the foundation applies <see cref="KnownProxyNetworks"/>/
    /// <see cref="KnownProxies"/> and its environment defaults. Use it for full
    /// control — e.g. adjusting <c>ForwardLimit</c> or trusting all proxies when an
    /// upstream ingress is guaranteed to sanitize the headers.
    /// </summary>
    public Action<ForwardedHeadersOptions>? ConfigureForwardedHeaders { get; set; }

    /// <summary>
    /// Optional extension point on the identity UI options, forwarded to
    /// <c>AddMartenIdentityBlazor</c>. Consuming apps use it to configure the login
    /// features — most commonly toggling self-service registration, two-factor
    /// authentication, and passkeys, e.g.
    /// <c>options.ConfigureIdentity = i =&gt; { i.EnableUserRegistration = false; i.EnablePasskey = false; }</c>.
    /// A disabled feature is hidden in the management shell <b>and</b> made unreachable
    /// by direct URL via the identity feature gate wired in <c>UseAppFoundation</c>.
    /// </summary>
    public Action<MartenIdentityBlazorOptions>? ConfigureIdentity { get; set; }

    /// <summary>
    /// Optional extension point on the <see cref="HstsOptions"/>, invoked after the
    /// foundation applies its own defaults (<see cref="HstsOptions.MaxAge"/> of 365
    /// days, <see cref="HstsOptions.IncludeSubDomains"/> and
    /// <see cref="HstsOptions.Preload"/> both <c>true</c> — stronger than the ASP.NET
    /// Core framework default of a 30-day max age with neither flag set). Only applied
    /// outside Development, alongside the rest of <c>UseAppFoundation</c>'s HSTS setup
    /// (#124).
    /// </summary>
    public Action<HstsOptions>? ConfigureHsts { get; set; }

    /// <summary>
    /// Value of the <c>Referrer-Policy</c> header applied to every response outside
    /// Development. Set to <c>null</c> or empty to omit the header. Defaults to
    /// <c>strict-origin-when-cross-origin</c> (#124).
    /// </summary>
    public string? ReferrerPolicy { get; set; } = "strict-origin-when-cross-origin";

    /// <summary>
    /// Value of the <c>Permissions-Policy</c> header applied to every response outside
    /// Development. Set to <c>null</c> or empty to omit the header. Defaults to
    /// disabling camera, microphone, and geolocation access (#124).
    /// </summary>
    public string? PermissionsPolicy { get; set; } = "camera=(), microphone=(), geolocation=()";

    /// <summary>
    /// Roles seeded at first-run setup (<c>/Setup</c>), alongside the root administrator
    /// account. Empty by default — the foundation no longer imposes an app-specific role
    /// ladder; each consuming app declares the roles it needs, e.g.
    /// <c>options.DefaultRoles.Add(new(Roles.Member)); options.DefaultRoles.Add(new(Roles.User));</c>
    /// to restore the pre-#103 defaults. <c>Administrator</c> is never listed here — it is
    /// always created with the root user by <c>UserStore.CreateAsync</c>, independent of
    /// this list.
    /// <para>
    /// Also bindable from configuration under <c>AppFoundation:DefaultRoles</c> (a
    /// configuration array of <c>{ "Name": ..., "Deletable": ... }</c> objects), merged
    /// with — and de-duplicated by name against — anything set here in code (#103).
    /// </para>
    /// </summary>
    public IList<DefaultRole> DefaultRoles { get; } = new List<DefaultRole>();

    /// <summary>
    /// Per-client-IP throttling for the identity <b>HTTP</b> endpoints (logout, passkey
    /// ceremonies, and the authenticated account-management form posts under <c>/Account</c>).
    /// Enabled by default; see <see cref="IdentityRateLimitOptions"/> for the knobs and their
    /// defaults. Also bindable from configuration under
    /// <c>AppFoundation:IdentityRateLimit</c>, which overrides what is set here in code.
    /// <para>
    /// This throttles the non-circuit HTTP surface only; the interactive login/2FA/recovery
    /// flows run over SignalR circuits and are rate-limited in the identity store layer.
    /// </para>
    /// </summary>
    public IdentityRateLimitOptions IdentityRateLimit { get; } = new();

    /// <summary>
    /// Optional extension point on the <see cref="RateLimiterOptions"/>, invoked after the
    /// foundation registers its identity HTTP limiter (the per-IP global limiter, the
    /// <c>429</c> rejection status, and the <c>Retry-After</c> header). Use it for full
    /// control — e.g. to register additional named policies for a host's own endpoints.
    /// Not invoked when <see cref="IdentityRateLimitOptions.Enabled"/> is <c>false</c>.
    /// </summary>
    public Action<RateLimiterOptions>? ConfigureRateLimiter { get; set; }

    /// <summary>
    /// Opt in to Marten's async daemon, which runs async projections and subscriptions
    /// in-process via a hosted service. Off by default so existing consumers see no
    /// behavior change. A host with async-only projections/subscriptions (or that wants
    /// Marten's built-in daemon instead of hand-rolling its own <c>IHostedService</c>
    /// around <c>IDocumentStore.BuildProjectionDaemonAsync</c>) sets this to
    /// <c>true</c>; see also <see cref="AsyncDaemonMode"/>.
    /// </summary>
    public bool EnableAsyncDaemon { get; set; }

    /// <summary>
    /// Daemon mode used when <see cref="EnableAsyncDaemon"/> is <c>true</c>, forwarded to
    /// Marten's <c>AddAsyncDaemon</c>. Defaults to <see cref="DaemonMode.Solo"/> — the
    /// right choice for a single running instance of the host; a host that runs multiple
    /// instances and wants leader election for the daemon should set this to
    /// <see cref="DaemonMode.HotCold"/> instead. Has no effect unless
    /// <see cref="EnableAsyncDaemon"/> is <c>true</c>.
    /// </summary>
    public DaemonMode AsyncDaemonMode { get; set; } = DaemonMode.Solo;
}
