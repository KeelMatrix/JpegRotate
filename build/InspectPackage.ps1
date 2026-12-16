function Read-ZipText {
    param($Archive, [string] $Name)

    $entry = $Archive.GetEntry($Name)
    if ($null -eq $entry) { throw "Missing archive entry $Name." }
    $reader = [IO.StreamReader]::new($entry.Open())
    try { return $reader.ReadToEnd() }
    finally { $reader.Dispose() }
}

function Assert-ZipFiles {
    param($Archive, [string[]] $Files)

    $actual = @($Archive.Entries | ForEach-Object FullName)
    $coreProperties = @($actual -cmatch '^package/services/metadata/core-properties/(?:nuget|[0-9a-f]+)\.psmdcp$')
    if ($coreProperties.Count -ne 1 -or
        (Compare-Object ($Files + $coreProperties) $actual -CaseSensitive)) {
        throw "Unexpected archive entry set: $($actual -join ', ')."
    }

    Write-Host ($actual -join "`n")
}

function Assert-Icon {
    param([string] $File)

    $bytes = [IO.File]::ReadAllBytes($File)
    if ($bytes.Length -gt 200000 -or $bytes.Length -lt 33 -or
        [Convert]::ToHexString($bytes, 0, 24) -cne '89504E470D0A1A0A0000000D494844520000020000000200') {
        throw 'The root package icon must be a 512 by 512 PNG no larger than 200,000 bytes.'
    }
}

function Inspect-Package {
    param([string] $Root, [string] $Feed, [string] $Scratch, $Project, [string] $Commit, [switch] $ForRelease)

    $id = $Project.PackageId
    $version = $Project.PackageVersion
    $names = @("$id.$version.nupkg", "$id.$version.snupkg")
    if (Compare-Object $names @(Get-ChildItem -LiteralPath $Feed -File | ForEach-Object Name) -CaseSensitive) {
        throw 'Expected exactly one package and its symbol package.'
    }

    $iconFile = Join-Path $Root 'icon.png'
    $withIcon = Test-Path -LiteralPath $iconFile -PathType Leaf
    $package = [IO.Compression.ZipFile]::OpenRead((Join-Path $Feed $names[0]))
    $symbols = [IO.Compression.ZipFile]::OpenRead((Join-Path $Feed $names[1]))
    try {
        $wrapper = @('_rels/.rels', "$id.nuspec", '[Content_Types].xml')
        $libraryFiles = @("lib/net10.0/$id.dll", "lib/net10.0/$id.xml", 'README.md', 'LICENSE', 'THIRD-PARTY-NOTICES.md')
        if ($withIcon) { $libraryFiles += 'icon.png' }
        Assert-ZipFiles $package ($wrapper + $libraryFiles)
        Assert-ZipFiles $symbols ($wrapper + "lib/net10.0/$id.pdb")

        [xml] $spec = Read-ZipText $package "$id.nuspec"
        $metadata = $spec.package.metadata
        if ($metadata.id -cne $id -or $metadata.version -cne $version -or $metadata.authors -cne 'KeelMatrix' -or
            $metadata.license.type -cne 'expression' -or $metadata.license.InnerText -cne 'MIT' -or
            $metadata.repository.type -cne 'git' -or $metadata.repository.commit -cne $Commit -or
            $metadata.repository.url -cne $Project.RepositoryUrl -or $metadata.projectUrl -cne $Project.RepositoryUrl -or
            $metadata.readme -cne 'README.md' -or $metadata.description -cne $Project.Description) {
            throw 'Unexpected packaged metadata.'
        }

        $groups = @($metadata.dependencies.group)
        $dependencies = @($groups[0].dependency)
        if ($groups.Count -ne 1 -or $groups[0].targetFramework -cne 'net10.0' -or $dependencies.Count -ne 1 -or
            $dependencies[0].id -cne 'BitMiracle.LibJpeg.NET' -or $dependencies[0].version -cne '[1.5.324]') {
            throw 'Unexpected runtime package dependency graph.'
        }

        $manifest = Get-Content -LiteralPath (Join-Path $Root 'keelmatrix.website.json') -Raw | ConvertFrom-Json -AsHashtable
        $classification = $manifest.packages[$id]
        $tags = @($metadata.tags -split '[;\s]+' | Where-Object { $_ })
        $projectTags = $Project.PackageTags -split ';'
        if ($manifest.schemaVersion -ne 1 -or $manifest.packages.Count -ne 1 -or
            $classification.visibility -cne 'public-product' -or $classification.role -cne 'primary' -or
            (Compare-Object $projectTags $tags -CaseSensitive) -or
            (Compare-Object @('keelmatrix-public-product', 'keelmatrix-primary') @($tags -clike 'keelmatrix-*') -CaseSensitive)) {
            throw 'The manifest, project tags and packaged classification disagree.'
        }

        foreach ($name in 'README.md', 'LICENSE', 'THIRD-PARTY-NOTICES.md') {
            $inputPath = if ($name -ceq 'README.md') { "src/KeelMatrix.JpegRotate/$name" } else { $name }
            $stream = $package.GetEntry($name).Open()
            try { $embedded = (Get-FileHash -InputStream $stream).Hash }
            finally { $stream.Dispose() }
            if ($embedded -cne (Get-FileHash -LiteralPath (Join-Path $Root $inputPath)).Hash) {
                throw "The packed $name differs from $inputPath."
            }
            Write-Host "Packed $name SHA-256 $embedded"
        }

        if ($ForRelease) { Assert-ReleaseReadme (Read-ZipText $package 'README.md') $version }
        if ($withIcon) {
            Assert-Icon $iconFile
            $stream = $package.GetEntry('icon.png').Open()
            try { $embedded = (Get-FileHash -InputStream $stream).Hash }
            finally { $stream.Dispose() }
            if ($metadata.icon -cne 'icon.png' -or $embedded -cne (Get-FileHash -LiteralPath $iconFile).Hash) {
                throw 'The packaged icon and root icon differ.'
            }
            Write-Host "Icon SHA-256 $embedded"
        }
        elseif ($ForRelease -or $null -ne $metadata.SelectSingleNode("*[local-name()='icon']")) {
            throw 'The release package requires the root icon.'
        }
        else {
            Write-Host 'Development package inspected without an icon.'
        }

        $assembly = Join-Path $Scratch "$id.dll"
        $symbol = Join-Path $Scratch "$id.pdb"
        [IO.Compression.ZipFileExtensions]::ExtractToFile($package.GetEntry("lib/net10.0/$id.dll"), $assembly)
        [IO.Compression.ZipFileExtensions]::ExtractToFile($symbols.GetEntry("lib/net10.0/$id.pdb"), $symbol)
        $assemblyName = [Reflection.AssemblyName]::GetAssemblyName($assembly)
        $file = [Diagnostics.FileVersionInfo]::GetVersionInfo($assembly)
        if ($assemblyName.Name -cne $id -or $assemblyName.Version.ToString() -cne "$version.0" -or
            $file.FileVersion -cne "$version.0" -or $file.ProductVersion -cne "$version+$Commit") {
            throw 'The assembly, file or informational version does not match the release identity.'
        }

        Invoke-Checked dotnet @((Join-Path $Root 'tests/Verification/bin/Release/net10.0/Verification.dll'),
            'symbols', $assembly, $symbol, $Commit)
        foreach ($name in $names) {
            $path = Join-Path $Feed $name
            $size = (Get-Item -LiteralPath $path).Length
            Write-Host "$name $size bytes SHA-256 $((Get-FileHash -LiteralPath $path).Hash)"
        }
    }
    finally {
        $symbols.Dispose()
        $package.Dispose()
    }
}
