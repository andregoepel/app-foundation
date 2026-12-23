namespace AndreGoepel.AppFoundation.Hosting;

/// <summary>
/// Throttling knobs for the identity <b>HTTP</b> endpoints exposed by
/// <c>MapAdditionalIdentityEndpoints</c> (all under the <c>/Account</c> group — logout,
/// the passkey ceremony endpoints, and the authenticated account-management form posts).
/// The foundation registers a partitioned ASP.NET Core rate limiter keyed by client IP and
/// applies it to those endpoints in <c>UseAppFoundation</c>; an over-limit request is
/// rejected with <c>429 Too Many Requests</c> and a <c>Retry-After</c> header.
/// <para>
/// This covers the non-circuit HTTP surface only. The interactive login / two-factor /
/// recovery / reset / registration flows run over SignalR circuits and are throttled
/// separately in the identity store layer, not here.
/// </para>
/// <para>
/// Bindable from configuration under <c>AppFoundation:IdentityRateLimit</c> (e.g.
/// <c>AppFoundation__IdentityRateLimit__PermitLimit</c>); configuration values override what
/// is set in code, so limits can be tuned per environment without recompiling.
/// </para>
/// </summary>
public sealed class IdentityRateLimitOptions
{
    /// <summary>
    /// Whether the identity HTTP rate limiter is wired at all. <c>true</c> by default — this
    /// is a security default. Set to <c>false</c> only when an upstream gateway or ingress
    /// already enforces equivalent per-client throttling on these routes.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Maximum number of identity HTTP requests permitted per client IP within each
    /// <see cref="Window"/>. Defaults to <c>60</c> — generous enough for legitimate passkey
    /// ceremonies and account management (including shared-NAT clients), while blunting
    /// scripted floods. Must be greater than zero.
    /// </summary>
    public int PermitLimit { get; set; } = 60;

    /// <summary>
    /// Length of the fixed window over which <see cref="PermitLimit"/> is counted. Defaults
    /// to one minute. Must be greater than zero.
    /// </summary>
    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How many over-limit requests may wait for the next window instead of being rejected
    /// immediately. Defaults to <c>0</c> — auth-adjacent requests are rejected at once rather
    /// than queued, so a flood cannot tie up server resources waiting in line.
    /// </summary>
    public int QueueLimit { get; set; }
}
