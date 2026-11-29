using System.Runtime.InteropServices;
using Spectre.Console;

namespace Marmotte.Devops.Build;

/// <summary>
/// Turns the first Ctrl+C (<c>SIGINT</c>) or <c>SIGTERM</c> into a cancellation request, so the running commands
/// are stopped and the build reports the cancellation. A second signal is left to the default handling,
/// which terminates the process at once.
/// </summary>
internal sealed class InterruptCancellation : IDisposable
{
    private readonly CancellationTokenSource _source;
    private readonly List<PosixSignalRegistration> _registrations = [];
    private int _interrupted;

    /// <param name="cancellationToken">Another token that also cancels <see cref="Token"/>.</param>
    public InterruptCancellation(CancellationToken cancellationToken)
    {
        _source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        foreach (var signal in new[] { PosixSignal.SIGINT, PosixSignal.SIGTERM })
        {
            try
            {
                _registrations.Add(PosixSignalRegistration.Create(signal, Handle));
            }
            catch (PlatformNotSupportedException)
            {
                // The signal does not exist on this platform: nothing to listen to.
            }
        }
    }

    /// <summary>Canceled by the first signal, or by the token given to the constructor.</summary>
    public CancellationToken Token => _source.Token;

    /// <summary>Handles a signal. Internal so tests can simulate one.</summary>
    internal void Handle(PosixSignalContext context)
    {
        if (Interlocked.Exchange(ref _interrupted, 1) == 1)
            return;

        context.Cancel = true;
        AnsiConsole.MarkupLine("[yellow]Canceling the build... Press Ctrl+C again to stop immediately.[/]");
        _source.Cancel();
    }

    public void Dispose()
    {
        foreach (var registration in _registrations)
            registration.Dispose();

        _source.Dispose();
    }
}
