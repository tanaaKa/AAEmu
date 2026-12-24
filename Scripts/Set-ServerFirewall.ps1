#Requires -RunAsAdministrator

# Blocks all incoming connections except the ports listed below.
# Run it again after changing the lists.

$AllowTcp = @(
    1237   # AAEmu login
    1239   # AAEmu game
    1250   # AAEmu stream
    7777   # Copied from the hosting firewall
    27015  # Copied from the hosting firewall
)

$AllowUdp = @(
    7777   # Copied from the hosting firewall
)

# Minutes before the old firewall comes back if you do not confirm.
$UndoMinutes = 5

# ---------------------------------------------------------------------------

$ErrorActionPreference = 'Stop'
$group = 'Server Firewall Script'
$undoTask = 'Undo Server Firewall Script'
$coreNetworking = '@FirewallAPI.dll,-25000'

# The current Remote Desktop port is always allowed.
$rdpKey = 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations\RDP-Tcp'
$rdpPort = (Get-ItemProperty $rdpKey).PortNumber
$tcpPorts = @($AllowTcp) + $rdpPort | Sort-Object -Unique
$udpPorts = @($AllowUdp) + $rdpPort | Sort-Object -Unique

# Save the current firewall before touching anything.
$backupDir = Join-Path $env:ProgramData 'ServerFirewall'
New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
$backup = Join-Path $backupDir "firewall-$(Get-Date -Format 'yyyyMMdd-HHmmss').wfw"
netsh advfirewall export "$backup" | Out-Null
if (-not (Test-Path $backup)) {
    throw 'The firewall backup failed. Nothing was changed.'
}
Write-Host "Backup saved to $backup"

# Windows restores the backup by itself if this script locks you out.
$deadline = (Get-Date).AddMinutes($UndoMinutes)
$task = @{
    TaskName  = $undoTask
    Action    = New-ScheduledTaskAction -Execute 'netsh.exe' -Argument "advfirewall import `"$backup`""
    Trigger   = New-ScheduledTaskTrigger -Once -At $deadline
    Principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
    Settings  = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable
}
Register-ScheduledTask @task -Force | Out-Null

# Replace the rules from the last run.
Get-NetFirewallRule -Group $group -ErrorAction SilentlyContinue | Remove-NetFirewallRule
New-NetFirewallRule -DisplayName 'Server allowed TCP ports' -Group $group -Direction Inbound -Action Allow `
    -Protocol TCP -LocalPort $tcpPorts -Profile Any | Out-Null
New-NetFirewallRule -DisplayName 'Server allowed UDP ports' -Group $group -Direction Inbound -Action Allow `
    -Protocol UDP -LocalPort $udpPorts -Profile Any | Out-Null

# Other allow rules would keep their ports open. Core Networking stays on because Windows needs it.
$otherRules = @(Get-NetFirewallRule -Direction Inbound -Action Allow -Enabled True -ErrorAction SilentlyContinue |
    Where-Object { $_.Group -ne $group -and $_.Group -ne $coreNetworking })
if ($otherRules.Count -gt 0) {
    $otherRules | Disable-NetFirewallRule
}

# The popup for new programs is turned off because clicking Allow opens every port that program uses.
Set-NetFirewallProfile -All -Enabled True -DefaultInboundAction Block -DefaultOutboundAction Allow `
    -AllowInboundRules True -NotifyOnListen False

Write-Host ''
Write-Host "Allowed TCP: $($tcpPorts -join ', ')" -ForegroundColor Green
Write-Host "Allowed UDP: $($udpPorts -join ', ')" -ForegroundColor Green
Write-Host "Turned off $($otherRules.Count) other allow rules."

$blockRules = @(Get-NetFirewallRule -Direction Inbound -Action Block -Enabled True -ErrorAction SilentlyContinue)
if ($blockRules.Count -gt 0) {
    Write-Host ''
    Write-Host 'These block rules beat the allowed ports. Remove any that name your servers:' -ForegroundColor Yellow
    $blockRules | ForEach-Object { Write-Host "  $($_.DisplayName)" }
}

Write-Host ''
Write-Host 'Open a NEW Remote Desktop connection now to check that you can still get in.' -ForegroundColor Yellow
Write-Host "The old firewall comes back at $($deadline.ToString('HH:mm:ss')) unless you confirm."
$answer = Read-Host 'Type KEEP to keep the new firewall, or anything else to undo it'

if ((Get-Date) -ge $deadline) {
    Write-Host 'Too late, the old firewall is already back. Run the script again.' -ForegroundColor Red
}
elseif ($answer -eq 'KEEP') {
    Unregister-ScheduledTask -TaskName $undoTask -Confirm:$false
    Write-Host 'Done, the new firewall is permanent.' -ForegroundColor Green
    Write-Host "To undo it later, run: netsh advfirewall import `"$backup`""
}
else {
    netsh advfirewall import "$backup" | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "The undo failed. Windows tries again at $($deadline.ToString('HH:mm:ss'))."
    }
    Unregister-ScheduledTask -TaskName $undoTask -Confirm:$false
    Write-Host 'The old firewall is back.'
}
