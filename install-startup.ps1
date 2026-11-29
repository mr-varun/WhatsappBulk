# Adds the WhatsappBulk Connector to Windows start-up (current user). Used by Install.cmd.
param([string]$Lnk = (Join-Path ([Environment]::GetFolderPath('Startup')) 'WhatsappBulk Connector.lnk'))
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$s = (New-Object -ComObject WScript.Shell).CreateShortcut($Lnk)
$s.TargetPath = Join-Path $env:WINDIR 'System32\wscript.exe'
$s.Arguments = '"' + (Join-Path $dir 'start-hidden.vbs') + '"'
$s.WorkingDirectory = $dir
$s.Description = 'WhatsappBulk Connector'
$s.Save()
Write-Output $Lnk
