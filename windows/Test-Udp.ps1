[CmdletBinding()]
param([string]$Server='stun.l.google.com', [int]$Port=19302)
$ErrorActionPreference='Stop'
# STUN binding exchange through ordinary Windows UDP, with no explicit proxy.
$destination=[Net.Dns]::GetHostAddresses($Server) | Where-Object {
    $_.AddressFamily -eq [Net.Sockets.AddressFamily]::InterNetwork
} | Select-Object -First 1
if(-not $destination){throw 'STUN hostname did not resolve to IPv4.'}
[byte[]]$request=New-Object byte[] 20
$request[0]=0; $request[1]=1
$request[4]=0x21; $request[5]=0x12; $request[6]=0xa4; $request[7]=0x42
$random=[Security.Cryptography.RandomNumberGenerator]::Create()
[byte[]]$transaction=New-Object byte[] 12
$random.GetBytes($transaction); $random.Dispose()
[Array]::Copy($transaction,0,$request,8,12)
$udp=[Net.Sockets.UdpClient]::new()
try {
    $udp.Client.ReceiveTimeout=5000
    $udp.Connect($destination,$Port)
    $timer=[Diagnostics.Stopwatch]::StartNew()
    [void]$udp.Send($request,$request.Length)
    $remote=[Net.IPEndPoint]::new([Net.IPAddress]::Any,0)
    [byte[]]$reply=$udp.Receive([ref]$remote)
    $timer.Stop()
    if($reply.Length -lt 20 -or $reply[0] -ne 1 -or $reply[1] -ne 1){throw 'Unexpected STUN response.'}
    for($index=4;$index -lt 20;$index++){
        if($reply[$index] -ne $request[$index]){throw 'STUN transaction mismatch.'}
    }
    Write-Output ('PASS ordinary Windows UDP/STUN: {0:N1} ms, {1} bytes' -f $timer.Elapsed.TotalMilliseconds,$reply.Length)
} finally {$udp.Dispose()}
