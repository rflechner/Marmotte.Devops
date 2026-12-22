# Run in the PowerShell edition used by the target, with the module installed.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z][A-Za-z0-9._-]*$')][string] $Module,
    [string] $CommandNames,
    [Parameter(Mandatory)][string] $OutputPath
)

$ErrorActionPreference = 'Stop'
# A .NET tool launched from pwsh can pass PowerShell 7's modules to Windows PowerShell.
# Prefer this host's built-in modules while retaining custom module search paths.
$env:PSModulePath = "$PSHOME/Modules" + [IO.Path]::PathSeparator + $env:PSModulePath
$portableTypes = @('String', 'Boolean', 'SwitchParameter', 'Int32', 'UInt32', 'Int64', 'Double',
                   'DateTime', 'Object', 'Object[]', 'String[]', 'Int32[]', 'UInt32[]', 'Int64[]')
$common = [System.Management.Automation.Cmdlet]::CommonParameters

function Get-ParameterSpec($Parameter) {
    $type = $Parameter.ParameterType
    if ([Nullable]::GetUnderlyingType($type)) { $type = [Nullable]::GetUnderlyingType($type) }
    $spec = [ordered]@{ Name = $Parameter.Name; Type = $type.Name }
    if ($Parameter.IsMandatory) { $spec.Required = $true }
    if ($type -eq [psobject]) { $spec.Type = 'Object' }
    elseif ($type -eq [psobject[]]) { $spec.Type = 'Object[]' }
    elseif ($type.IsEnum) {
        $spec.Type = 'String'
        # Flags can be combined using a comma-separated list of names.
        if (!$type.IsDefined([FlagsAttribute], $false)) { $spec.Values = [Enum]::GetNames($type) }
    } elseif ($type.Name -notin $portableTypes) {
        return
    } elseif ($type -eq [string]) {
        $validation = $Parameter.Attributes | Where-Object { $_ -is [System.Management.Automation.ValidateSetAttribute] }
        if ($validation) { $spec.Values = @($validation.ValidValues) }
    }
    return $spec
}

if ($Module -ne 'Microsoft.PowerShell.Core') { Import-Module -Name $Module }
if ($CommandNames) {
    $CommandName = $CommandNames -split ','
} else {
    $CommandName = (Get-Command -Module $Module -CommandType Cmdlet,Function).Name
}
$commands = foreach ($name in ($CommandName | Sort-Object -Unique)) {
    if ($name -notmatch '^[A-Za-z][A-Za-z0-9]*-[A-Za-z][A-Za-z0-9]*$') {
        Write-Warning "Skipping non-standard command name '$name'."
        continue
    }
    $command = Get-Command -Name $name -Module $Module -CommandType Cmdlet,Function
    $outputTypes = @($command.OutputType | ForEach-Object { $_.Name } | Sort-Object -Unique)
    $omitted = @{}
    $first = $true
    foreach ($set in ($command.ParameterSets | Sort-Object @{ Expression = 'IsDefault'; Descending = $true }, Name)) {
        $parameters = @()
        $skip = $false
        foreach ($parameter in $set.Parameters) {
            if ($parameter.Name -in $common) { continue }
            $spec = Get-ParameterSpec $parameter
            if ($null -eq $spec) {
                if ($parameter.IsMandatory -or $parameter.Name -eq 'InputObject') {
                    Write-Warning "Skipping $name ($($set.Name)). Cannot bind -$($parameter.Name) remotely."
                    $skip = $true
                    break
                }
                if (!$omitted[$parameter.Name]) {
                    Write-Warning "Omitting $name -$($parameter.Name) of type $($parameter.ParameterType)."
                    $omitted[$parameter.Name] = $true
                }
                continue
            }
            $parameters += $spec
        }
        if ($skip) { continue }
        $entry = [ordered]@{ Name = $command.Name }
        if (!$first) { $entry.Variant = $set.Name }
        if ($outputTypes.Count) { $entry.OutputTypes = $outputTypes }
        $entry.Parameters = $parameters
        $first = $false
        $entry
    }
    if ($first) { Write-Warning "No supported parameter set for $name." }
}
if (!$commands) { throw "No supported commands in $Module." }

$moduleInfo = [ordered]@{ Module = $Module; Commands = @($commands) }
$json = ConvertTo-Json -InputObject $moduleInfo -Depth 10 -Compress
[IO.File]::WriteAllText($OutputPath, $json, [Text.UTF8Encoding]::new($false))
