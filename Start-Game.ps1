$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$runtimePath = Join-Path $PSScriptRoot '.runtime'
New-Item -ItemType Directory -Force -Path $runtimePath | Out-Null
$serverProcess = $null
$tunnelProcess = $null
# Any player build in Build/ (Build Profiles names the exe after the file name you pick).
$gameExe = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'Build') -Filter '*.exe' -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -ne 'UnityCrashHandler64.exe' } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (!$gameExe) { throw 'No game in Build/. Build the Unity project into the Build folder first.' }
try {
    if (Get-NetTCPConnection -LocalPort 8765 -State Listen -ErrorAction SilentlyContinue) {
        throw 'Port 8765 is in use. Close the previous game/server before starting.'
    }
    Write-Host 'Starting phone controller server...'
    $serverProcess = Start-Process -FilePath (Get-Command node.exe).Source -ArgumentList 'server.js' -WorkingDirectory (Join-Path $PSScriptRoot 'Server') -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $runtimePath 'server.log') -RedirectStandardError (Join-Path $runtimePath 'server-error.log')
    $ready = $false
    for ($i = 0; $i -lt 40; $i++) {
        try { $ready = (Invoke-RestMethod http://127.0.0.1:8765/health).ok } catch {}
        if ($ready) { break }
        Start-Sleep -Milliseconds 250
    }
    if (!$ready) { throw 'Server did not start. See .runtime/server-error.log.' }
    Write-Host 'Preparing HTTPS connection for your phone...'
    $publicUrl = $null
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        $tunnelLog = Join-Path $runtimePath "tunnel-$attempt.log"
        $tunnelProcess = Start-Process -FilePath (Join-Path $PSScriptRoot '.tools/cloudflared.exe') -ArgumentList 'tunnel --url http://127.0.0.1:8765 --protocol http2 --no-autoupdate' -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $runtimePath "tunnel-output-$attempt.log") -RedirectStandardError $tunnelLog
        $candidateUrl = $null
        for ($i = 0; $i -lt 120; $i++) {
            $logText = Get-Content -LiteralPath $tunnelLog -Raw -ErrorAction SilentlyContinue
            if (![string]::IsNullOrEmpty($logText)) {
                $match = [regex]::Match($logText, 'https://[a-z0-9-]+\.trycloudflare\.com')
                if ($match.Success) { $candidateUrl = $match.Value; break }
            }
            if ($tunnelProcess.HasExited) { break }
            Start-Sleep -Milliseconds 500
        }
        if ($candidateUrl) {
            Write-Host "Checking phone URL (attempt $attempt)..."
            # A new Quick Tunnel can take time to appear in DNS and at the edge.
            for ($i = 0; $i -lt 45; $i++) {
                try {
                    if ((Invoke-RestMethod "$candidateUrl/health" -TimeoutSec 3).ok) {
                        $publicUrl = $candidateUrl
                        break
                    }
                } catch {}
                Start-Sleep -Seconds 2
            }
        }
        if ($publicUrl) { break }
        if (!$tunnelProcess.HasExited) { Stop-Process -Id $tunnelProcess.Id }
        $logText = Get-Content -LiteralPath $tunnelLog -Raw -ErrorAction SilentlyContinue
        if ($logText -match 'status 429') {
            # Cloudflare limits how often quick tunnels can be created; asking again at once fails too.
            Write-Host 'Cloudflare is limiting new tunnels. Waiting 60 seconds before trying again...'
            Start-Sleep -Seconds 60
        } else {
            Write-Host 'URL not reachable yet. Creating another HTTPS connection...'
        }
    }
    if (!$publicUrl) { throw 'HTTPS URL could not be reached. Check .runtime/tunnel-*.log and your network DNS.' }
    [IO.File]::WriteAllText((Join-Path $runtimePath 'public-url.txt'), $publicUrl)
    Write-Host "Phone connection: $publicUrl"
    Write-Host 'Scan the QR code in the game, allow sensors, then recenter.'
    Write-Host 'Close the game window to stop the server and HTTPS tunnel.'
    $gameProcess = Start-Process -FilePath $gameExe.FullName -PassThru
    $gameProcess.WaitForExit()
} finally {
    if ($tunnelProcess -and !$tunnelProcess.HasExited) { Stop-Process -Id $tunnelProcess.Id }
    if ($serverProcess -and !$serverProcess.HasExited) { Stop-Process -Id $serverProcess.Id }
}
