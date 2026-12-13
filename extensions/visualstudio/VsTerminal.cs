using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.ServiceHub.Framework;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.ServiceBroker;

namespace Marmotte.VisualStudio;

// The terminal contract ships with Visual Studio and changed between 17.14 and 18.
// Resolve it from the running IDE, never redistribute a version-specific implementation.
internal sealed class VsTerminal : IDisposable
{
    private object service;
    private Type contract;
    private Guid id;
    private EventInfo closed;
    private Delegate handler;
    private volatile bool exited;

    private Type TerminalType(string name) =>
        contract.Assembly.GetType("Microsoft.VisualStudio.Terminal." + name, throwOnError: true);

    private async Task ConnectAsync()
    {
        if (service != null) return;
        var assembly = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
            "CommonExtensions", "Microsoft", "Terminal", "Microsoft.VisualStudio.Terminal.dll"));
        contract = assembly.GetType("Microsoft.VisualStudio.Terminal.ITerminalService", throwOnError: true);
        var marker = assembly.GetType("Microsoft.VisualStudio.Terminal.SVsTerminalService");
        object client;
        if (marker != null)
        {
            var factory = await AsyncServiceProvider.GlobalProvider.GetServiceAsync(marker)
                ?? throw new InvalidOperationException("Visual Studio terminal service unavailable.");
            client = TerminalType("IVsTerminalService").GetMethod("CreateTerminalService").Invoke(factory, null);
        }
        else
        {
            var container = await AsyncServiceProvider.GlobalProvider.GetServiceAsync(typeof(SVsBrokeredServiceContainer))
                as IBrokeredServiceContainer ?? throw new InvalidOperationException("Terminal service broker unavailable.");
            var descriptor = (ServiceRpcDescriptor)TerminalType("TerminalServiceDescriptors")
                .GetProperty("TerminalServiceDescriptor").GetValue(null);
            var connect = typeof(VsTerminal).GetMethod(nameof(GetProxyAsync), BindingFlags.Static | BindingFlags.NonPublic)
                .MakeGenericMethod(contract);
            client = await (Task<object>)connect.Invoke(null, new object[] { container.GetFullAccessServiceBroker(), descriptor });
        }
        Attach(client);
    }

    private void Attach(object client)
    {
        if (client == null) throw new InvalidOperationException("Visual Studio terminal service unavailable.");
        closed = contract.GetEvent("TerminalClosed");
        handler = GetType().GetMethod(nameof(OnTerminalClosed), BindingFlags.Instance | BindingFlags.NonPublic)
            .CreateDelegate(closed.EventHandlerType, this);
        closed.AddEventHandler(client, handler);
        service = client;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "ISB001",
        Justification = "The plan keeps the proxy for its lifetime and releases it in VsTerminal.Dispose.")]
    private static async Task<object> GetProxyAsync<T>(IServiceBroker broker, ServiceRpcDescriptor descriptor) where T : class =>
        await broker.GetProxyAsync<T>(descriptor, cancellationToken: CancellationToken.None);

    private void OnTerminalClosed(object sender, EventArgs args)
    {
        if ((Guid)args.GetType().GetProperty("TerminalGuid").GetValue(args) == id) exited = true;
    }

    private Task InvokeAsync(string method) =>
        (Task)contract.GetMethod(method).Invoke(service, new object[] { id, CancellationToken.None });

    internal Task ShowAsync() => id == Guid.Empty || exited
        ? Task.FromException(new InvalidOperationException("The terminal is not open."))
        : InvokeAsync("ShowAsync");

    private async Task<Guid> OpenAsync(BuildCommand command, string host)
    {
        var config = TerminalType("ProfileConfig");
        var profile = Activator.CreateInstance(config, command.Title, host, command.Encode(), false);
        var signature = new[] { TerminalType("ITerminalProfile") };
        var add = contract.GetMethod("AddCachedProfile", signature);
        var remove = contract.GetMethod("RemoveCachedProfile", signature);
        if (add == null || remove == null)
            throw new TerminalUnavailableException(new MissingMethodException("Terminal profiles unavailable."));

        // The IDE silently launches its default shell for an unregistered profile.
        add.Invoke(service, new[] { profile });
        try { return await CreateAsync(command, profile); }
        finally { remove.Invoke(service, new[] { profile }); }
    }

    private Task<Guid> CreateAsync(BuildCommand command, object profile)
    {
        var create = contract.GetMethod("CreateTerminalWindowAsync");
        if (create != null)
        {
            var type = TerminalType("TerminalWindowOptions");
            var options = Activator.CreateInstance(type);
            type.GetProperty("Name").SetValue(options, command.Title);
            type.GetProperty("Profile").SetValue(options, profile);
            type.GetProperty("WorkingDirectory").SetValue(options, command.Directory);
            return (Task<Guid>)create.Invoke(service, new[] { CancellationToken.None, options });
        }
        var legacy = contract.GetMethod("CreateTerminalAsync",
            new[] { typeof(CancellationToken), typeof(string), profile.GetType(), typeof(string) });
        return (Task<Guid>)legacy.Invoke(service, new[] { CancellationToken.None, command.Title, profile, command.Directory });
    }

    internal async Task<int> ExecuteAsync(BuildCommand command, CancellationToken stop)
    {
        var host = Path.Combine(Path.GetDirectoryName(typeof(VsTerminal).Assembly.Location), "Marmotte.Terminal.exe");
        // Only fall back before a launch attempt. A failed RPC could already have started the build.
        try
        {
            if (!File.Exists(host)) throw new FileNotFoundException("Missing terminal host.", host);
            await ConnectAsync();
        }
        catch (Exception ex) { throw new TerminalUnavailableException(ex); }

        if (id != Guid.Empty && !exited) await InvokeAsync("CloseAsync");
        stop.ThrowIfCancellationRequested();
        id = Guid.Empty;
        exited = false;
        id = await OpenAsync(command, host);
        if (id == Guid.Empty) throw new InvalidOperationException("Visual Studio did not create a terminal.");
        if (!exited) await InvokeAsync("ShowAsync");

        var startup = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            string status = null;
            try
            {
                if (File.Exists(command.StatusFile)) status = File.ReadAllText(command.StatusFile);
            }
            catch (IOException) { } // The terminal host may be updating the file.
            if (int.TryParse(status, out var code)) return code;
            if (exited) throw new OperationCanceledException("Terminal closed.");
            if (status == "running") startup.Stop();
            if (stop.IsCancellationRequested || (startup.IsRunning && startup.Elapsed.TotalSeconds > 30))
            {
                await InvokeAsync("CloseAsync");
                stop.ThrowIfCancellationRequested();
                throw new TimeoutException("The terminal host did not start.");
            }
            await Task.Delay(150);
        }
    }

    public void Dispose()
    {
        if (service == null) return;
        closed.RemoveEventHandler(service, handler);
        (service as IDisposable)?.Dispose();
        service = null;
    }
}
