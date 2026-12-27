param([switch]$HealthOnly)
$ErrorActionPreference='Stop'
$base=Join-Path $HOME 'AppData\Local\CodexLamp'
$folder=Join-Path $base 'AI-Lamp-2'
$app=Join-Path $folder 'AILamp.exe'
$hook=Join-Path $folder 'AILampHook.exe'
$settings=Join-Path $base 'ai-options.json'
$status=Join-Path $base 'controller.json'
$utf=New-Object Text.UTF8Encoding($false)
function Read-LampStatus {
    for($attempt=0;$attempt -lt 15;$attempt++){
        try {
            $stream=[IO.File]::Open($status,[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
            try {
                $reader=[IO.StreamReader]::new($stream,[Text.Encoding]::UTF8)
                try { return ($reader.ReadToEnd() | ConvertFrom-Json) } finally { $reader.Dispose() }
            } finally { $stream.Dispose() }
        } catch {
            if ($attempt -eq 14) { throw }
            Start-Sleep -Milliseconds 50
        }
    }
}
function Stop-LampTest {
    $p=Get-Process -Name 'AILamp' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $app }
    if($p){
        $exitRequest=Start-Process -FilePath $app -ArgumentList '--quit' -WindowStyle Hidden -PassThru
        if(!$exitRequest.WaitForExit(4000)){throw 'No response to quit command'}
        if(!$p.WaitForExit(6500)){throw 'Tray remained open'}
    }
}
function Start-LampTest {
    $p=Start-Process -FilePath $app -ArgumentList '--tray' -WorkingDirectory $folder -WindowStyle Hidden -PassThru
    for($i=0;$i -lt 35;$i++){
        Start-Sleep -Milliseconds 200
        if($p.HasExited){throw 'Unexpected app exit'}
        $s=Read-LampStatus
        if($s.online -and $s.serialReady -and $s.logReader -eq 'ok' -and $s.dshBridge){return}
    }
    throw 'Startup timeout'
}
function Send-LampExample([string]$kind) {
    $p=New-Object System.Diagnostics.Process
    $p.StartInfo.FileName=$hook
    $p.StartInfo.Arguments="2 $kind"
    $p.StartInfo.UseShellExecute=$false
    $p.StartInfo.CreateNoWindow=$true
    $p.StartInfo.RedirectStandardInput=$true
    $p.StartInfo.RedirectStandardOutput=$true
    $null=$p.Start()
    $p.StandardInput.WriteLine('{"conversationId":"AI-LAMP-LOCAL-CHECK","rootConversationId":"AI-LAMP-LOCAL-CHECK","fullyIdle":true,"terminationReason":"NO_TOOL_CALL"}')
    $p.StandardInput.Close()
    $null=$p.WaitForExit(3000)
    if($p.ExitCode -ne 0){throw 'Event adapter failed'}
    $p.Dispose()
}
if ($HealthOnly){
    $first=Read-LampStatus
    Start-Sleep -Milliseconds 1600
    $after=Read-LampStatus
    if(!$after.online -or !$after.serialReady -or $after.at -le $first.at){throw 'Controller not reporting'}
    $after | ConvertTo-Json -Compress
    return
}
$original=[IO.File]::ReadAllBytes($settings)
$cfg=Get-Content -LiteralPath $settings -Encoding utf8 -Raw | ConvertFrom-Json
if($cfg.Seconds -ne 6 -or $cfg.Mode -ne 0 -or $cfg.CueMode -ne 0 -or $cfg.Dark){throw 'Existing setup changed. Skipping test.'}
$cfg.Silence=$true
$cfg.Notify=$false
$cfg.Muted[2]=$true
$originalHash=(Get-FileHash $settings).Hash
Stop-LampTest
try {
    [IO.File]::WriteAllText($settings,($cfg | ConvertTo-Json -Depth 6 -Compress),$utf)
    Start-LampTest
    $quiet=Get-Content -LiteralPath $settings -Encoding utf8 -Raw | ConvertFrom-Json
    if(!$quiet.Silence -or !$quiet.Muted[2]){throw 'Silent mode not ready'}
    Send-LampExample 'PreInvocation'
    Start-Sleep -Milliseconds 1500
    $before=Read-LampStatus
    if($before.counts[2] -lt 1){throw 'Did not observe synthetic work'}
    Send-LampExample 'Stop'
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $seen=$false
    $last=''
    while($watch.ElapsedMilliseconds -lt 8500){
        $s=Read-LampStatus
        if($last -ne $s.plan) {
            $last=$s.plan
            "$($watch.ElapsedMilliseconds)ms $($s.plan) tasks=$($s.counts -join ',') ready=$($s.serialReady) completed=$($s.completed)"
        }
        if($s.plan -eq 'green-yellow' -and $s.serialReady -and $s.counts[2] -eq 0){$seen=$true}
        if($seen -and $watch.ElapsedMilliseconds -gt 5550 -and $s.plan -in @('working','waiting','error','off')){break}
        Start-Sleep -Milliseconds 100
    }
    if(!$seen -or !$s.serialReady -or $s.plan -eq 'green-yellow' -or $s.completed -le $before.completed){throw 'Unexpected transition'}
    'Muted integration check passed'
} finally {
    Stop-LampTest
    [IO.File]::WriteAllBytes($settings,$original)
    Start-LampTest
    Start-Sleep -Seconds 1
    "Settings byte-for-byte restored: $((Get-FileHash $settings).Hash -eq $originalHash)"
    Read-LampStatus | ConvertTo-Json -Compress
}
