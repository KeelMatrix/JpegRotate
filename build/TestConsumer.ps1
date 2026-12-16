function Test-Consumer {
    param([string] $Root, [string] $Scratch, [string] $Feed, [string] $Version)

    $consumer = Join-Path $Scratch 'consumer'
    New-Item -ItemType Directory -Path $consumer | Out-Null
    Copy-Item -LiteralPath (Join-Path $Root 'global.json') -Destination $consumer
    $sample = Join-Path $Root 'samples/Rotate'
    foreach ($file in 'Rotate.csproj', 'Program.cs', 'aligned.jpg') {
        Copy-Item -LiteralPath (Join-Path $sample $file) -Destination $consumer
    }

    $config = Join-Path $consumer 'NuGet.config'
    $source = [Security.SecurityElement]::Escape($Feed)
    @"
<configuration>
  <packageSources>
    <clear />
    <add key="candidate" value="$source" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <auditSources>
    <clear />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </auditSources>
  <packageSourceMapping>
    <packageSource key="candidate"><package pattern="KeelMatrix.JpegRotate" /></packageSource>
    <packageSource key="nuget.org"><package pattern="BitMiracle.LibJpeg.NET" /></packageSource>
  </packageSourceMapping>
</configuration>
"@ | Set-Content -LiteralPath $config

    $oldPackages = $env:NUGET_PACKAGES
    $oldHttp = $env:NUGET_HTTP_CACHE_PATH
    Push-Location $consumer
    try {
        $env:NUGET_PACKAGES = Join-Path $consumer 'packages'
        $env:NUGET_HTTP_CACHE_PATH = Join-Path $consumer 'http-cache'
        Invoke-Checked dotnet @('restore', 'Rotate.csproj', '--configfile', $config, '--no-http-cache')
        $assets = Get-Content -Raw -LiteralPath 'obj/project.assets.json' | ConvertFrom-Json -AsHashtable
        $id = "KeelMatrix.JpegRotate/$Version"
        if ($assets.libraries[$id].type -cne 'package' -or $assets.libraries.Count -ne 2 -or
            $assets.libraries['BitMiracle.LibJpeg.NET/1.5.324'].type -cne 'package') {
            throw 'The standalone sample restored an unexpected package graph.'
        }

        $restored = Join-Path $env:NUGET_PACKAGES "keelmatrix.jpegrotate/$Version/keelmatrix.jpegrotate.$Version.nupkg"
        $candidate = Join-Path $Feed "KeelMatrix.JpegRotate.$Version.nupkg"
        if ((Get-FileHash -LiteralPath $restored).Hash -cne (Get-FileHash -LiteralPath $candidate).Hash) {
            throw 'The consumer restored different package bytes.'
        }

        Invoke-Checked dotnet @('build', 'Rotate.csproj', '-c', 'Release', '--no-restore')
        $output = Invoke-Checked dotnet @('run', '--project', 'Rotate.csproj', '-c', 'Release', '--no-build')
        if (($output -join "`n").Trim() -cne '48x32' -or
            !(Test-Path -LiteralPath 'rotated.jpg' -PathType Leaf)) {
            throw 'The documented quick start did not produce the expected image.'
        }
        Write-Host "Documented sample: $output"
        $outputHash = (Get-FileHash -LiteralPath 'rotated.jpg').Hash
        & dotnet run --project Rotate.csproj -c Release --no-build *> (Join-Path $Scratch 'sample-existing-output.log')
        if ($LASTEXITCODE -eq 0 -or (Get-FileHash -LiteralPath 'rotated.jpg').Hash -cne $outputHash) {
            throw 'The sample must refuse to overwrite an existing output.'
        }
        Write-Host 'Sample refused to overwrite existing output.'

        Copy-Item -LiteralPath (Join-Path $Root 'tests/PackagedConsumer/Program.cs') -Destination 'Program.cs'
        Invoke-Checked dotnet @('build', 'Rotate.csproj', '-c', 'Release', '--no-restore', '--no-incremental')
        $smoke = @(Invoke-Checked dotnet @('run', '--project', 'Rotate.csproj', '-c', 'Release', '--no-build'))
        if ($smoke.Count -ne 3 -or $smoke[0] -notmatch '^90: 48x32, \d+ bytes$' -or
            $smoke[1] -notmatch '^180: 32x48, \d+ bytes$' -or $smoke[2] -notmatch '^270: 48x32, \d+ bytes$') {
            throw 'The installed package did not verify all three documented angles.'
        }
        Write-Host ($smoke -join "`n")
    }
    finally {
        Pop-Location
        $env:NUGET_PACKAGES = $oldPackages
        $env:NUGET_HTTP_CACHE_PATH = $oldHttp
    }
}
