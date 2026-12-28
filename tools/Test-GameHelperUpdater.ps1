# Requires PowerShell 7.6+ and a Release solution build. All writes go to a disposable install.
#Requires -Version 7.6
param([switch]$Live)
$ErrorActionPreference = 'Stop'
$output = Join-Path $PSScriptRoot '../GameHelper/bin/Release/net10.0-windows/win-x64'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path "$output/GameHelper.dll").Path)
$release = $assembly.GetType('GameHelper.Updates.OfficialRelease', $true)
$installer = $assembly.GetType('GameHelper.Updates.UpdateInstaller', $true)
$static = [Reflection.BindingFlags]'Static,NonPublic'
$instance = [Reflection.BindingFlags]'Instance,NonPublic'
$plan = $installer.GetMethod('Plan', $static)
$apply = $installer.GetMethod('Apply', $static)
$verify = $release.GetMethod('Verify', $instance)
$original = [Environment]::CurrentDirectory
$root = [IO.Directory]::CreateTempSubdirectory('gh-update-test-').FullName

function Assert-UpdateRejected([scriptblock]$Action) {
    try { & $Action }
    catch {
        if ($_.Exception.GetBaseException() -is [IO.InvalidDataException]) { return }
        throw
    }
    throw 'Expected InvalidDataException'
}

try {
    [Environment]::CurrentDirectory = $root
    $parse = $release.GetMethod('ParseName', $static)
    foreach ($bad in 'other.zip', 'GameHelper2_v0.0.1.zip', 'GameHelper2_v99.0.0-beta.zip') {
        Assert-UpdateRejected { $parse.Invoke($null, @($bad)) }
    }

    $required = 'GameHelper.exe','GameHelper.dll','Launcher.exe','Launcher.dll','GameHelper.runtimeconfig.json','Launcher.runtimeconfig.json'
    foreach ($name in $required) { [IO.File]::WriteAllText("$root/$name", 'old') }
    [IO.Directory]::CreateDirectory("$root/configs") | Out-Null
    [IO.File]::WriteAllText("$root/configs/core_settings.json", 'user')
    $path = "$root/test.zip"
    $zip = [IO.Compression.ZipFile]::Open($path, 'Create')
    try {
        foreach ($name in ($required + 'new.dll')) {
            $writer = [IO.StreamWriter]::new($zip.CreateEntry("GameHelper/$name").Open())
            $writer.Write('new')
            $writer.Dispose()
        }
    } finally { $zip.Dispose() }

    if ($Live) {
        $asset = $release.GetMethod('Fetch', $static).Invoke($null, @($null)).GetAwaiter().GetResult()
        # Explicit test downloads may use the installed version, which the updater refuses to stage.
        [IO.Directory]::CreateDirectory("$root/Updates") | Out-Null
        $name = "GameHelper2_v$($asset.Version).zip"
        Invoke-WebRequest "https://github.com/Gordin/GameHelper2/releases/download/v$($asset.Version)/$name" -OutFile "$root/Updates/$name"
        $path = (Get-ChildItem "$root/Updates/*.zip").FullName
    } else {
        $asset = [Activator]::CreateInstance($release, @([version]'99.0.0', [long](Get-Item $path).Length, (Get-FileHash $path).Hash))
    }

    # Exercise the real signer using a throwaway encrypted key. Never sign with a developer key.
    $signer = Join-Path $PSScriptRoot 'Sign-GameHelperRelease.ps1'
    $parameters = @{KeyPath="$root/test.pem"; PublicKeys="$root/test.keys"; PasswordFile="$root/pass"}
    [IO.File]::WriteAllText("$root/pass", [guid]::NewGuid().ToString())
    & $signer -Initialize @parameters
    $stem = "$root/GameHelper2_v$($asset.Version)"
    [IO.File]::Copy($path, "$stem.zip")
    & $signer -Zip "$stem.zip" @parameters
    $manifest = [IO.File]::ReadAllBytes("$stem.manifest.json")
    $signature = [IO.File]::ReadAllBytes("$stem.manifest.sig")
    $keys = [IO.File]::ReadAllLines("$root/test.keys")
    $authenticate = $release.GetMethod('Authenticate', $instance)
    $authenticate.Invoke($asset, @($manifest, $signature, $keys))
    function Assert-SignatureRejected($candidate, [string[]]$trusted) {
        try { $authenticate.Invoke($candidate, @($manifest, $signature, $trusted)) }
        catch {
            if ($_.Exception.GetBaseException().GetType().Name -eq 'ReleaseSignatureException') { return }
            throw
        }
        throw 'Expected signature rejection'
    }
    Assert-SignatureRejected $asset @()
    $wrong = [Activator]::CreateInstance($release, @([version]'98.0.0', $asset.Size, $asset.Digest))
    Assert-SignatureRejected $wrong $keys
    $manifest[0] = $manifest[0] -bxor 1
    Assert-SignatureRejected $asset $keys
    $manifest[0] = $manifest[0] -bxor 1
    $signature[0] = $signature[0] -bxor 1
    Assert-SignatureRejected $asset $keys

    $file = [IO.File]::OpenRead($path)
    try {
        $verify.Invoke($asset, @($file))
        $zip = [IO.Compression.ZipArchive]::new($file)
        $files = $plan.Invoke($null, @($zip, $false))
        $added = $files.Keys | Where-Object { $_ -notin $required } | Select-Object -First 1

        # Deny replacement after at least one successful write. The snapshot must undo it.
        $locked = [IO.File]::Open("$root/Launcher.dll", 'Open', 'Read', 'Read')
        try {
            $apply.Invoke($null, @($files, $false))
            throw 'Unexpected success replacing a locked file'
        } catch {
            if ($_.Exception.GetBaseException() -isnot [IO.IOException] -and $_.Exception.GetBaseException() -isnot [UnauthorizedAccessException]) { throw }
        } finally { $locked.Dispose() }
        if ([IO.File]::ReadAllText("$root/GameHelper.exe") -ne 'old' -or [IO.File]::Exists("$root/$added")) { throw 'Rollback failed' }

        $apply.Invoke($null, @($files, $false))
        if (![IO.File]::Exists("$root/$added")) { throw 'Install failed' }
    } finally { $zip.Dispose(); $file.Dispose() }

    $saved = $installer.GetMethod('OpenBackup', $static).Invoke($null, $null)
    $backup = [IO.Compression.ZipArchive]::new($saved)
    try {
        $previous = $plan.Invoke($null, @($backup, $true))
        $apply.Invoke($null, @($previous, $true))
    } finally { $backup.Dispose() }
    if ([IO.File]::ReadAllText("$root/GameHelper.dll") -ne 'old' -or [IO.File]::Exists("$root/$added") -or
        [IO.File]::ReadAllText("$root/configs/core_settings.json") -ne 'user') { throw 'Restore failed' }
    $backupPath = (Get-ChildItem "$root/configs/gh-backup-*.bin").FullName
    [IO.File]::AppendAllText($backupPath, 'bad')
    Assert-UpdateRejected { $installer.GetMethod('OpenBackup', $static).Invoke($null, $null) }
    $installer.GetMethod('Clear', $static).Invoke($null, $null)
    if (Test-Path $backupPath) { throw 'Clear failed' }

    $file = [IO.File]::Open($path, 'Open', 'ReadWrite')
    try {
        $originalByte = $file.ReadByte()
        $file.Position = 0
        $file.WriteByte(0)
        $file.Position = 0
        Assert-UpdateRejected { $verify.Invoke($asset, @($file)) }
        $file.Position = 0
        $file.WriteByte($originalByte)
    } finally { $file.Dispose() }

    $zip = [IO.Compression.ZipFile]::Open($path, 'Update')
    try {
        $zip.CreateEntry('GameHelper/../escape.dll') | Out-Null
        Assert-UpdateRejected { $plan.Invoke($null, @($zip, $false)) }
    } finally { $zip.Dispose() }
    'GameHelper updater tests passed.'
} finally {
    [Environment]::CurrentDirectory = $original
    if ([IO.Path]::GetDirectoryName($root) -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        [IO.Path]::GetFileName($root).StartsWith('gh-update-test-')) {
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
