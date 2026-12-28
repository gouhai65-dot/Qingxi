param([string]$Output='QingXi2.exe',[switch]$Preview)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $root=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $compiler=Join-Path $root 'csc.exe'
    $options=@('/target:winexe')
    if($Preview) { $options=@('/target:exe','/main:QingXi.Preview','Preview.cs') }
    & $compiler /nologo /codepage:65001 /optimize+ /platform:x64 /warnaserror+ "/out:$Output" "/lib:$root\WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /win32icon:Light.ico /win32manifest:app.manifest /resource:Main.xaml,Main.xaml /resource:Settings.xaml,Settings.xaml /resource:LICENSE,LICENSE /resource:Light.png,Light.png /resource:EnergyStar-LICENSE.txt,EnergyStar-LICENSE.txt @options Main.cs View.cs Preferences.cs SettingsDialog.cs FollowUp.cs Focus.cs AudioGuard.cs CpuBudget.cs Meter.cs Engine.cs Lease.cs Native.cs Processes.cs
    if ($LASTEXITCODE -ne 0) { throw 'Compilation failed' }
    Get-Item -LiteralPath $Output | Select-Object FullName,Length
} finally { Pop-Location }
