using AndreGoepel.AppFoundation.Setup;

namespace AndreGoepel.AppFoundation.Tests.Setup;

public sealed class RootAdminSetupGateTests
{
    [Fact]
    public async Task TryCreateAsync_WhenAlreadyComplete_SkipsCreate()
    {
        // Arrange
        var createCount = 0;

        // Act
        var proceeded = await RootAdminSetupGate.TryCreateAsync(
            _ => Task.FromResult(true),
            _ =>
            {
                Interlocked.Increment(ref createCount);
                return Task.CompletedTask;
            },
            TestContext.Current.CancellationToken
        );

        // Assert
        Assert.False(proceeded);
        Assert.Equal(0, createCount);
    }

    [Fact]
    public async Task TryCreateAsync_WhenIncomplete_RunsCreateAndReturnsTrue()
    {
        // Arrange
        var createCount = 0;

        // Act
        var proceeded = await RootAdminSetupGate.TryCreateAsync(
            _ => Task.FromResult(false),
            _ =>
            {
                Interlocked.Increment(ref createCount);
                return Task.CompletedTask;
            },
            TestContext.Current.CancellationToken
        );

        // Assert
        Assert.True(proceeded);
        Assert.Equal(1, createCount);
    }

    [Fact]
    public async Task TryCreateAsync_ConcurrentCallers_RunCreateExactlyOnce()
    {
        // Arrange — the completion check reflects whether a create has already run, exactly as
        // SetupCompletion does once the first root admin is committed.
        var createCount = 0;
        var completed = false;
        var firstCreateEntered = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var releaseFirstCreate = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        Task<bool> IsComplete(CancellationToken _) => Task.FromResult(completed);

        async Task Create(CancellationToken _)
        {
            if (Interlocked.Increment(ref createCount) == 1)
            {
                // Hold the gate so the second caller is forced to wait on it.
                firstCreateEntered.SetResult();
                await releaseFirstCreate.Task;
            }

            completed = true;
        }

        // Act — the first caller enters and holds the gate; the second must queue behind it.
        var first = RootAdminSetupGate.TryCreateAsync(
            IsComplete,
            Create,
            TestContext.Current.CancellationToken
        );
        await firstCreateEntered.Task;
        var second = RootAdminSetupGate.TryCreateAsync(
            IsComplete,
            Create,
            TestContext.Current.CancellationToken
        );
        releaseFirstCreate.SetResult();
        var results = await Task.WhenAll(first, second);

        // Assert — the create ran once; the second caller observed completion and backed off.
        Assert.Equal(1, createCount);
        Assert.Contains(true, results);
        Assert.Contains(false, results);
    }
}
