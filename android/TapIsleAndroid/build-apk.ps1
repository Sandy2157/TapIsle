param([switch]$Release)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent (Split-Path -Parent $here)
$app = Join-Path $here 'app'
$src = Join-Path $app 'src\main'
$build = Join-Path $here 'build-manual'
$dist = Join-Path $root 'dist'
$libs = Join-Path $here 'libs'
New-Item -ItemType Directory -Force $dist | Out-Null

$sdk = $env:ANDROID_HOME
if (-not $sdk) { $sdk = $env:ANDROID_SDK_ROOT }
if (-not $sdk) { $sdk = Join-Path $env:LOCALAPPDATA 'Android\Sdk' }
if (-not (Test-Path $sdk)) {
    throw "Android SDK not found. Install Android Studio, or run .\install-sdk.ps1, then set ANDROID_HOME. This project never needs ADB."
}

$bt = Join-Path $sdk 'build-tools\36.0.0'
if (-not (Test-Path $bt)) { $bt = Join-Path $sdk 'build-tools\34.0.0' }
if (-not (Test-Path $bt)) {
    $candidate = Get-ChildItem (Join-Path $sdk 'build-tools') -Directory -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending | Select-Object -First 1
    if ($candidate) { $bt = $candidate.FullName }
}
$androidJar = Join-Path $sdk 'platforms\android-34\android.jar'
if (-not (Test-Path $androidJar)) {
    $candidate = Get-ChildItem (Join-Path $sdk 'platforms') -Directory -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending | Select-Object -First 1
    if ($candidate) { $androidJar = Join-Path $candidate.FullName 'android.jar' }
}
if (-not (Test-Path $androidJar)) { throw "android.jar not found under $sdk\platforms" }

$aapt2 = Join-Path $bt 'aapt2.exe'
$d8 = Join-Path $bt 'd8.bat'
$zipalign = Join-Path $bt 'zipalign.exe'
$apksigner = Join-Path $bt 'apksigner.bat'
$zxing = Join-Path $libs 'zxing-core-3.5.3.jar'

$javaHome = $env:JAVA_HOME
if (-not $javaHome -or -not (Test-Path (Join-Path $javaHome 'bin\javac.exe'))) {
    $javaHome = $null
    $javaRoots = @(
        'C:\Program Files\Java',
        'C:\Program Files\Eclipse Adoptium',
        (Join-Path $env:LOCALAPPDATA 'Programs\Eclipse Adoptium')
    )
    foreach ($root in $javaRoots) {
        if (-not (Test-Path $root)) { continue }
        $candidate = Get-ChildItem $root -Directory -ErrorAction SilentlyContinue |
            Where-Object { Test-Path (Join-Path $_.FullName 'bin\javac.exe') } |
            Sort-Object Name -Descending | Select-Object -First 1
        if ($candidate) { $javaHome = $candidate.FullName; break }
    }
    if (-not $javaHome) {
        $javac = Get-Command javac.exe -ErrorAction SilentlyContinue
        if ($javac) { $javaHome = Split-Path -Parent (Split-Path -Parent $javac.Source) }
    }
}
if (-not $javaHome -or -not (Test-Path (Join-Path $javaHome 'bin\javac.exe'))) { throw 'JDK not found. Set JAVA_HOME.' }
$env:JAVA_HOME = $javaHome
$env:Path = (Join-Path $javaHome 'bin') + ';' + $env:Path

if (Test-Path $build) { Remove-Item -Recurse -Force $build }
New-Item -ItemType Directory -Force (Join-Path $build 'classes') | Out-Null
New-Item -ItemType Directory -Force (Join-Path $build 'dex') | Out-Null
New-Item -ItemType Directory -Force (Join-Path $build 'gen') | Out-Null

Write-Host '1/6 compile resources'
& $aapt2 compile --dir (Join-Path $src 'res') -o (Join-Path $build 'res.zip')
if ($LASTEXITCODE -ne 0) { throw 'aapt2 compile failed' }

Write-Host '2/6 link resources'
& $aapt2 link -o (Join-Path $build 'base.apk') -I $androidJar `
    --manifest (Join-Path $src 'AndroidManifest.xml') `
    -R (Join-Path $build 'res.zip') --java (Join-Path $build 'gen') `
    --auto-add-overlay --min-sdk-version 26 --target-sdk-version 34 `
    --version-code 18 --version-name 1.0.2
if ($LASTEXITCODE -ne 0) { throw 'aapt2 link failed' }

Write-Host '3/6 compile Java'
$sources = Get-ChildItem (Join-Path $src 'java') -Recurse -Filter *.java | ForEach-Object { $_.FullName }
$rjava = Join-Path $build 'gen\com\desklink\app\R.java'
if (-not (Test-Path $rjava)) { throw 'R.java was not generated' }
& (Join-Path $javaHome 'bin\javac.exe') -encoding UTF-8 --release 8 -parameters -Xlint:-options `
    -classpath "$androidJar;$zxing" -d (Join-Path $build 'classes') $sources $rjava
if ($LASTEXITCODE -ne 0) { throw 'javac failed' }

Write-Host '4/6 dex'
$classes = Get-ChildItem (Join-Path $build 'classes') -Recurse -Filter *.class | ForEach-Object { $_.FullName }
& $d8 --lib $androidJar --min-api 26 --output (Join-Path $build 'dex') $classes $zxing
if ($LASTEXITCODE -ne 0) { throw 'd8 failed' }

Write-Host '5/6 package and align'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open((Join-Path $build 'base.apk'), 'Update')
try {
    [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $build 'dex\classes.dex'), 'classes.dex') | Out-Null
} finally { $archive.Dispose() }
& $zipalign -f 4 (Join-Path $build 'base.apk') (Join-Path $build 'aligned.apk')
if ($LASTEXITCODE -ne 0) { throw 'zipalign failed' }

Write-Host '6/6 sign'
# Existing releases must keep their original key. Never generate a replacement for it.
$ks = $env:TAPISLE_KEYSTORE
if (!$ks) { $ks = Join-Path $here 'desklink-debug.keystore' }
if ($env:TAPISLE_KEYSTORE -or (Test-Path -LiteralPath $ks) -or $env:TAPISLE_STORE_PASS) {
    if (!(Test-Path -LiteralPath $ks -PathType Leaf)) { throw 'Release keystore not found' }
    $signArgs = @('--ks', $ks)
    if ($env:TAPISLE_STORE_PASS) { $signArgs += @('--ks-pass', 'env:TAPISLE_STORE_PASS') }
    if ($env:TAPISLE_KEY_PASS) { $signArgs += @('--key-pass', 'env:TAPISLE_KEY_PASS') }
    if ($env:TAPISLE_KEY_ALIAS) { $signArgs += @('--ks-key-alias', $env:TAPISLE_KEY_ALIAS) }
} else {
    if ($Release) { throw 'A release keystore is required.' }
    Write-Warning 'Development signing only. Do not publish this APK.'
    $ks = Join-Path $here 'local-dev.keystore'
    if (!(Test-Path -LiteralPath $ks)) {
        & (Join-Path $javaHome 'bin\keytool.exe') -genkeypair -keystore $ks -alias androiddebugkey `
            -storepass android -keypass android -keyalg RSA -keysize 2048 -validity 10000 `
            -dname 'CN=Android Debug,O=Android,C=US'
        if ($LASTEXITCODE -ne 0) { throw 'keytool failed' }
    }
    $signArgs = @('--ks', $ks, '--ks-pass', 'pass:android', '--key-pass', 'pass:android')
}
$signed = Join-Path $build 'signed.apk'
& $apksigner sign @signArgs --out $signed (Join-Path $build 'aligned.apk')
if ($LASTEXITCODE -ne 0) { throw 'apksigner failed' }
$certs = & $apksigner verify --print-certs $signed
if ($LASTEXITCODE -ne 0) { throw 'apksigner verify failed' }
# Public signing certificate for TapIsle v1.0.2 onward. v1.0.1 used another signer.
$expected = 'd75675c1f46fa68e42d74f41d74be5b167f41cb7183fbcc618735ccfebfd0a0a'
$matchesRelease = $certs -contains "Signer #1 certificate SHA-256 digest: $expected"
if (!$matchesRelease -and $Release) { throw 'Certificate mismatch with TapIsle v1.0.2. Release blocked.' }
if (!$matchesRelease) { Write-Warning 'Different signer from TapIsle v1.0.2. Test only.' }
$outputName = if ($matchesRelease) { 'TapIsle-android.apk' } else { 'TapIsle-test.apk' }
$outputApk = Join-Path $dist $outputName
Copy-Item -LiteralPath $signed -Destination $outputApk -Force
Write-Host "APK: $outputApk"
