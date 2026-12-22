#Requires -Version 7
# Windows PowerShell 5 would write backslashes into the package, which other programs cannot unpack.
<#
Builds what a release consists of, as a native program that needs no .NET:
  artifacts/OpenMSnip.exe                       the whole program in one file
  artifacts/OpenMSnip-<version>-win-x64.zip     the same with its licenses; the program installs it as an update

Needs the .NET SDK and the C++ build tools of Visual Studio (component "MSVC x64/x86 build tools") with a Windows SDK.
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
$exe = Join-Path $Output 'OpenMSnip.exe'
foreach ($old in $work, $zip, $exe) { if (Test-Path $old) { Remove-Item $old -Recurse -Force } }

$dotnet = if ($env:DOTNET_ROOT) { Join-Path $env:DOTNET_ROOT 'dotnet.exe' } else { (Get-Command dotnet).Source }
& $dotnet publish "$root/src/OpenMSnip.Desktop/OpenMSnip.Desktop.csproj" -c $Configuration -r win-x64 -o "$work/native" --artifacts-path "$work/build" "-p:Version=$Version" -p:DebugType=none -v quiet --nologo
if ($LASTEXITCODE) { throw 'The build failed.' }

New-Item -ItemType Directory $files | Out-Null
Copy-Item "$work/native/OpenMSnip.exe" $files
foreach ($notice in 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'README.md') { Copy-Item "$root/$notice" $files }
# Version 0.1.0 was not native and reads the version of an update from this assembly. Nothing runs it.
Copy-Item (Get-ChildItem "$work/build/bin/OpenMSnip.Desktop" -Recurse -Filter OpenMSnip.dll | Select-Object -First 1) $files
if ([Reflection.AssemblyName]::GetAssemblyName("$files/OpenMSnip.dll").Version.ToString(3) -ne $Version) { throw 'The assembly has another version.' }
if ((Get-Item "$files/OpenMSnip.exe").VersionInfo.FileVersion -ne "$Version.0") { throw 'The program has another version.' }

# The updater replaces exactly the files on this list.
$list = Get-ChildItem $files -Recurse -File | ForEach-Object { $_.FullName.Substring($files.Length + 1).Replace('\', '/') } | Sort-Object
[IO.File]::WriteAllLines((Join-Path $files 'OpenMSnip.files'), [string[]]$list)

Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($files, $zip, 'Optimal', $false)
Copy-Item "$files/OpenMSnip.exe" $exe
Remove-Item $work -Recurse -Force
foreach ($file in $exe, $zip) { '{0}  {1:0.0} MB  sha256:{2}' -f $file, ((Get-Item $file).Length / 1MB), (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant() }
