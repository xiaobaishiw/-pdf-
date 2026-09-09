using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Tests;

namespace InkboardPdfStudio.Tests.Infrastructure;

public static class AsyncRelayCommandTests
{
    public static void Run()
    {
        Execute_ShouldIgnoreConcurrentInvocations();
        Execute_ShouldInvokeErrorHandlerWithoutEscaping();
    }

    private static void Execute_ShouldIgnoreConcurrentInvocations()
    {
        var started = new ManualResetEventSlim(false);
        var release = new ManualResetEventSlim(false);
        var executions = 0;
        var command = new AsyncRelayCommand(async () =>
        {
            Interlocked.Increment(ref executions);
            started.Set();
            await Task.Run(() => release.Wait(2000));
        });

        command.Execute(null);
        TestAssert.True(started.Wait(1000));
        command.Execute(null);
        release.Set();
        SpinWait.SpinUntil(() => !command.IsExecuting, 2000);

        TestAssert.Equal(1, executions);
    }

    private static void Execute_ShouldInvokeErrorHandlerWithoutEscaping()
    {
        var errorObserved = new ManualResetEventSlim(false);
        var command = new AsyncRelayCommand(
            () => Task.FromException(new InvalidOperationException("expected")),
            onError: _ =>
            {
                errorObserved.Set();
                throw new InvalidOperationException("handler failure");
            });

        command.Execute(null);

        TestAssert.True(errorObserved.Wait(1000));
        SpinWait.SpinUntil(() => !command.IsExecuting, 1000);
        TestAssert.True(!command.IsExecuting);
    }
}
