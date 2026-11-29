namespace Marmotte.Devops.Deploy;

public class Class1
{
}

public interface IRemoteSession
{
    
}

public class Ssh
{
    public static async Task<IRemoteSession> OpenAsync(
        string? username,
        string host,
        int port = 22,
        string? identity = null,
        CancellationToken cancellationToken = default)
    {
        var session = new SshSession(new SshOptions(username, host, port, identity));
        await session.TestConnectionAsync(cancellationToken);

        return session;
    }
}

public record SshOptions(string? Username, string Host, int Port = 22, string? Identity = null)
{
    public string[] ToSshCommandArgs()
    {
        string[] options = ["-o", "BatchMode=yes", "-o", "ConnectTimeout=15"];
        if (Identity is not null)
            options = [.. options, "-i", Path.GetFullPath(Identity), "-o", "IdentitiesOnly=yes"];
        
        return [.. options, "-p", Port.ToString(), Host];
    }
    
    public string[] ToScpCommandArgs()
    {
        string[] options = ["-o", "BatchMode=yes", "-o", "ConnectTimeout=15"];

        if (Identity is not null)
            options = [.. options, "-i", Path.GetFullPath(Identity), "-o", "IdentitiesOnly=yes"];

        return [.. options, "-P", Port.ToString()];
    }
    
}

public class SshSession(SshOptions options) : IRemoteSession
{
    public async Task TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        Func<string, Shell.ExecuteInteractiveAction> onOutput = line =>
        {
            Console.WriteLine(line);
            return new Shell.DoNothingOnExecuteInteractiveOutput();
        };
        await Shell.ExecuteInteractiveAsync("ssh", options.ToSshCommandArgs(), onOutput, workingDirectory: null, cancellationToken);
    }

    public Task<Shell.ShellExecuteResult> ExecuteRemoteCommandAsync(string command, CancellationToken cancellationToken = default)
    {
        return Shell.ExecuteAsync("ssh", [..options.ToSshCommandArgs(), command], workingDirectory: null, cancellationToken);
    }
    
}