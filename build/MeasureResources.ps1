function Assert-MonitorLimits {
    param([double] $ElapsedSeconds, [long] $PeakBytes, [double] $Seconds, [long] $MaxWorkingBytes)

    if ($ElapsedSeconds -gt $Seconds -or $PeakBytes -gt $MaxWorkingBytes) {
        throw "Verification exceeded its time or observed working-set limit (elapsed $ElapsedSeconds s, observed peak $PeakBytes bytes)."
    }
}

function Invoke-Monitored {
    param([string[]] $Arguments, [double] $Seconds, [long] $MaxWorkingBytes)

    $start = [Diagnostics.ProcessStartInfo]::new('dotnet')
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    foreach ($argument in $Arguments) { [void]$start.ArgumentList.Add($argument) }
    Write-Host ">> dotnet $($Arguments -join ' ')"
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $process = [Diagnostics.Process]::Start($start)
    $sampledPeak = 0L
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        while (!$process.WaitForExit(30)) {
            $process.Refresh()
            if (!$process.HasExited) {
                try { $sampledPeak = [Math]::Max($sampledPeak, $process.WorkingSet64) }
                catch [InvalidOperationException] { if (!$process.HasExited) { throw } }
            }
            Assert-MonitorLimits $watch.Elapsed.TotalSeconds $sampledPeak $Seconds $MaxWorkingBytes
        }

        $watch.Stop()
        if ($process.ExitCode -ne 0) { throw "Verification process exited with code $($process.ExitCode)." }
        Assert-MonitorLimits $watch.Elapsed.TotalSeconds $sampledPeak $Seconds $MaxWorkingBytes
        if (!$stdout.Wait(1000)) { throw 'Verification output did not close after the worker exited.' }
        $lines = @($stdout.Result.TrimEnd() -split '\r?\n')
        $report = $lines[-1] | ConvertFrom-Json -AsHashtable
        $workerPeak = $report['peakWorkingBytes']
        if (($workerPeak -isnot [long] -and $workerPeak -isnot [int]) -or $workerPeak -le 0) {
            throw 'Verification did not report a valid process peak working set.'
        }

        Assert-MonitorLimits $watch.Elapsed.TotalSeconds ([Math]::Max($sampledPeak, $workerPeak)) $Seconds $MaxWorkingBytes
        Write-Host ($lines -join "`n")
        Write-Host "<< External elapsed=$($watch.Elapsed.TotalSeconds.ToString('F3'))s peak sampled working bytes=$sampledPeak worker peak working bytes=$workerPeak"
    }
    finally {
        try {
            if (!$process.HasExited) {
                try { $process.Kill($true) }
                catch [InvalidOperationException] { if (!$process.HasExited) { throw } }
                if (!$process.WaitForExit(5000)) { throw 'Verification did not exit after termination.' }
            }
        }
        finally { $process.Dispose() }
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
