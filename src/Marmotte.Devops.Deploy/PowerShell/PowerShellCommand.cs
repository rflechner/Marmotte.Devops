using System.Text.Json;

namespace Marmotte.Devops.Deploy;

/// <summary>A PowerShell command prepared by a generated wrapper. Execution is deferred until invoked.</summary>
public class PowerShellCommand
{
    // Both transports bind strings. A single JSON object preserves arrays, numbers and explicit false
    // switches without putting argument values in PowerShell source, the process arguments or the plan.
    private const string Script = """
        param($commandName, $argumentsJson, $propertyName, $projectionJson)
        $ErrorActionPreference = 'Stop'
        $parameters = ConvertFrom-Json -InputObject $argumentsJson
        $bound = @{}
        foreach ($p in $parameters.PSObject.Properties) { $bound[$p.Name] = $p.Value }
        if ($projectionJson) {
            $columns = ConvertFrom-Json -InputObject $projectionJson
            $rows = @(& $commandName @bound | ForEach-Object {
                $typeName = $_.GetType().FullName
                $names = $columns.$typeName
                if ($null -eq $names) { $names = $columns.'*' }
                if ($null -eq $names) { throw "Unexpected output type '$typeName' from $commandName." }
                if ($names.Count) {
                    $value = @{}
                    foreach ($name in $names) {
                        $field = $_.$name
                        if ($field -is [Enum]) { $field = $field.ToString() }
                        if ($field -is [datetime]) { $field = $field.ToString('o', [cultureinfo]::InvariantCulture) }
                        $value[$name] = $field
                    }
                } else {
                    $value = $_.PSObject.BaseObject
                    if ($value -is [datetime] -or $value -is [datetimeoffset]) {
                        $value = $value.ToString('o', [cultureinfo]::InvariantCulture)
                    } elseif ($value -is [timespan] -or $value -is [guid]) {
                        $value = $value.ToString()
                    }
                }
                @{ Type = $typeName; Value = $value }
            })
            ConvertTo-Json -InputObject $rows -Compress -Depth 4
        } elseif ($propertyName) {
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
        InvokeAsync(session, "", cancellationToken);

    private Task<string> InvokeAsync(IRemoteSession session, string projectionJson, CancellationToken cancellationToken) =>
        session.InvokePowerShell(Script, new Dictionary<string, string>
        {
            ["commandName"] = _name, ["argumentsJson"] = _argumentsJson, ["propertyName"] = _property,
            ["projectionJson"] = projectionJson
        }, cancellationToken);

    /// <summary>Reads PowerShell results as scalars, flat records or a union of those types.</summary>
    public PowerShellQuery<T> AsQuery<T>()
    {
        var projection = new PowerShellProjection<T>();
        return new(async (session, token) => projection.Read(await InvokeAsync(session, projection.Json, token)));
    }

    /// <summary>Creates a deployment step. Only the command name appears in the offline plan.</summary>
    public Remote<string> AsStep(string preview = "") => Remote.Step(_name, preview, Invoke);
}
