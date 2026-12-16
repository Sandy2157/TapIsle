# Run with Windows PowerShell 5.1 after windows/TapIsle.Win/build.ps1.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$exe = "$root/dist/TapIsle.exe"
$asm = [Reflection.Assembly]::LoadFrom($exe)
$flags = [Reflection.BindingFlags]'Static,Public,NonPublic'
$form = $asm.GetType('TapIsle.MainForm')
$parser = $form.GetMethod('ParseRelease',$flags)
$json = $asm.GetType('TapIsle.Core.Json').GetMethod('ParseObject',$flags)
$compare = $form.GetMethod('IsNewerVersion',$flags)
if (!$compare.Invoke($null,@("1.0.10","1.0.2")) -or $compare.Invoke($null,@("1.0.1","1.0.2")) -or $compare.Invoke($null,@("1.0.2.0","1.0.2"))) { throw "Version comparison" }
$sha = (Get-FileHash $exe).Hash
$setup = 'TapIsle-v1.0.3-Setup.exe'
$zip = 'TapIsle-v1.0.3.zip'
$prefix = 'https://github.com/Sandy2157/TapIsle/releases/download/v1.0.3/'
function Get-TestMetadata($names) {
    $assets = @(foreach($name in $names) {
        @{ name=$name; browser_download_url=$prefix+$name; digest="sha256:$sha" }
    })
    $text = @{tag_name='v1.0.3';assets=$assets} | ConvertTo-Json -Depth 4 -Compress
    return $json.Invoke($null,@($text.psobject.BaseObject))
}
$data = Get-TestMetadata @('TapIsle-v1.0.3-source.zip','extra.exe',$zip,$setup,'TapIsle-android.apk')
if ($parser.Invoke($null,@($data.psobject.BaseObject,$true)).AssetName -ne $setup -or $parser.Invoke($null,@($data.psobject.BaseObject,$false)).AssetName -ne $zip) { throw "Release selection" }
$data = Get-TestMetadata @('TapIsle-v1.0.3-source.zip','extra.exe')
if ($parser.Invoke($null,@($data.psobject.BaseObject,$false)).AssetName) { throw "Unexpected attachment" }
$data = Get-TestMetadata @($setup)
$data.assets[0].digest=''
if ($parser.Invoke($null,@($data.psobject.BaseObject,$true)).AssetName) { throw "Missing digest" }
$prefix = 'https://example.invalid/'
$data = Get-TestMetadata @($setup)
if ($parser.Invoke($null,@($data.psobject.BaseObject,$true)).AssetName) { throw "Unexpected origin" }
$verify=$asm.GetType('TapIsle.UpdatePromptForm').GetMethod('VerifyDownload',$flags)
if (!$verify.Invoke($null,@($exe,$sha)) -or $verify.Invoke($null,@($exe,('0'*64)))) {throw "Download checksum"}
'OK  Release selection, version comparison and SHA-256'
$origin=$asm.GetType('TapIsle.Core.WebRemoteServer').GetMethod('IsSameOrigin',$flags)
$headers="Host: 192.0.2.5:8888`r`nOrigin: http://"
if (!$origin.Invoke($null,@(($headers+'192.0.2.5:8888'))) -or $origin.Invoke($null,@(($headers+'example.invalid')))) { throw "Browser origin" }
$resolve=$asm.GetType('TapIsle.Core.ActionRunner').GetMethod('ResolveRemoteApp',$flags)
$settings=[Activator]::CreateInstance($asm.GetType('TapIsle.Core.AppSettings'))
$settings.Normalize()
$app=[Activator]::CreateInstance($asm.GetType('TapIsle.Core.AppEntry'))
$app.Label='Demo'
$app.Target='D:\Demo.txt'
$settings.Apps.Add($app)
if ($resolve.Invoke($null,@('Demo',$settings,$false)) -ne $app.Target) {throw 'Saved app'}
if ($resolve.Invoke($null,@('calc',$settings,$true)) -notlike '*\calc.exe') {throw 'Preset'}
foreach($mode in $true,$false) {
    try { $resolve.Invoke($null,@('D:\Unknown.txt',$settings,$mode)); throw 'Unexpected target accepted' }
    catch [System.Management.Automation.MethodInvocationException] {
        if ($_.Exception.GetBaseException() -isnot [InvalidOperationException]) { throw }
    }
}
'OK  Origin, saved app, preset and unknown targets'
if ((Get-FileHash "$root/web/index.html").Hash -ne (Get-FileHash "$root/windows/TapIsle.Win/web/index.html").Hash) {throw 'Web copies differ'}
'OK  Web resource parity'
$safe = $asm.GetType('TapIsle.Core.Protocol').GetMethod('SafeFileName',$flags)
if ($safe.Invoke($null,@('CON.txt')) -ne '_CON.txt' -or $safe.Invoke($null,@('...')) -ne 'file' -or $safe.Invoke($null,@('report.txt')) -ne 'report.txt') {throw 'Receive name'}
'OK  Receive filenames'
