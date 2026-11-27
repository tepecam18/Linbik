param([Parameter(Mandatory)][string]$Executable)

$ErrorActionPreference = 'Stop'
$address = 'http://127.0.0.1:38217'
$start = @{ FilePath = (Resolve-Path -LiteralPath $Executable).Path; ArgumentList = '--urls', $address; PassThru = $true }
if ($IsWindows) { $start.WindowStyle = 'Hidden' }
$process = Start-Process @start

try {
    for ($i = 0; $i -lt 30; $i++) {
        if ($process.HasExited) { throw "Smoke app exited with code $($process.ExitCode)." }
        try {
            $null = Invoke-WebRequest "$address/echo" -NoProxy -SkipHttpErrorCheck -TimeoutSec 1
            break
        } catch {
            if ($i -eq 29) { throw }
            Start-Sleep -Milliseconds 200
        }
    }

    $request = @{ Uri = "$address/echo"; Method = 'POST'; ContentType = 'application/json'; NoProxy = $true; SkipHttpErrorCheck = $true; TimeoutSec = 5 }
    $self = @{ 'Linbik-Flow' = 'Self' }
    foreach ($case in @(
        @{ Headers = $self; Body = '{"text":"hello"}'; Status = 200; Title = $null }
        @{ Headers = $self; Body = '{"text":""}'; Status = 400; Title = 'validation_failed' }
        @{ Headers = $self; Body = '{'; Status = 400; Title = 'INVALID_REQUEST_BODY' }
        @{ Headers = @{}; Body = '{"text":"hello"}'; Status = 401; Title = 'unauthorized' }
    )) {
        $response = Invoke-WebRequest @request -Headers $case.Headers -Body $case.Body
        $json = $response.Content | ConvertFrom-Json
        if ($response.StatusCode -ne $case.Status -or $json.friendlyMessage.title -ne $case.Title -or
            $json.isSuccess -ne ($case.Status -eq 200) -or ($case.Status -eq 200 -and $json.data.text -ne 'hello')) {
            throw "Expected HTTP $($case.Status) ($($case.Title)). Got HTTP $($response.StatusCode): $($response.Content)"
        }
        Write-Host "Verified HTTP $($case.Status) for $($case.Body) $($case.Title)"
    }
} finally {
    if (!$process.HasExited) { Stop-Process -Id $process.Id }
    $process.Dispose()
}
