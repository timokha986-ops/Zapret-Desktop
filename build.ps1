param([switch]$ChecksOnly,[switch]$VisualTest,[switch]$Stage)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
    $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $compiler=Join-Path $fx 'csc.exe'
    $common=@('/nologo','/platform:x64','/codepage:65001','/optimize+','/r:System.IO.Compression.dll','/r:System.ServiceProcess.dll','src\Profiles.cs','src\Engine.cs','src\Traffic.cs','src\Probe.cs')
    & $compiler /target:exe /utf8output /out:tests\Check.exe @common tests\Check.cs
    if($LASTEXITCODE) { throw 'Check build failed' }
    & .\tests\Check.exe
    if($LASTEXITCODE) {throw 'Checks failed'}
    if(!$ChecksOnly) {
        $gui=@("/r:$fx\WPF\PresentationFramework.dll","/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\WindowsBase.dll",'/r:System.Xaml.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/resource:src\Window.xaml,Window.xaml','/win32icon:art\Zapret.ico','/win32manifest:src\app.manifest','src\Desktop.cs')
        if($VisualTest) {
            & $compiler /target:exe /utf8output /out:tests\Visual.exe /main:ZapretDesktop.VisualTest @common @gui tests\Visual.cs
            if($LASTEXITCODE) {throw 'Visual test build failed'}
            & .\tests\Visual.exe
            if($LASTEXITCODE) {throw 'Visual test failed'}
        }
        $dest=if($Stage){'tests\Zapret-next.exe'}else{'Zapret.exe'}
        & $compiler /target:winexe /utf8output "/out:$dest" @common @gui
        if($LASTEXITCODE) {throw 'GUI build failed'}
    }
} finally {Pop-Location}


