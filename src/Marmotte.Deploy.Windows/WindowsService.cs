using System.Management.Automation;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Marmotte.Deploy.Windows;

public sealed record ServicePackage(string Name, string Directory, string Executable, string Archive);

public static class WindowsService
{
    public static Remote<string> Install(ServicePackage package, Func<PSCredential> account,
        Func<IReadOnlyDictionary<string, string>> settings)
    {
        var (name, directory, executable, archive) = package;
        if (!Regex.IsMatch(name, @"\A[a-zA-Z0-9_.-]+\z") ||
            !Regex.IsMatch(executable, @"\A[a-zA-Z0-9_.-]+\.exe\z", RegexOptions.IgnoreCase) ||
            !Regex.IsMatch(directory, @"\A[A-Za-z]:\\(?:[a-zA-Z0-9_-][a-zA-Z0-9_. -]*\\)+[a-zA-Z0-9_-][a-zA-Z0-9_. -]*\z") ||
            directory.Split('\\').Any(part => part.EndsWith('.') || part.EndsWith(' ')))
            throw new ArgumentException("Use a service name, a simple .exe filename and a dedicated absolute Windows directory.");

        return new(context =>
        {
            if (context.Plan is { } plan)
            {
                plan.AddRange([
                    $"Upload {archive} and verify SHA-256",
                    $"Extract to staging, check {executable} and update appsettings.json",
                    $"If {name} exists, check its executable and stop it if running",
                    $"If {directory} exists, save a rollback ZIP and move the original aside",
                    $"Activate the staged directory at {directory}",
                    $"If missing, install {name} with the supplied account and restart recovery actions",
                    $"Start {name} and wait for Running. On failure restore files and initial service state"
                ]);
                return name;
            }

            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
            Apply(context, package, account, settings());
            return name;
        });
    }

    [SupportedOSPlatform("windows")]
    private static void Apply(Deployment context, ServicePackage package, Func<PSCredential> account,
        IReadOnlyDictionary<string, string> settings)
    {
        var (name, directory, executable, archive) = package;
        var session = context.Session!;
        var prefix = directory + "-" + Guid.NewGuid().ToString("N");
        var zip = prefix + ".zip";
        var stage = prefix + ".stage";
        var old = prefix + ".old";
        var backup = prefix + ".rollback.zip";
        var binary = directory + "\\" + executable;

        void Invoke(string body, object? value = null) =>
            session.Script("""
                param($name, $dir, $stage, $old, $backup, $binary, $value)
                $ErrorActionPreference = 'Stop'
                Add-Type -AssemblyName System.IO.Compression.FileSystem
                """ + "\n" + body, new()
            {
                ["name"] = name, ["dir"] = directory, ["stage"] = stage, ["old"] = old,
                ["backup"] = backup, ["binary"] = binary, ["value"] = value
            });

        using (var stream = File.OpenRead(archive))
        {
            Invoke("[IO.File]::Open($value, 'CreateNew').Dispose()", zip);
            try
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[48 * 1024];
                int count;
                while ((count = stream.Read(buffer)) > 0)
                {
                    hash.AppendData(buffer, 0, count);
                    session.Script("""
                        param($path, $chunk)
                        $ErrorActionPreference = 'Stop'
                        $bytes = [Convert]::FromBase64String($chunk)
                        $s = [IO.File]::Open($path, 'Append')
                        try { $s.Write($bytes, 0, $bytes.Length) } finally { $s.Dispose() }
                        """, new() { ["path"] = zip, ["chunk"] = Convert.ToBase64String(buffer, 0, count) });
                }
                var actual = session.Invoke("Get-FileHash", new Dictionary<string, object?>
                    { ["LiteralPath"] = zip, ["Algorithm"] = "SHA256" }).Single().Properties["Hash"].Value.ToString();
                if (!string.Equals(actual, Convert.ToHexString(hash.GetHashAndReset()), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Upload checksum mismatch.");

                context.Rollback.Push(() => Invoke("if ([IO.Directory]::Exists($stage)) { [IO.Directory]::Delete($stage, $true) }"));
                Invoke("""
                    [IO.Compression.ZipFile]::ExtractToDirectory($value, $stage)
                    $exe = Join-Path $stage ([IO.Path]::GetFileName($binary))
                    if (![IO.File]::Exists($exe)) { throw 'Missing service executable' }
                    """, zip);
                if (settings.Count > 0)
                    Invoke("""
                        $path = Join-Path $stage 'appsettings.json'
                        $json = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path))
                        foreach ($key in $value.Keys) {
                            $node = $json
                            $parts = $key.Split(':')
                            foreach ($part in $parts) {
                                $property = $node.PSObject.Properties[$part]
                                if (!$property) { throw 'Missing appsettings key' }
                                $node = $property.Value
                            }
                            if ($node -isnot [string]) { throw 'Expected a string setting' }
                            $property.Value = $value[$key]
                        }
                        [IO.File]::WriteAllText($path, (ConvertTo-Json -InputObject $json -Depth 100))
                        """, new System.Collections.Hashtable(settings.ToDictionary()));
            }
            finally { Invoke("[IO.File]::Delete($value)", zip); }
        }

        var state = session.Script("""
            param($name, $binary, $dir)
            $ErrorActionPreference = 'Stop'
            $service = Get-CimInstance Win32_Service -Filter "Name='$name'"
            if (!$service) {
                if (Test-Path -LiteralPath $dir) { throw 'Refusing to replace an unmanaged directory' }
                return 'Missing'
            }
            if ($service.PathName.Trim('"') -ne $binary -or ![IO.File]::Exists($binary)) {
                throw 'Existing service executable does not match'
            }
            if ($service.State -notin 'Running','Stopped') { throw 'Unexpected service state' }
            if ((Get-Item -LiteralPath $dir -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw 'Refusing a linked service directory'
            }
            $service.State
            """, new() { ["name"] = name, ["binary"] = binary, ["dir"] = directory }).Single().ToString();

        const string stop = """
            $svc = Get-Service -Name $name
            $svc.Stop()
            $svc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60))
            """;
        const string start = """
            $svc = Get-Service -Name $name
            $svc.Start()
            $svc.WaitForStatus('Running', [TimeSpan]::FromSeconds(60))
            """;

        if (state == "Running")
        {
            context.Rollback.Push(() => Invoke("if ((Get-Service $name).Status -ne 'Running') {\n" + start + "\n}"));
            Invoke(stop);
        }
        if (state != "Missing")
        {
            Invoke("""
                [IO.Compression.ZipFile]::CreateFromDirectory($dir, $backup)
                [IO.Directory]::Move($dir, $old)
                """);
            context.Rollback.Push(() => Invoke("[IO.Directory]::Move($old, $dir)"));
            context.Cleanup.Push(() => Invoke("[IO.Directory]::Delete($old, $true)"));
        }

        Invoke("[IO.Directory]::Move($stage, $dir)");
        context.Rollback.Push(() => Invoke("[IO.Directory]::Move($dir, $stage)"));
        if (state == "Missing")
        {
            Invoke("New-Service -Name $name -BinaryPathName ('\"' + $binary + '\"') -Credential $value -StartupType Automatic", account());
            context.Rollback.Push(() => Invoke("""
                & "$env:SystemRoot\System32\sc.exe" delete $name
                if ($LASTEXITCODE) { throw 'Cannot remove service' }
                """));
            Invoke("""
                & "$env:SystemRoot\System32\sc.exe" failure $name reset= 86400 actions= restart/5000/restart/30000/restart/60000
                if ($LASTEXITCODE) { throw 'Cannot configure service recovery' }
                """);
        }
        context.Rollback.Push(() => Invoke("if ((Get-Service $name).Status -ne 'Stopped') {\n" + stop + "\n}"));
        Invoke(start);
    }
}
