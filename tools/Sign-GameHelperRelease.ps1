#Requires -Version 7.6
[CmdletBinding()]
param(
    [Parameter(Mandatory, ParameterSetName='Init')][switch]$Initialize,
    [Parameter(Mandatory, ParameterSetName='Sign')][string]$Zip,
    [string]$KeyPath = "$HOME/.gamehelper-signing/release-private.pem",
    [string]$PublicKeys = "$PSScriptRoot/../GameHelper/Updates/ReleaseKeys.txt",
    [string]$BuiltAssembly,
    [string]$PasswordFile
)
$ErrorActionPreference = 'Stop'
$key = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)
$sha = [Security.Cryptography.HashAlgorithmName]::SHA256
$format = [Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation
function Write-NewFile([string]$Path, [byte[]]$Bytes) {
    $stream = [IO.File]::Open($Path, 'CreateNew', 'Write', 'None')
    try { $stream.Write($Bytes) } finally { $stream.Dispose() }
}

try {
    if ($Initialize -and (Test-Path -LiteralPath $KeyPath)) { throw 'Key already exists. Choose a new -KeyPath for rotation.' }
    if (!$Initialize) {
        $Zip = (Resolve-Path -LiteralPath $Zip).Path
        $name = [IO.Path]::GetFileName($Zip)
        if ($name -cnotmatch '^GameHelper2_v([0-9]+\.[0-9]+\.[0-9]+)\.zip$') { throw 'Expected GameHelper2_vX.Y.Z.zip' }
        $version = [version]$Matches[1]
        if ($name -cne "GameHelper2_v$version.zip") { throw 'Invalid version' }
        if ($BuiltAssembly -and [Reflection.AssemblyName]::GetAssemblyName($BuiltAssembly).Version.ToString(3) -ne $version.ToString()) {
            throw 'Tag and GameHelper assembly version differ. Refusing to sign.'
        }
        $base = $Zip.Substring(0, $Zip.Length - 4)
    }

    $password = if ($PasswordFile) {
        [IO.File]::ReadAllText($PasswordFile).TrimEnd([char[]]"`r`n")
    } else {
        Read-Host 'Signing key passphrase' -MaskInput
    }
    if ($Initialize) {
        if ($password.Length -lt 16) { throw 'Use at least 16 characters.' }
        if (!$PasswordFile -and $password -cne (Read-Host 'Confirm passphrase' -MaskInput)) { throw 'Passphrases differ.' }
        $pbe = [Security.Cryptography.PbeParameters]::new([Security.Cryptography.PbeEncryptionAlgorithm]::Aes256Cbc, $sha, 600000)
        $pem = $key.ExportEncryptedPkcs8PrivateKeyPem($password, $pbe)
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($KeyPath))) | Out-Null
        Write-NewFile $KeyPath ([Text.Encoding]::ASCII.GetBytes($pem))
        $public = [Convert]::ToBase64String($key.ExportSubjectPublicKeyInfo())
        [IO.File]::AppendAllText($PublicKeys, "$public`n")
        Write-Host "Created encrypted key at $KeyPath. Review and commit only $PublicKeys."
        return
    }

    $key.ImportFromEncryptedPem([IO.File]::ReadAllText($KeyPath), $password)
    $der = $key.ExportSubjectPublicKeyInfo()
    if ([IO.File]::ReadAllLines($PublicKeys) -cnotcontains [Convert]::ToBase64String($der)) { throw 'Signing key is not trusted by the release build.' }
    $keyId = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($der))
    $file = [IO.File]::OpenRead($Zip)
    try {
        $manifest = [ordered]@{
            product = 'GameHelper2'
            version = $version.ToString()
            channel = 'stable'
            filename = $name
            size = $file.Length
            sha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($file))
            keyId = $keyId
        }
        $bytes = [Text.Encoding]::UTF8.GetBytes(($manifest | ConvertTo-Json -Compress))
        $signature = $key.SignData($bytes, $sha, $format)
        if (!$key.VerifyData($bytes, $signature, $sha, $format)) { throw 'Signature verification failed' }
        [IO.File]::WriteAllBytes("$base.manifest.json", $bytes)
        [IO.File]::WriteAllBytes("$base.manifest.sig", $signature)
        Write-Host "Signed $name with key $keyId"
    } finally { $file.Dispose() }
} finally {
    $password = $null
    $key.Dispose()
}
