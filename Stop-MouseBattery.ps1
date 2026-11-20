$names = @('MouseBattery','MouseBatteryBar','MouseBatteryBadge','MouseBatteryTray','MouseBatteryTaskbar','MouseBatteryTaskbarFixed','MouseBatteryEmbedded','MouseBatteryEmbedded.new')
Get-Process -Name $names -ErrorAction SilentlyContinue | Stop-Process
Write-Host 'All mouse battery tools have been closed.'
