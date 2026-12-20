using System.Text.Json;

namespace Marmotte.Devops.Deploy;

/// <summary>A PowerShell command prepared by a generated wrapper. Execution is deferred until invoked.</summary>
public sealed class PowerShellCommand
{
    // Both transports bind strings. A single JSON object preserves arrays, numbers and explicit false
    // switches without putting argument values in PowerShell source, the process arguments or the plan.
    private const string Script = """
        param($commandName, $argumentsJson, $propertyName)
        $ErrorActionPreference = 'Stop'
        $parameters = ConvertFrom-Json -InputObject $argumentsJson
        $bound = @{}
        foreach ($p in $parameters.PSObject.Properties) { $bound[$p.Name] = $p.Value }
        if ($propertyName) {
            & $commandName @bound | Select-Object -ExpandProperty $propertyName
        } else {
            & $commandName @bound | Out-String -Stream -Width 4096
        }
        """;

    private readonly string _name;
    private readonly string _argumentsJson;
    private readonly string _property;

    /// <summary>Creates a command with named arguments. Null values leave PowerShell defaults intact.</summary>
    public PowerShellCommand(string name, Dictionary<string, object?> parameters)
        : this(name, JsonSerializer.Serialize(parameters.Where(p => p.Value is not null).ToDictionary()), "") { }

    private PowerShellCommand(string name, string argumentsJson, string property)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _name = name;
        _argumentsJson = argumentsJson;
        _property = property;
    }

    /// <summary>Returns a command that selects a single result property on the target before returning text.</summary>
    public PowerShellCommand ExpandProperty(string property)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(property);
        return new(_name, _argumentsJson, property);
    }

    /// <summary>Runs this command through the supplied SSH or WinRM session.</summary>
    public Task<string> Invoke(IRemoteSession session, CancellationToken cancellationToken = default) =>
        session.InvokePowerShell(Script, new Dictionary<string, string>
        {
            ["commandName"] = _name, ["argumentsJson"] = _argumentsJson, ["propertyName"] = _property
        }, cancellationToken);

    /// <summary>Creates a deployment step. Only the command name appears in the offline plan.</summary>
    public Remote<string> AsStep(string preview = "") => Remote.Step(_name, preview, Invoke);
}
