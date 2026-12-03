namespace Marmotte.Devops;

/// <summary>Reads environment variables used by build and deployment scripts.</summary>
public static class Env
{
    /// <summary>Reads a required variable from the current process environment.</summary>
    /// <param name="name">The exact name of the environment variable.</param>
    /// <returns>The exported value, without trimming or other changes.</returns>
    /// <exception cref="ArgumentException">The variable name is empty or whitespace.</exception>
    /// <exception cref="ArgumentNullException">The variable name is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The variable is absent, empty or whitespace. The error identifies the variable by name.
    /// </exception>
    public static string GetRequired(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var value = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"Set the required environment variable '{name}' to a non-blank value.");

        return value;
    }
}
