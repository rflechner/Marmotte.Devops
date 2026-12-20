using System.Text.Json;

namespace Marmotte.Devops.Deploy;

/// <summary>A PowerShell command prepared by a generated wrapper. Execution is deferred until invoked.</summary>
public class PowerShellCommand
{
    // Both transports bind strings. A single JSON object preserves arrays, numbers and explicit false
    // switches without putting argument values in PowerShell source, the process arguments or the plan.
    private const string Script = """
        param($commandName, $argumentsJson, $propertyName, $columns)
        $ErrorActionPreference = 'Stop'
        $parameters = ConvertFrom-Json -InputObject $argumentsJson
        $bound = @{}
        foreach ($p in $parameters.PSObject.Properties) { $bound[$p.Name] = $p.Value }
        if ($columns) {
            $names = $columns.Split(',')
            $rows = @(& $commandName @bound | ForEach-Object {
                $row = @{}
                foreach ($name in $names) {
                    $value = $_.$name
                    if ($value -is [Enum]) { $value = $value.ToString() }
                    $row[$name] = $value
                }
                $row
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

    private Task<string> InvokeAsync(IRemoteSession session, string columns, CancellationToken cancellationToken) =>
        session.InvokePowerShell(Script, new Dictionary<string, string>
        {
            ["commandName"] = _name, ["argumentsJson"] = _argumentsJson, ["propertyName"] = _property,
            ["columns"] = columns
        }, cancellationToken);

    /// <summary>Reads matching PowerShell properties into a flat C# result type when the query runs.</summary>
    public PowerShellQuery<T> AsQuery<T>() where T : class
    {
        var columns = string.Join(",", typeof(T).GetProperties(System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.Public).Where(p => p.GetIndexParameters().Length == 0).Select(p => p.Name));
        if (columns.Length == 0) throw new ArgumentException("The result type must expose public properties.");
        return new(async (session, token) =>
        {
            var json = await InvokeAsync(session, columns, token);
            return JsonSerializer.Deserialize<T[]>(json) ?? throw new JsonException("Expected a PowerShell result array.");
        });
    }

    /// <summary>Creates a deployment step. Only the command name appears in the offline plan.</summary>
    public Remote<string> AsStep(string preview = "") => Remote.Step(_name, preview, Invoke);
}
