param(
    [string] $References,
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $References) {
    $programFiles = [Environment]::GetEnvironmentVariable('ProgramFiles(x86)')
    if (-not $programFiles) { $programFiles = $env:ProgramFiles }
    $References = Join-Path $programFiles 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.0'
}
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $project 'dist' }
if (-not (Test-Path -LiteralPath (Join-Path $References 'mscorlib.dll'))) {
    throw 'Supply the .NET Framework 4.0 reference directory with -References. See README.md.'
}

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'The .NET Framework C# compiler could not be found.' }
$null = New-Item -ItemType Directory -Force -Path $OutputDirectory
$output = (Resolve-Path -LiteralPath $OutputDirectory).Path
$manifest = Join-Path $project 'UserApp.manifest'
$app = Join-Path $output 'Speaker Mixer Lite.exe'
$setup = Join-Path $output 'Speaker Mixer Lite Setup.exe'
$uninstall = Join-Path $output 'Uninstall.exe'
$license = Join-Path $project 'LICENSE'

$framework = @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll') |
    ForEach-Object { '/reference:' + (Join-Path $References $_) }
$appSources = @('AssemblyInfo.cs', 'App.cs', 'Audio.cs', 'Spectrum.cs', 'WindowsSpeakerIcon.cs') |
    ForEach-Object { Join-Path $project $_ }
$setupSources = @('AssemblyInfo.cs', 'Install.cs', 'InstallationPaths.cs', 'WindowsSpeakerIcon.cs') |
    ForEach-Object { Join-Path $project $_ }
$uninstallSources = @('AssemblyInfo.cs', 'Uninstall.cs', 'InstallationPaths.cs') |
    ForEach-Object { Join-Path $project $_ }
$common = @('/nologo', '/noconfig', '/nostdlib+', '/target:winexe', '/platform:anycpu',
    '/optimize+', '/langversion:4', '/utf8output', "/win32manifest:$manifest")

& $compiler $common $framework "/out:$app" "/resource:$license,License" $appSources
if ($LASTEXITCODE -ne 0) { throw 'Application compilation failed.' }

$binder = Join-Path $References 'Microsoft.CSharp.dll'
& $compiler $common $framework "/out:$uninstall" $uninstallSources
if ($LASTEXITCODE -ne 0) { throw 'Uninstaller compilation failed.' }

& $compiler $common $framework "/reference:$binder" "/out:$setup" "/resource:$app,Application" "/resource:$uninstall,Uninstaller" "/resource:$license,License" $setupSources
if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }

Get-Item -LiteralPath $app,$setup
