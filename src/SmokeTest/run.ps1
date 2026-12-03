<#
.SYNOPSIS
Build and run the smoke test on every shipped target: net462 and net10.0-windows; x64, x86 and AnyCPU.

.DESCRIPTION
By default the test builds against the projects in this repo, so the native DLL for the chosen
configuration must be built first (msbuild D2DLib.sln for x86 and x64; AnyCPU needs both). With
-PackageVersion it references the packed unvell.D2DLib nupkg from -PackageSource instead, which also
checks the package layout, the dependency groups and the .NET Framework .targets.
AnyCPU runs as a 64-bit process, and on .NET also as a 32-bit one through the x86 dotnet host when it
is installed: the native DLL for the process has to be picked at run time.
Exits 1 when any combination fails.

.EXAMPLE
./run.ps1
./run.ps1 -Platforms x64 -NoWindow
./run.ps1 -PackageVersion 2.0.0-preview.1 -PackageSource ../../artifacts
#>
param(
	[string]$Configuration = 'Release',
	[ValidateSet('x86', 'x64', 'AnyCPU')][string[]]$Platforms = @('x64', 'x86', 'AnyCPU'),
	[string[]]$Frameworks = @('net462', 'net10.0-windows'),
	[switch]$NoWindow,
	[string]$PackageVersion,
	[string]$PackageSource
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'SmokeTest.csproj'
$nativeDir = Join-Path $PSScriptRoot '..\d2dlib'
$dotnetX86 = Join-Path ${env:ProgramFiles(x86)} 'dotnet\dotnet.exe'
$failed = @()

if ($PackageVersion -and -not $PackageSource) { throw '-PackageSource is required with -PackageVersion.' }

if ($PackageVersion) {
	# Drop extracted copies so a re-packed nupkg with the same version is what gets tested.
	Get-ChildItem (Join-Path $PSScriptRoot 'obj\packages') -Directory -Filter 'unvell.d2dlib*' -ErrorAction SilentlyContinue |
		Remove-Item -Recurse -Force
}

function Invoke-Smoke([string]$label, [string]$exe, [string[]]$exeArgs) {
	$testArgs = @($exeArgs)
	if ($NoWindow) { $testArgs += '--no-window' }
	& $exe @testArgs
	if ($LASTEXITCODE -ne 0) { $script:failed += $label }
	Write-Host ''
}

foreach ($platform in $Platforms) {
	$buildArgs = @('build', $project, '-c', $Configuration, "-p:Platform=$platform", '-nologo', '-v:q', '-clp:ErrorsOnly;NoSummary')

	if ($PackageVersion) {
		$source = (Resolve-Path $PackageSource).Path
		$buildArgs += "-p:D2DLibPackageVersion=$PackageVersion", "-p:D2DLibPackageSource=$source"
	}
	else {
		$natives = switch ($platform) {
			'x86' { @("$Configuration\Win32\d2dlib.dll") }
			'x64' { @("$Configuration\x64\d2dlib.dll") }
			default { @("$Configuration\Win32\d2dlib.dll", "$Configuration\x64\d2dlib.dll") }
		}
		$newestSource = Get-ChildItem $nativeDir -File -Include *.cpp, *.h -Recurse | Sort-Object LastWriteTime -Descending | Select-Object -First 1
		foreach ($native in $natives) {
			$nativePath = Join-Path $nativeDir $native
			if (-not (Test-Path $nativePath)) {
				$nativePlatform = if ($native -like '*\x64\*') { 'x64' } else { 'x86' }
				throw "Native DLL not found: $nativePath`nBuild it first (from src/): msbuild D2DLib.sln -p:Configuration=$Configuration -p:Platform=$nativePlatform"
			}
			if ($newestSource.LastWriteTime -gt (Get-Item $nativePath).LastWriteTime) {
				Write-Warning "$native is older than $($newestSource.Name); rebuild the native project or the test runs stale code."
			}
		}
	}

	& dotnet @buildArgs
	if ($LASTEXITCODE -ne 0) { throw "Build failed for $platform." }

	# The SDK leaves the platform out of the output path for AnyCPU.
	$binDir = if ($platform -eq 'AnyCPU') { "bin\$Configuration" } else { "bin\$platform\$Configuration" }

	foreach ($framework in $Frameworks) {
		$outDir = Join-Path $PSScriptRoot "$binDir\$framework"
		Invoke-Smoke "$platform/$framework" (Join-Path $outDir 'SmokeTest.exe') @()

		if ($platform -eq 'AnyCPU' -and $framework -notlike 'net4*') {
			if (Test-Path $dotnetX86) { Invoke-Smoke "AnyCPU(32-bit)/$framework" $dotnetX86 @((Join-Path $outDir 'SmokeTest.dll')) }
			else { Write-Warning "x86 dotnet host not found ($dotnetX86): skipped the 32-bit AnyCPU run on $framework." }
		}
	}
}

if ($failed.Count -gt 0) {
	Write-Host "Smoke test FAILED: $($failed -join ', ')" -ForegroundColor Red
	exit 1
}
Write-Host "Smoke test passed: $($Platforms -join ', ') x $($Frameworks -join ', ')" -ForegroundColor Green
