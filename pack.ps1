<#
.SYNOPSIS
Build the native d2dlib.dll for x86 and x64, then pack unvell.D2DLib with both in one nupkg.

.DESCRIPTION
The package carries AnyCPU assemblies (lib/net462, lib/net10.0-windows7.0) and the native DLL for both
architectures (runtimes/win-x86/native, runtimes/win-x64/native), so both native builds have to exist
before dotnet pack. Needs Visual Studio with the C++ workload (found through vswhere) and the .NET SDK.
Check the result with: pwsh src/SmokeTest/run.ps1 -Platforms x64,x86,AnyCPU -PackageVersion <v> -PackageSource artifacts

.EXAMPLE
./pack.ps1
./pack.ps1 -Version 2.0.0-preview.1
#>
param(
	[string]$Configuration = 'Release',
	# Defaults to <Version> in src/Directory.Build.props.
	[string]$Version,
	[string]$Output = (Join-Path $PSScriptRoot 'artifacts'),
	# The project names v143 (VS 2022). Defaults to the toolset of the newest Visual Studio installed.
	[string]$PlatformToolset
)

$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot 'src'

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path $vswhere)) { throw "vswhere not found: $vswhere (install Visual Studio with the C++ workload)." }
$msbuild = & $vswhere -latest -prerelease -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if (-not $msbuild) { throw 'MSBuild not found (install Visual Studio with the C++ workload).' }

if (-not $PlatformToolset) {
	$vsMajor = [int]((& $vswhere -latest -prerelease -products * -property installationVersion) -split '\.')[0]
	$PlatformToolset = if ($vsMajor -ge 18) { 'v145' } else { 'v143' }
}

foreach ($platform in 'Win32', 'x64') {
	Write-Host "== native $Configuration|$platform ($PlatformToolset)"
	& $msbuild (Join-Path $src 'd2dlib\D2DLib.vcxproj') -nologo -v:m `
		"-p:Configuration=$Configuration" "-p:Platform=$platform" "-p:PlatformToolset=$PlatformToolset"
	if ($LASTEXITCODE -ne 0) { throw "Native build failed for $platform." }
}

Write-Host "== pack"
$packArgs = @('pack', (Join-Path $src 'D2DWinForm\D2DWinForm.csproj'), '-c', $Configuration, '-o', $Output, '-nologo')
if ($Version) { $packArgs += "-p:Version=$Version" }
& dotnet @packArgs
if ($LASTEXITCODE -ne 0) { throw 'dotnet pack failed.' }
