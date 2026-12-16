function Invoke-Checked {
    param([string] $Executable, [string[]] $Arguments)

    $timer = [Diagnostics.Stopwatch]::StartNew()
    Write-Host ">> $Executable $($Arguments -join ' ')"
    & $Executable @Arguments
    $result = $LASTEXITCODE
    Write-Host "<< $Executable exit=$result elapsed=$($timer.Elapsed.TotalSeconds.ToString('F3', [Globalization.CultureInfo]::InvariantCulture))s"
    if ($result -ne 0) { throw "$Executable failed with exit code $result." }
}

function Assert-ReadmeInstall {
    param([string] $Content, [string] $Version, [switch] $Development)

    $heading = if ($Development) { '## Installation (Coming Soon)' } else { '## Install' }
    $sections = [regex]::Matches($Content, "(?ms)^$([regex]::Escape($heading))[ \t]*\r?\n(.*?)(?=^## |\z)")
    $command = "dotnet add package KeelMatrix.JpegRotate --version $Version"
    $packageCommand = '(?im)^[ \t]*dotnet[ \t]+(?:add[ \t]+package|package[ \t]+add)[ \t]+'
    $commands = [regex]::Matches($Content, $packageCommand + 'KeelMatrix\.JpegRotate(?=[ \t]|$)[^\r\n]*')
    $install = @()
    if ($sections.Count -eq 1) {
        $install = @([regex]::Matches($sections[0].Groups[1].Value, $packageCommand + '[^\r\n]+'))
    }
    if ($sections.Count -ne 1 -or $install.Count -ne 1 -or $install[0].Value.Trim() -cne $command -or
        @($commands | Where-Object { $_.Value.Trim() -cne $command }).Count -ne 0) {
        throw "Document the exact package install command under '$heading' and keep all install versions consistent."
    }
}

function Assert-ReleaseReadme {
    param([string] $Content, [string] $Version)

    if ($Content -match '(?im)active development|has not yet\s+>\s*been released|Status[-: ]+Unreleased|installation\s*\(coming soon\)') {
        throw 'Finalize the first-release README before publishing.'
    }

    Assert-ReadmeInstall $Content $Version
}

function Assert-ReleaseChangelog {
    param([string] $Text, [string] $Version, [string] $Tag)

    if ($Version -cnotmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$' -or $Tag -cne "v$Version") {
        throw 'The tag must be a canonical v-prefixed release version matching the package.'
    }

    $target = [regex]::Escape($Version)
    $headingsForVersion = [regex]::Matches($Text, "(?m)^##[ \t]+\[$target\](?=[ \t\r]|$)")
    $match = [regex]::Match($Text, "(?ms)^## \[$([regex]::Escape($Version))\] - (\d{4}-\d{2}-\d{2})\r?\n(.*?)(?=^## |\z)")
    $date = [DateTime]::MinValue
    if ($headingsForVersion.Count -ne 1 -or !$match.Success -or ![DateTime]::TryParseExact($match.Groups[1].Value, 'yyyy-MM-dd',
            [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::None, [ref] $date) -or
        $date.Date -gt [DateTime]::UtcNow.Date) {
        throw 'CHANGELOG.md must contain exactly one dated entry for the intended release.'
    }

    $entry = $match.Groups[2].Value
    $headings = @([regex]::Matches($entry, '(?m)^### .+$') | ForEach-Object { $_.Value.Trim() })
    if ($headings.Count -ne 1 -or $headings[0] -cne '### Added' -or $entry -notmatch '(?m)^- \S' -or
        $entry -match '(?i)\b(now|no longer|previously|formerly|used to|fixed|fixes|corrected|resolved|addressed|this removes|this fixes|changed from|planned|unreleased|not yet published|TBD)\b') {
        throw 'The first release entry must describe the delivered features under Added.'
    }
}

function Assert-RepositoryIgnores {
    param([string] $Repository)

    foreach ($path in '.vs/cache', '.idea/workspace.xml', '.vscode/settings.json', 'project.user',
        'project.suo', 'project.userprefs', 'tests/obj/temp', 'tests/bin/temp', 'tests/TestResults/run.trx',
        'build.log', 'package.nupkg', 'package.snupkg', '.env.local', 'coverage/report.xml') {
        & git -C $Repository -c core.excludesFile= check-ignore --quiet --no-index -- $path
        if ($LASTEXITCODE -ne 0) { throw "The repository must ignore generated path $path." }
    }
}

function Assert-Rejected {
    param([scriptblock] $Check, [string] $Description)

    try { & $Check }
    catch { Write-Host "Rejected $Description"; return }
    throw "Validation accepted $Description."
}

function Test-ValidationGuards {
    param([string] $Root, [string] $Scratch, [string] $Version)

    $good = "# Changelog`n`n## [$Version] - 2000-01-01`n`n### Added`n`n- Rotate aligned JPEGs.`n"
    Assert-ReleaseChangelog $good $Version "v$Version"
    Assert-Rejected { Assert-ReleaseChangelog "$good`n$good" $Version "v$Version" } 'duplicate dated entries'
    Assert-Rejected { Assert-ReleaseChangelog "$good`n## [$Version]`n- Rotate JPEGs." $Version "v$Version" } 'a second undated entry'
    Assert-Rejected { Assert-ReleaseChangelog ($good.Replace(' - 2000-01-01', '')) $Version "v$Version" } 'an undated entry'
    Assert-Rejected { Assert-ReleaseChangelog "## [Unreleased]`n- Rotate JPEGs." $Version "v$Version" } 'an unreleased changelog'
    Assert-Rejected { Assert-ReleaseChangelog $good $Version 'v9.0.0' } 'a mismatched tag'
    Assert-Rejected { Assert-ReleaseChangelog ($good.Replace('2000-01-01', '2000-02-30')) $Version "v$Version" } 'an invalid date'
    Assert-Rejected { Assert-ReleaseChangelog ($good.Replace('Rotate aligned', 'Now rotate aligned')) $Version "v$Version" } 'unpublished transition wording'
    $readme = "# Package`n`n## Install`n`ndotnet add package KeelMatrix.JpegRotate --version $Version`n"
    Assert-ReleaseReadme $readme $Version
    $stale = $readme.Replace("--version $Version", '--version 9.0.0')
    $example = "## Examples`n`ndotnet add package KeelMatrix.JpegRotate --version $Version"
    Assert-Rejected { Assert-ReleaseReadme "$stale`n$example" $Version } 'a stale primary install with a correct example'
    Assert-Rejected { Assert-ReleaseReadme "$($readme.Replace('KeelMatrix.JpegRotate', 'Other.Package'))`n$example" $Version } 'the wrong primary package with a correct example'
    Assert-Rejected { Assert-ReleaseReadme "$readme`n$($example.Replace($Version, '9.0.0'))" $Version } 'mixed install versions'
    Assert-Rejected { Assert-ReleaseReadme "$readme`n$readme" $Version } 'duplicate install sections'
    foreach ($marker in @('This project is currently under active development', '![Status: Unreleased](badge)',
            '## Installation (Coming Soon)')) {
        Assert-Rejected { Assert-ReleaseReadme "$readme`n$marker" $Version } $marker
    }

    Assert-RepositoryIgnores $Root
    $control = Join-Path $Scratch 'ignore-control'
    Invoke-Checked git @('init', '--quiet', $control)
    $ignore = [IO.File]::ReadAllText((Join-Path $Root '.gitignore'))
    [IO.File]::WriteAllText((Join-Path $control '.gitignore'), ($ignore -replace '(?m)^\.idea/\r?\n', ''))
    Assert-Rejected { Assert-RepositoryIgnores $control } 'a missing Rider ignore rule'
}
