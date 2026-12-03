<#
.SYNOPSIS
Build and run the smoke test on every shipped target: net462 and net10.0-windows, x86 and x64.

.DESCRIPTION
By default the test builds against the projects in this repo, so the native DLL for the chosen
configuration must be built first (msbuild D2DLib.sln). With -PackageVersion it references packed
nupkgs from -PackageSource instead, which also checks the package layout and dependency groups.
Exits 1 when any combination fails.

.EXAMPLE
./run.ps1
./run.ps1 -Platforms x64 -NoWindow
./run.ps1 -PackageVersion 2.0.0-preview.1 -PackageSource ../../artifacts
#>
param(
	[string]$Configuration = 'Release',
	[ValidateSet('x86', 'x64')][string[]]$Platforms = @('x64', 'x86'),
	[string[]]$Frameworks = @('net462', 'net10.0-windows'),
	[switch]$NoWindow,
	[string]$PackageVersion,
	[string]$PackageSource
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'SmokeTest.csproj'
$nativeDir = Join-Path $PSScriptRoot '..\d2dlib'
$failed = @()

if ($PackageVersion -and -not $PackageSource) { throw '-PackageSource is required with -PackageVersion.' }

foreach ($platform in $Platforms) {
	$buildArgs = @('build', $project, '-c', $Configuration, "-p:Platform=$platform", '-nologo', '-v:q', '-clp:ErrorsOnly;NoSummary')

	if ($PackageVersion) {
		$source = (Resolve-Path $PackageSource).Path
		$buildArgs += "-p:D2DLibPackageVersion=$PackageVersion", "-p:D2DLibPackageSource=$source"
		# Drop extracted copies so a re-packed nupkg with the same version is what gets tested.
		Get-ChildItem (Join-Path $PSScriptRoot 'obj\packages') -Directory -Filter 'unvell.d2dlib*' -ErrorAction SilentlyContinue |
			Remove-Item -Recurse -Force
	}
	else {
		$suffix = if ($Configuration -eq 'Debug') { 'd' } else { '' }
		$native = if ($platform -eq 'x64') { "$Configuration\x64\d2dlib64$suffix.dll" } else { "$Configuration\Win32\d2dlib32$suffix.dll" }
		$nativePath = Join-Path $nativeDir $native
		if (-not (Test-Path $nativePath)) {
			throw "Native DLL not found: $nativePath`nBuild it first (from src/): msbuild D2DLib.sln -p:Configuration=$Configuration -p:Platform=$platform"
		}
		$newestSource = Get-ChildItem $nativeDir -File -Include *.cpp, *.h -Recurse | Sort-Object LastWriteTime -Descending | Select-Object -First 1
		if ($newestSource.LastWriteTime -gt (Get-Item $nativePath).LastWriteTime) {
			Write-Warning "$native is older than $($newestSource.Name); rebuild the native project or the test runs stale code."
		}
	}

	& dotnet @buildArgs
	if ($LASTEXITCODE -ne 0) { throw "Build failed for $platform." }

	foreach ($framework in $Frameworks) {
		$exe = Join-Path $PSScriptRoot "bin\$platform\$Configuration\$framework\SmokeTest.exe"
		$testArgs = @()
		if ($NoWindow) { $testArgs += '--no-window' }
		& $exe @testArgs
		if ($LASTEXITCODE -ne 0) { $failed += "$platform/$framework" }
		Write-Host ''
	}
}

if ($failed.Count -gt 0) {
	Write-Host "Smoke test FAILED: $($failed -join ', ')" -ForegroundColor Red
	exit 1
}
Write-Host "Smoke test passed: $($Platforms -join ', ') x $($Frameworks -join ', ')" -ForegroundColor Green
