param(
    [string] $ReleaseTag,
    [switch] $MeasureResources,
    [string] $OutputDirectory,
    [string] $ScratchRoot
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:KEELMATRIX_NO_TELEMETRY = '1'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
if (!$ScratchRoot) { $ScratchRoot = [IO.Path]::GetTempPath() }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root 'artifacts/packages' }
$feed = [IO.Path]::GetFullPath($OutputDirectory)
$scratch = Join-Path ([IO.Path]::GetFullPath($ScratchRoot)) "jpegrotate-$([Guid]::NewGuid().ToString('N'))"

. "$PSScriptRoot/RepositoryChecks.ps1"
. "$PSScriptRoot/InspectPackage.ps1"
. "$PSScriptRoot/TestConsumer.ps1"
. "$PSScriptRoot/MeasureResources.ps1"

Push-Location $root
try {
    New-Item -ItemType Directory -Path $scratch | Out-Null
    if ((Test-Path -LiteralPath $feed) -and (Get-ChildItem -LiteralPath $feed -Force)) {
        throw "Choose an empty artifact directory. Found existing files in $feed."
    }

    $library = Join-Path $root 'src/KeelMatrix.JpegRotate/KeelMatrix.JpegRotate.csproj'
    $solution = Join-Path $root 'KeelMatrix.JpegRotate.slnx'
    $properties = Invoke-Checked dotnet @('msbuild', $library,
        '-getProperty:PackageId,PackageVersion,RepositoryUrl,Description,PackageTags')
    $project = ($properties -join "`n" | ConvertFrom-Json).Properties
    if ($project.PackageId -cne 'KeelMatrix.JpegRotate' -or
        $project.RepositoryUrl -cne 'https://github.com/KeelMatrix/JpegRotate') {
        throw 'The evaluated package identity does not match the library.'
    }
    $sha = (Invoke-Checked git @('rev-parse', 'HEAD')).Trim()
    if ($ReleaseTag) {
        Assert-ReleaseChangelog (Get-Content -LiteralPath 'CHANGELOG.md' -Raw) $project.PackageVersion $ReleaseTag
    }
    foreach ($readme in 'README.md', 'src/KeelMatrix.JpegRotate/README.md') {
        $content = Get-Content -LiteralPath $readme -Raw
        if ($ReleaseTag) { Assert-ReleaseReadme $content $project.PackageVersion }
        else { Assert-ReadmeInstall $content $project.PackageVersion -Development }
    }
    if ($ReleaseTag) { Assert-Icon (Join-Path $root 'icon.png') }
    Test-ValidationGuards $root $scratch $project.PackageVersion
    Invoke-Checked dotnet @('--info')
    Invoke-Checked dotnet @('restore', $solution, '--locked-mode', '--configfile', (Join-Path $root 'NuGet.config'))
    Invoke-Checked dotnet @('format', $solution, '--verify-no-changes', '--no-restore', '--severity', 'warn')
    Invoke-Checked dotnet @('build', $solution, '-c', 'Release', '--no-restore', '-p:ContinuousIntegrationBuild=true')
    Invoke-Checked dotnet @('test', $solution, '-c', 'Release', '--no-build', '--no-restore')
    $program = Join-Path $root 'tests/Verification/bin/Release/net10.0/Verification.dll'
    Invoke-Monitored @($program, 'corpus', (Join-Path $root 'tests/Fixtures')) 30 (256MB)
    if ($MeasureResources) { Measure-Resources $root $scratch $program }

    $auditJson = Invoke-Checked dotnet @('package', 'list', '--project', $solution, '--vulnerable',
        '--include-transitive', '--no-restore', '--format', 'json')
    $audit = $auditJson -join "`n" | ConvertFrom-Json -AsHashtable
    if ($audit['problems']) { throw 'NuGet advisory results are incomplete.' }
    if (!$audit['projects']) { throw 'NuGet audit did not report the solution projects.' }
    foreach ($item in $audit.projects) {
        foreach ($framework in $item['frameworks']) {
            if ($framework['topLevelPackages'] -or $framework['transitivePackages']) {
                throw 'NuGet reported vulnerable package dependencies.'
            }
        }
    }
    Write-Host 'NuGet advisory scan reported no vulnerable dependencies or feed warnings.'

    $pack = @('pack', $library, '-c', 'Release', '--no-build', '--no-restore', '-o', $feed)
    if (!$ReleaseTag -and !(Test-Path -LiteralPath (Join-Path $root 'icon.png'))) {
        $pack += '-p:AllowMissingPackageIcon=true'
    }
    Invoke-Checked dotnet $pack
    Inspect-Package $root $feed $scratch $project $sha -ForRelease:([bool]$ReleaseTag)
    Test-Consumer $root $scratch $feed $project.PackageVersion
    Write-Host "Validated candidate $sha"
}
finally {
    Pop-Location
    if ((Test-Path -LiteralPath $scratch -PathType Container) -and
        (Get-Item -LiteralPath $scratch).Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($ScratchRoot))) {
        Remove-Item -LiteralPath $scratch -Recurse -Force
    }
}
