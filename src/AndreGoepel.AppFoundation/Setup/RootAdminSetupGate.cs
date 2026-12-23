namespace AndreGoepel.AppFoundation.Setup;

/// <summary>
/// Serializes first-run root-administrator creation across every Blazor circuit in this
/// process and re-checks completion <em>inside</em> the lock, closing the check-then-create
/// race where two concurrent <c>/Setup</c> submissions could each mint a root administrator
/// (APF-6, #373).
/// </summary>
/// <remarks>
/// The guard is process-local; a cross-instance guarantee (multiple app replicas racing during
/// first boot) needs a database-level uniqueness constraint in the identity store, which is out
/// of scope here.
/// </remarks>
internal static class RootAdminSetupGate
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>
    /// Runs <paramref name="createRootAdmin"/> under a process-wide lock, but only while
    /// <paramref name="isAlreadyComplete"/> reports setup incomplete. Returns <c>false</c>
    /// without invoking the creation when another circuit has already created the root
    /// administrator — the caller must then treat setup as complete.
    /// </summary>
    public static async Task<bool> TryCreateAsync(
        Func<CancellationToken, Task<bool>> isAlreadyComplete,
        Func<CancellationToken, Task> createRootAdmin,
        CancellationToken cancellationToken = default
    )
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            if (await isAlreadyComplete(cancellationToken))
            {
                return false;
            }

            await createRootAdmin(cancellationToken);
            return true;
        }
        finally
        {
            Gate.Release();
        }
    }
}
