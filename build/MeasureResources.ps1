function Invoke-Monitored {
    param([string[]] $Arguments, [int] $Seconds, [long] $MaxWorkingBytes)

    $start = [Diagnostics.ProcessStartInfo]::new('dotnet')
    $start.UseShellExecute = $false
    foreach ($argument in $Arguments) { [void]$start.ArgumentList.Add($argument) }
    Write-Host ">> dotnet $($Arguments -join ' ')"
    $process = [Diagnostics.Process]::Start($start)
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $peak = 0L
    try {
        while (!$process.WaitForExit(30)) {
            $process.Refresh()
            if (!$process.HasExited) { $peak = [Math]::Max($peak, $process.WorkingSet64) }
            if ($watch.Elapsed.TotalSeconds -gt $Seconds -or $peak -gt $MaxWorkingBytes) {
                throw 'Verification exceeded its external timeout or working-set ceiling.'
            }
        }
        if ($process.ExitCode -ne 0) { throw "Verification process exited with code $($process.ExitCode)." }
        Write-Host "<< External elapsed=$($watch.Elapsed.TotalSeconds.ToString('F3'))s peak sampled working bytes=$peak"
    }
    finally {
        if (!$process.HasExited) { $process.Kill($true); $process.WaitForExit() }
        $process.Dispose()
    }
}

function Measure-Resources {
    param([string] $Root, [string] $Scratch, [string] $Program)

    if (!$IsLinux -or [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64') {
        throw 'The reference resource gate requires Linux x64.'
    }

    $asset = 'libjpeg-turbo-official_3.2.1_amd64.deb'
    $archive = Join-Path $Scratch $asset
    Invoke-WebRequest -Uri "https://github.com/libjpeg-turbo/libjpeg-turbo/releases/download/3.2.1/$asset" -OutFile $archive
    if ((Get-FileHash -LiteralPath $archive).Hash -ne '21c7af6e505386dda0fa05e9eab5a8d288947f2e09ade8d7a48ff393ed08182d') {
        throw 'The native oracle archive failed SHA-256 verification.'
    }

    $expanded = Join-Path $Scratch 'native-oracle'
    Invoke-Checked dpkg-deb @('-x', $archive, $expanded)
    $native = Join-Path $expanded 'opt/libjpeg-turbo'
    $cjpeg = Join-Path $native 'bin/cjpeg'
    $jpegtran = Join-Path $native 'bin/jpegtran'
    $workloads = Join-Path $Scratch 'workloads'
    $oldLibraryPath = $env:LD_LIBRARY_PATH
    try {
        $env:LD_LIBRARY_PATH = Join-Path $native 'lib64'
        Invoke-Checked python3 @((Join-Path $Root 'tests/GenerateFixtures.py'), $cjpeg, $jpegtran, '--workloads', $workloads)
        foreach ($name in 'noisy444', 'progressive420') {
            $inputFile = Join-Path $workloads "$name.jpg"
            $outputFile = Join-Path $workloads "$name-oracle.jpg"
            Invoke-Checked $jpegtran @('-copy', 'none', '-perfect', '-optimize', '-rotate', '90', '-outfile', $outputFile, $inputFile)
            $hash = (Get-FileHash -LiteralPath $outputFile).Hash
            Write-Host "$name input SHA-256 $((Get-FileHash -LiteralPath $inputFile).Hash) oracle SHA-256 $hash"
            Invoke-Monitored @($Program, 'resource', $inputFile, $hash) 10 (512MB)
        }
    }
    finally {
        $env:LD_LIBRARY_PATH = $oldLibraryPath
    }
}
