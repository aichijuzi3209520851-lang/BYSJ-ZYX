# Read-only snapshot for Windows PowerShell 5.1 or PowerShell 7 on Windows.
# No socket or serial port is opened. Override port numbers for a custom installation.
[CmdletBinding()]
param(
    [ValidateRange(1, 65535)][int]$MqttPort = 1883,
    [ValidateRange(1, 65535)][int]$WebSocketPort = 8083,
    [ValidateRange(1, 65535)][int]$DashboardPort = 18083,
    [ValidateRange(1, 65535)][int]$VcomPort = 8234
)

$serialState = 'OK'
$serialError = $null
try {
    $serialPorts = @([System.IO.Ports.SerialPort]::GetPortNames() | Sort-Object -Unique)
} catch {
    $serialState = 'Unknown'
    $serialError = $_.Exception.Message
    $serialPorts = @()
}

$listenerError = $null
try {
    $listeners = @(Get-NetTCPConnection -State Listen -ErrorAction Stop)
} catch {
    $listenerError = $_.Exception.Message
    $listeners = @()
}

$roles = [ordered]@{
    MqttTcp = $MqttPort
    MqttWebSocket = $WebSocketPort
    Dashboard = $DashboardPort
    VcomBridge = $VcomPort
}
$portRows = foreach ($role in $roles.Keys) {
    $port = $roles[$role]
    $sockets = @($listeners | Where-Object LocalPort -eq $port)
    $state = if ($listenerError) { 'Unknown' } elseif ($sockets.Count) { 'Listening' } else { 'NotListening' }
    $owners = foreach ($socket in $sockets) {
        $owner = Get-Process -Id $socket.OwningProcess -ErrorAction SilentlyContinue
        [pscustomobject]@{
            Address = $socket.LocalAddress
            PID = $socket.OwningProcess
            Process = $owner.ProcessName
        }
    }
    [pscustomobject]@{ Role = $role; Port = $port; State = $state; Owners = @($owners | Where-Object { $_ }) }
}

[pscustomobject]@{
    SampleTime = [DateTimeOffset]::Now.ToString('o')
    SerialQuery = $serialState
    SerialError = $serialError
    SerialPorts = $serialPorts
    ListenerError = $listenerError
    Listeners = @($portRows)
} | ConvertTo-Json -Depth 5
