using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Marmotte.Devops.Deploy;

/// <summary>Identifies the remote CLR type represented by a flat result record.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
public sealed class PowerShellTypeAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

internal sealed class PowerShellProjection<T>
{
    private sealed record Case(Type Type, ConstructorInfo? Constructor);
    private readonly Dictionary<string, Case> _cases = new();
    internal string Json { get; }

    internal PowerShellProjection()
    {
        var columns = new Dictionary<string, string[]>();
        if (typeof(IUnion).IsAssignableFrom(typeof(T)))
        {
            // C# emits a public single-argument constructor for each union case.
            foreach (var constructor in typeof(T).GetConstructors())
                Add(constructor.GetParameters().Single().ParameterType, constructor);
        }
        else Add(typeof(T), null);
        Json = JsonSerializer.Serialize(columns);

        void Add(Type type, ConstructorInfo? constructor)
        {
            var scalar = type.IsPrimitive || type == typeof(string) || type == typeof(decimal) ||
                type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(TimeSpan) || type == typeof(Guid);
            // A custom flat AsQuery<T> projection can read matching properties from any source type.
            var name = type.GetCustomAttribute<PowerShellTypeAttribute>()?.Name
                ?? (scalar || constructor is not null ? type.FullName! : "*");
            string[] properties = scalar ? [] : type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(p => p.GetIndexParameters().Length == 0).Select(p => p.Name).ToArray();
            if (!scalar && properties.Length == 0)
                throw new ArgumentException($"The result type {type.Name} must expose public properties.");
            _cases.Add(name, new(type, constructor));
            columns.Add(name, properties);
        }
    }

    internal T[] Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        var rows = document.RootElement;
        if (rows.ValueKind != JsonValueKind.Array) throw new JsonException("Expected a PowerShell result array.");
        var results = new T[rows.GetArrayLength()];
        var index = 0;
        foreach (var row in rows.EnumerateArray())
        {
            var name = row.GetProperty("Type").GetString() ?? throw new JsonException("Missing PowerShell output type.");
            if (!_cases.TryGetValue(name, out var output) && !_cases.TryGetValue("*", out output))
                throw new JsonException($"Unexpected PowerShell output type '{name}'.");
            var value = row.GetProperty("Value").Deserialize(output.Type) ?? throw new JsonException($"Expected a {name} value.");
            results[index++] = (T)(output.Constructor?.Invoke([value]) ?? value);
        }
        return results;
    }
}
