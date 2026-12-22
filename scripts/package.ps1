#Requires -Version 7
# Windows PowerShell 5 would write backslashes into the package, which other programs cannot unpack.
<#
Builds the package that users download and that the program installs as an update:
artifacts/OpenMSnip-<version>-win-x64.zip. The .NET runtime is taken from the installed SDK and
included, so users do not need to install .NET.

The version comes from Directory.Build.props. -Version and -Configuration are for tests.
#>
param([string]$Version, [string]$Configuration = 'Release', [string]$Output)
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot
if (-not $Version) { $Version = ([xml](Get-Content "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.Version }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "The version must look like 1.2.3, not '$Version'." }
if (-not $Output) { $Output = "$root/artifacts" }
$Output = [IO.Path]::GetFullPath($Output)
$name = "OpenMSnip-$Version-win-x64"
$work = Join-Path $Output "$name-$Configuration"
$files = Join-Path $work 'package'
$zip = Join-Path $Output "$name.zip"
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
if (Test-Path $zip) { Remove-Item $zip }

# The program looks for .NET in its own "runtime" folder only.
$dotnet = if ($env:DOTNET_ROOT) { Join-Path $env:DOTNET_ROOT 'dotnet.exe' } else { (Get-Command dotnet).Source }
& $dotnet publish "$root/src/OpenMSnip/OpenMSnip.csproj" -c $Configuration -r win-x64 --self-contained false -o $files --artifacts-path "$work/build" `
    "-p:Version=$Version" -p:DebugType=none -p:AppHostDotNetSearch=AppRelative -p:AppHostRelativeDotNet=runtime -v quiet --nologo
if ($LASTEXITCODE) { throw 'The build failed.' }

$needed = (Get-Content "$files/OpenMSnip.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions.framework
if ($needed.name -ne 'Microsoft.NETCore.App') { throw "Unexpected framework $($needed.name)." }
$major = $needed.version.Split('.')[0]
$runtime = & $dotnet --list-runtimes | Where-Object { $_ -match "^Microsoft\.NETCore\.App ($major\.\d+\.\d+) \[(.+)\]$" } |
    ForEach-Object { [pscustomobject]@{ Version = [version]$Matches[1]; Shared = $Matches[2] } } | Sort-Object Version | Select-Object -Last 1
if (-not $runtime) { throw "The .NET $major runtime was not found next to the SDK." }
$dotnetRoot = Split-Path (Split-Path $runtime.Shared)
foreach ($part in "shared/Microsoft.NETCore.App/$($runtime.Version)", "host/fxr/$($runtime.Version)") {
    New-Item -ItemType Directory -Force "$files/runtime/$part" | Out-Null
    Copy-Item "$dotnetRoot/$part/*" "$files/runtime/$part" -Recurse
}
foreach ($notice in 'LICENSE.txt', 'ThirdPartyNotices.txt') { Copy-Item "$dotnetRoot/$notice" "$files/runtime" }
foreach ($notice in 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'README.md') { Copy-Item "$root/$notice" $files }

# The updater replaces exactly the files on this list.
$list = Get-ChildItem $files -Recurse -File | ForEach-Object { $_.FullName.Substring($files.Length + 1).Replace('\', '/') } | Sort-Object
[IO.File]::WriteAllLines((Join-Path $files 'OpenMSnip.files'), [string[]]$list)

Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($files, $zip, 'Optimal', $false)
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
Remove-Item $work -Recurse -Force
'{0}  {1:0.0} MB  sha256:{2}' -f $zip, ((Get-Item $zip).Length / 1MB), $hash
