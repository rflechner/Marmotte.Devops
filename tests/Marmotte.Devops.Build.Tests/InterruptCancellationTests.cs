using System.Runtime.InteropServices;
using Xunit;

namespace Marmotte.Devops.Build.Tests;

public class InterruptCancellationTests
{
    [Theory]
    [InlineData(PosixSignal.SIGINT)]
    [InlineData(PosixSignal.SIGTERM)]
    public void First_signal_cancels_and_keeps_the_process_alive(PosixSignal signal)
    {
        using var interrupt = new InterruptCancellation(CancellationToken.None);
        var context = new PosixSignalContext(signal);

        interrupt.Handle(context);

        Assert.True(context.Cancel);
        Assert.True(interrupt.Token.IsCancellationRequested);
    }

    [Fact]
    public void Second_signal_is_left_to_the_default_handling()
    {
        using var interrupt = new InterruptCancellation(CancellationToken.None);
        interrupt.Handle(new PosixSignalContext(PosixSignal.SIGINT));
        var second = new PosixSignalContext(PosixSignal.SIGINT);

        interrupt.Handle(second);

        Assert.False(second.Cancel);
    }

    [Fact]
    public void Given_token_also_cancels()
    {
        using var source = new CancellationTokenSource();
        using var interrupt = new InterruptCancellation(source.Token);

        source.Cancel();

        Assert.True(interrupt.Token.IsCancellationRequested);
    }

    [Fact]
    public void First_signal_after_a_cancellation_by_the_given_token_still_keeps_the_process_alive()
    {
        using var source = new CancellationTokenSource();
        using var interrupt = new InterruptCancellation(source.Token);
        source.Cancel();
        var context = new PosixSignalContext(PosixSignal.SIGINT);

        interrupt.Handle(context);

        Assert.True(context.Cancel);
    }
}
