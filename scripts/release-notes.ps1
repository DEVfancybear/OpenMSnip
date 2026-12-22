#Requires -Version 7
# Writes the section of CHANGELOG.md for a tag such as v0.2.0. Fails when the tag, the version of the program and the changelog do not match.
param([Parameter(Mandatory)][string]$Tag, [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot
$version = ([xml](Get-Content "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
if ($Tag -ne "v$version") { throw "The tag is $Tag, but Directory.Build.props says $version." }
$text = (Get-Content "$root/CHANGELOG.md" -Raw).Replace("`r`n", "`n")
if ($text -notmatch "(?ms)^## \[$([regex]::Escape($version))\][^\n]*\n(.*?)(?=^## \[|\z)") { throw "CHANGELOG.md has no section [$version]." }
Set-Content $Output $Matches[1].Trim()
