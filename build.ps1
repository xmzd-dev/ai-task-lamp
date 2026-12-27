param([string]$Dependencies = (Join-Path $PSScriptRoot 'deps'))
$ErrorActionPreference = 'Stop'
$src = $PSScriptRoot
$deps = (Resolve-Path -LiteralPath $Dependencies).Path
$work = Join-Path $src ('build\' + [guid]::NewGuid().ToString('N'))
$pkg = Join-Path $work 'package'
$release = Join-Path $src 'release'
$setup = Join-Path $release 'AI-Lamp-Setup.exe'
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$flags = @('/nologo','/codepage:65001','/platform:x64','/optimize+','/r:System.Web.Extensions.dll','/r:System.Xaml.dll',
    "/r:$fw\WPF\PresentationCore.dll","/r:$fw\WPF\PresentationFramework.dll","/r:$fw\WPF\WindowsBase.dll",
    '/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll')
function Build-LampProject {
    & "$fw\csc.exe" @flags @args LampRelease.cs
    if ($LASTEXITCODE -ne 0) { throw 'C# compilation failed' }
}
function Invoke-LampCheck {
    param([string]$Program)
    & $Program @args
    if ($LASTEXITCODE -ne 0) { throw "Check failed: $Program $args" }
}
function Invoke-LampWindowCheck {
    param([string]$Program,[string]$Options)
    $p = Start-Process -FilePath $Program -ArgumentList $Options -WorkingDirectory $work -WindowStyle Hidden -PassThru -Wait
    if ($p.ExitCode -ne 0) { throw "Check failed: $Program $Options" }
}
Push-Location -LiteralPath $src
try {
    foreach ($folder in @('runtime','driver','dsh')) {
        New-Item -ItemType Directory -Path (Join-Path $pkg $folder) | Out-Null
    }
    New-Item -ItemType Directory -Force -Path $release | Out-Null
    # Build only from the manifest, never from an existing installation tree.
    foreach ($entry in (Get-Content '.\dependencies.sha256' -Encoding UTF8)) {
        if ($entry -notmatch '^([0-9A-F]{64})  ((runtime|driver)/[\w.-]+)$') { throw "Invalid entry $entry" }
        $name = $Matches[2]
        $expected = $Matches[1]
        $target = Join-Path $pkg $name
        Copy-Item -LiteralPath (Join-Path $deps $name) -Destination $target
        if ((Get-FileHash -LiteralPath $target).Hash -ne $expected) { throw "Dependency mismatch: $name" }
    }
    $node = Join-Path $pkg 'runtime\node.exe'
    foreach ($path in @($node, "$pkg\driver\CH341SER.CAT")) {
        if ((Get-AuthenticodeSignature -FilePath $path).Status -ne 'Valid') { throw "Signature check failed: $path" }
    }
    Copy-Item -LiteralPath '.\reader.mjs','.\dsh-events.mjs' -Destination "$pkg\runtime"
    $utf8 = [Text.UTF8Encoding]::new($false)
    $bridge = (Get-Content -LiteralPath '.\shared-link.js' -Encoding utf8 -Raw).Replace("`r`n","`n")
    [IO.File]::WriteAllText("$pkg\dsh\shared-link.js",$bridge,$utf8)
    [IO.File]::WriteAllText("$pkg\dsh\package.json",'{"private":true,"type":"module"}',$utf8)
    Copy-Item -LiteralPath '.\LICENSE','.\THIRD-PARTY.md' -Destination $pkg
    $manual = -join [char[]](0x4F7F,0x7528,0x8BF4,0x660E)
    Copy-Item -LiteralPath (Join-Path $src "$manual.txt") -Destination $pkg

    Build-LampProject "/out:$work\MakeIcon.exe" MakeIcon.cs
    Push-Location -LiteralPath $work
    try { Invoke-LampCheck "$work\MakeIcon.exe" } finally { Pop-Location }
    $app = @('Engine.cs','Service.cs','Device.cs','Host.cs','Beacon.cs','Panel.cs','Settings.cs')
    Build-LampProject /target:winexe "/win32icon:$work\logo.ico" "/out:$pkg\AILamp.exe" @app
    Build-LampProject /target:exe "/out:$pkg\AILampHook.exe" Hooks.cs HookClient.cs
    Build-LampProject "/out:$work\Validate.exe" Engine.cs Device.cs Validate.cs
    Build-LampProject /target:exe /main:TestHost "/out:$work\TestHost.exe" @app Hooks.cs Integration.cs
    Push-Location -LiteralPath $work
    try {
        Invoke-LampCheck "$work\Validate.exe"
        Invoke-LampCheck "$work\TestHost.exe"
        Invoke-LampCheck $node --no-warnings "$src\dsh-events.test.mjs"
        Invoke-LampCheck $node --no-warnings "$src\tasks.mjs"
        Invoke-LampWindowCheck "$pkg\AILamp.exe" '--render'
    } finally { Pop-Location }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = Join-Path $work 'payload.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($pkg,$zip,[IO.Compression.CompressionLevel]::Optimal,$false)
    Build-LampProject /target:winexe "/win32icon:$work\logo.ico" "/resource:$zip,payload" "/out:$setup" Setup.cs
    Invoke-LampWindowCheck $setup '--check --quiet'
    $unpacked = Get-ChildItem -LiteralPath $work -Directory -Filter 'verify-*' | Select-Object -First 1
    if (!$unpacked) { throw 'Missing verification directory' }
    foreach ($file in Get-ChildItem -LiteralPath $pkg -Recurse -File) {
        $dest = Join-Path $unpacked.FullName $file.FullName.Substring($pkg.Length+1)
        if ((Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath $dest).Hash) { throw "Mismatch: $dest" }
    }
    $digest = (Get-FileHash -LiteralPath $setup).Hash
    Set-Content -LiteralPath "$setup.sha256" -Encoding ASCII -Value "$digest  AI-Lamp-Setup.exe"
    Write-Output "Verified: $setup ($digest)"
} finally {
    Pop-Location
}
