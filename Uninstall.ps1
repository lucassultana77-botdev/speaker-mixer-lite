$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
$scriptPath = $MyInvocation.MyCommand.Path
$localAppData = [Environment]::GetFolderPath('LocalApplicationData')
$programs = [IO.Path]::Combine($localAppData, 'Programs')
$expectedDirectory = [IO.Path]::GetFullPath([IO.Path]::Combine($programs, 'Speaker Mixer Lite'))
if ([IO.Path]::GetDirectoryName($scriptPath) -ne $expectedDirectory) { exit 1 }
if (Get-Process -Name 'Speaker Mixer Lite' -ErrorAction SilentlyContinue) {
    [void][Windows.Forms.MessageBox]::Show('Close Speaker Mixer Lite, then uninstall it again.', 'Speaker Mixer Lite')
    exit 1
}
$shortcut = [IO.Path]::Combine([Environment]::GetFolderPath('Programs'), 'Speaker Mixer Lite.lnk')
$app = [IO.Path]::Combine($expectedDirectory, 'Speaker Mixer Lite.exe')
$license = [IO.Path]::Combine($expectedDirectory, 'LICENSE.txt')
foreach ($file in @($app, $license, $shortcut, $scriptPath)) {
    if ([IO.File]::Exists($file)) { [IO.File]::Delete($file) }
}
[Microsoft.Win32.Registry]::CurrentUser.DeleteSubKey('Software\Microsoft\Windows\CurrentVersion\Uninstall\SpeakerMixerLite', $false)
if ([IO.Directory]::Exists($expectedDirectory) -and [IO.Directory]::GetFileSystemEntries($expectedDirectory).Length -eq 0) {
    [IO.Directory]::Delete($expectedDirectory, $false)
}
