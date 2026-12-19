using System.Management.Automation;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Marmotte.Devops;
using Marmotte.Devops.Deploy;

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

        return new(async context =>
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

            context.CancellationToken.ThrowIfCancellationRequested();
            await ApplyAsync(context, package, account, settings());
            return name;
        });
    }

    private static async Task ApplyAsync(Deployment context, ServicePackage package, Func<PSCredential> account,
        IReadOnlyDictionary<string, string> settings)
    {
        var (name, directory, executable, archive) = package;
        var session = context.Session!;
        var prefix = directory + "-" + Guid.NewGuid().ToString("N");
        var uploadDirectory = prefix + ".upload";
        var zip = uploadDirectory + "\\" + Path.GetFileName(archive);
        var stage = prefix + ".stage";
        var old = prefix + ".old";
        var backup = prefix + ".rollback.zip";
        var binary = directory + "\\" + executable;

        Task<string> InvokeAsync(string body, string value = "", string password = "", CancellationToken token = default) =>
            session.InvokePowerShell("""
                param($name, $dir, $stage, $old, $backup, $binary, $zip, $value, $password)
                $ErrorActionPreference = 'Stop'
                Add-Type -AssemblyName System.IO.Compression.FileSystem
                """ + "\n" + body, new Dictionary<string, string>
            {
                ["name"] = name, ["dir"] = directory, ["stage"] = stage, ["old"] = old,
                ["backup"] = backup, ["binary"] = binary, ["zip"] = zip, ["value"] = value, ["password"] = password
            }, token);

        var token = context.CancellationToken;
        using (var stream = File.OpenRead(archive))
        {
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
            try
            {
                var upload = await session.Upload(archive, uploadDirectory, token);
                upload.ThrowIfNotFailed();
                var actual = await InvokeAsync("(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash", token: token);
                if (!string.Equals(actual, hash, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Upload checksum mismatch.");

                context.Rollback.Push(() => InvokeAsync("if ([IO.Directory]::Exists($stage)) { [IO.Directory]::Delete($stage, $true) }"));
                await InvokeAsync("""
                    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $stage)
                    $exe = Join-Path $stage ([IO.Path]::GetFileName($binary))
                    if (![IO.File]::Exists($exe)) { throw 'Missing service executable' }
                    """, token: token);
                if (settings.Count > 0)
                    await InvokeAsync("""
                        $path = Join-Path $stage 'appsettings.json'
                        $json = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path))
                        $settings = ConvertFrom-Json -InputObject $value
                        foreach ($setting in $settings.PSObject.Properties) {
                            $node = $json
                            foreach ($part in $setting.Name.Split(':')) {
                                $property = $node.PSObject.Properties[$part]
                                if (!$property) { throw 'Missing appsettings key' }
                                $node = $property.Value
                            }
                            if ($node -isnot [string]) { throw 'Expected a string setting' }
                            $property.Value = $setting.Value
                        }
                        [IO.File]::WriteAllText($path, (ConvertTo-Json -InputObject $json -Depth 100))
                        """, JsonSerializer.Serialize(settings), token: token);
            }
            finally
            {
                await InvokeAsync("""
                    if ([IO.Directory]::Exists($value)) {
                        [IO.File]::Delete($zip)
                        [IO.Directory]::Delete($value)
                    }
                    """, uploadDirectory);
            }
        }

        var state = await InvokeAsync("""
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
            """, token: token);
        if (state is not ("Missing" or "Running" or "Stopped"))
            throw new InvalidOperationException("Unexpected service state.");

        // Finish each filesystem/service change before registering or running its compensation.
        token.ThrowIfCancellationRequested();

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
            context.Rollback.Push(() => InvokeAsync("if ((Get-Service $name).Status -ne 'Running') {\n" + start + "\n}"));
            await InvokeAsync(stop);
        }
        if (state != "Missing")
        {
            await InvokeAsync("""
                [IO.Compression.ZipFile]::CreateFromDirectory($dir, $backup)
                [IO.Directory]::Move($dir, $old)
                """);
            context.Rollback.Push(() => InvokeAsync("[IO.Directory]::Move($old, $dir)"));
            context.Cleanup.Push(() => InvokeAsync("[IO.Directory]::Delete($old, $true)"));
        }

        await InvokeAsync("[IO.Directory]::Move($stage, $dir)");
        context.Rollback.Push(() => InvokeAsync("[IO.Directory]::Move($dir, $stage)"));
        if (state == "Missing")
        {
            var credential = account();
            await InvokeAsync("""
                $secret = ConvertTo-SecureString -String $password -AsPlainText -Force
                $account = [PSCredential]::new($value, $secret)
                New-Service -Name $name -BinaryPathName ('"' + $binary + '"') -Credential $account -StartupType Automatic
                """, credential.UserName, credential.GetNetworkCredential().Password);
            context.Rollback.Push(() => InvokeAsync("""
                & "$env:SystemRoot\System32\sc.exe" delete $name
                if ($LASTEXITCODE) { throw 'Cannot remove service' }
                """));
            await InvokeAsync("""
                & "$env:SystemRoot\System32\sc.exe" failure $name reset= 86400 actions= restart/5000/restart/30000/restart/60000
                if ($LASTEXITCODE) { throw 'Cannot configure service recovery' }
                """);
        }
        context.Rollback.Push(() => InvokeAsync("if ((Get-Service $name).Status -ne 'Stopped') {\n" + stop + "\n}"));
        await InvokeAsync(start);
    }
}
