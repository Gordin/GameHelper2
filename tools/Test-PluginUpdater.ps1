#Requires -Version 7.6
# Run in a fresh pwsh process after building GameOverlay.sln in Release.
# Uses PowerShell's Roslyn to generate disposable plugins. No network or running overlay required.
$ErrorActionPreference = 'Stop'
$output = (Resolve-Path "$PSScriptRoot\..\GameHelper\bin\Release\net10.0-windows\win-x64").Path
$original = [Environment]::CurrentDirectory
$work = [IO.Directory]::CreateTempSubdirectory('gh-plugin-test-')
$flags = [Reflection.BindingFlags]'Static,NonPublic,Public'

function Invoke-PluginMethod([string]$type, [string]$method, [object[]]$arguments) {
    $hostAssembly.GetType("GameHelper.Plugin.$type").GetMethod($method, $flags).Invoke($null, $arguments)
}

function Assert-PluginTest([bool]$condition, [string]$message) {
    if (!$condition) { throw "Failed $message" }
    Write-Output "Passed $message"
}

function Assert-PackageRejected([scriptblock]$action, [string]$message, [string[]]$details = @()) {
    try {
        & $action | Out-Null
    } catch {
        $reason = $_.Exception.GetBaseException()
        if ($reason -isnot [IO.InvalidDataException]) { throw }
        foreach ($detail in $details) {
            if (!$reason.Message.Contains($detail)) { throw "Missing $detail in $($reason.Message)" }
        }
        Write-Output "Passed $message"
        return
    }

    throw "Unexpectedly accepted $message"
}

function New-PluginFixture([string]$version, [string]$enable = '', [string]$compiledFor = '') {
    $directory = Invoke-PluginMethod PluginPackage NewStagingDirectory @()
    $code = @"
using GameHelper.Plugin;
[assembly: System.Reflection.AssemblyVersion("$version.0")]
public sealed class Example : PCore<Settings> {
    public override void OnEnable(bool opened) { $enable }
    public override void OnDisable() {}
    public override void SaveSettings() {}
    public override void DrawUI() {}
    public override void DrawSettings() {}
}
public class Settings : IPSettings {}
"@
    [Microsoft.CodeAnalysis.MetadataReference[]]$references = @(
        [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile([object].Assembly.Location)
        [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile([Reflection.Assembly]::Load('System.Runtime').Location)
        [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile([Reflection.Assembly]::Load('System.Collections').Location)
    )
    $options = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new(
        [Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary)
    if ($compiledFor) {
        # Compile against another GH version with the same API. The real host must supply it at runtime.
        $stub = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText(@"
[assembly: System.Reflection.AssemblyVersion("$compiledFor")]
namespace GameHelper.Plugin {
    public interface IPSettings {}
    public abstract class PCore<T> where T : IPSettings, new() {
        public abstract void OnEnable(bool opened);
        public abstract void OnDisable();
        public abstract void SaveSettings();
        public abstract void DrawUI();
        public abstract void DrawSettings();
    }
}
"@)
        $referenceHost = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create(
            'GameHelper', [Microsoft.CodeAnalysis.SyntaxTree[]]@($stub), $references, $options)
        $references += $referenceHost.ToMetadataReference()
    } else {
        $references += [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($hostAssembly.Location)
    }

    $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($code)
    $compiler = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create(
        'Fixture', [Microsoft.CodeAnalysis.SyntaxTree[]]@($tree), $references, $options)
    $stream = [IO.File]::Create("$directory\Fixture.dll")
    try {
        $result = $compiler.Emit($stream)
        if (!$result.Success) { throw "$($result.Diagnostics)" }
    } finally {
        $stream.Dispose()
    }

    $manifest = @{
        name = 'Fixture'
        version = $version
        gameHelper = @{ min = $hostAssembly.GetName().Version.ToString(3) }
        repository = 'https://github.com/example/Fixture'
    }
    $manifest | ConvertTo-Json | Set-Content "$directory\plugin.json"
    return @{ Directory = $directory; Manifest = (Invoke-PluginMethod PluginManifest Read @($directory)) }
}

function Test-UnsafeEntry([string]$path) {
    $buffer = [IO.MemoryStream]::new()
    $archive = [IO.Compression.ZipArchive]::new($buffer, 'Create', $true)
    $archive.CreateEntry($path).Open().Dispose()
    $archive.Dispose()
    $buffer.Position = 0
    $stage = Invoke-PluginMethod PluginPackage NewStagingDirectory @()
    try {
        Invoke-PluginMethod PluginPackage Extract @($buffer, $stage, $fixture.Manifest)
    } finally {
        $buffer.Dispose()
    }
}

function Test-PluginPackaging {
    # Give the packager its own host directory so it cannot change the developer's runtime files.
    $hostDir = $work.CreateSubdirectory('host').FullName
    foreach ($file in 'GameHelper.dll', 'GameHelper.deps.json', 'GameHelper.runtimeconfig.json', 'GameOffsets.dll') {
        Copy-Item -LiteralPath "$output\$file" -Destination $hostDir
    }

    $project = $work.CreateSubdirectory('Fixture').FullName
    $build = (New-PluginFixture '1.0.0').Directory
    New-Item -ItemType Directory "$build\config", "$build\Localization" | Out-Null
    '{"plugin.description":"Test plugin"}' | Set-Content "$build\Localization\en-US.json"
    'private' | Set-Content "$build\config\settings.json"
    'stale' | Set-Content "$build\stale.txt"
    @(
        "$build\Fixture.dll", 'https://github.com/example/Fixture', '1.0', 'Release',
        'conflict:Another', 'Localization\en-US.json', 'config\settings.json', 'GameOffsets.dll'
    ) | Set-Content "$project\inputs.txt"
    Push-Location $project
    try {
        dotnet "$hostDir\GameHelper.dll" --pack-plugin inputs.txt
        if ($LASTEXITCODE -ne 0) { throw 'Packaging fixture failed.' }
    } finally {
        Pop-Location
    }

    $release = Join-Path $project 'bin\PluginRelease'
    $metadata = Invoke-PluginMethod PluginManifest Read @($release.psobject.BaseObject)
    Assert-PluginTest ($metadata.Version -eq '1.0.0' -and $metadata.Description -eq 'Test plugin' -and $metadata.Conflicts[0] -eq 'Another' -and
        $metadata.GameHelper.Min -eq $hostAssembly.GetName().Version.ToString(3)) 'generated release metadata'
    $stream = [IO.File]::OpenRead("$release\Fixture.zip")
    $unpacked = Invoke-PluginMethod PluginPackage NewStagingDirectory @()
    try {
        Invoke-PluginMethod PluginPackage Extract @($stream, $unpacked, $metadata)
    } finally {
        $stream.Dispose()
    }

    Assert-PluginTest ((Test-Path "$unpacked\Localization\en-US.json") -and
        (Get-ChildItem $unpacked -Recurse -File).Count -eq 3 -and
        (Get-FileHash "$unpacked\plugin.json").Hash -eq (Get-FileHash "$release\plugin.json").Hash) 'release ZIP round trip and file exclusions'

    'min:0.1', 'max:9999.0' | Add-Content "$project\inputs.txt"
    Push-Location $project
    try {
        dotnet "$hostDir\GameHelper.dll" --pack-plugin inputs.txt
        if ($LASTEXITCODE -ne 0) { throw 'Packaging with explicit compatibility bounds failed.' }
    } finally {
        Pop-Location
    }

    $bounded = Invoke-PluginMethod PluginManifest Read @($release.psobject.BaseObject)
    Assert-PluginTest ($bounded.GameHelper.Min -eq '0.1.0' -and $bounded.GameHelper.Max -eq '9999.0.0') 'packager preserves explicit bounds'
}

try {
    [Environment]::CurrentDirectory = $work.FullName
    $work.CreateSubdirectory('Plugins') | Out-Null
    $work.CreateSubdirectory('configs') | Out-Null
    $hostAssembly = [Reflection.Assembly]::LoadFrom("$output\GameHelper.dll")
    $plugins = $hostAssembly.GetType('GameHelper.Plugin.PManager').GetField('Plugins', $flags).GetValue($null)
    $fixture = New-PluginFixture '1.0.0'
    Test-PluginPackaging
    $folder = Join-Path $work.FullName 'Plugins\Fixture'

    foreach ($name in 'Atlas2', 'RADAR', 'nul', '../plugin') {
        Assert-PluginTest (!(Invoke-PluginMethod PluginManifest IsPluginName @($name))) "reserved name $name"
    }

    foreach ($path in 'Fixture/../outside', 'Fixture/config/settings.json', 'Fixture/C:/file', 'Fixture/file:stream') {
        Assert-PackageRejected { Test-UnsafeEntry $path } "unsafe ZIP entry $path"
    }

    $file = Join-Path $fixture.Directory 'plugin.json'
    $originalManifest = Get-Content $file -Raw
    Assert-PluginTest ((Invoke-PluginMethod PluginManifest ParseVersion @('1.2')) -eq [version]'1.2.0') 'two-part tag equals its zero-patch version'
    foreach ($bad in '1', '1.2.0.0', '1.*', '1.2-beta', '01.2') {
        Assert-PackageRejected { Invoke-PluginMethod PluginManifest ParseVersion @($bad) } "invalid version $bad"
    }

    $short = $originalManifest | ConvertFrom-Json
    $short.version = '1.0'
    $short.gameHelper = @{ min = '0.1'; max = '9999.0' }
    $short | ConvertTo-Json | Set-Content $file
    $shortManifest = Invoke-PluginMethod PluginManifest Read @($fixture.Directory)
    $short.version = '1.0.0'
    $short.gameHelper = @{ min = '0.1.0'; max = '9999.0.0' }
    $short | ConvertTo-Json | Set-Content $file
    Invoke-PluginMethod PluginPackage Validate @($fixture.Directory, $shortManifest)
    Assert-PluginTest ($shortManifest.Version -eq '1.0.0') 'short release manifest matches three-part ZIP and DLL'
    $short.version = '1.1'
    $short | ConvertTo-Json | Set-Content $file
    $bumped = Invoke-PluginMethod PluginManifest Read @($fixture.Directory)
    Assert-PackageRejected { Invoke-PluginMethod PluginPackage Validate @($fixture.Directory, $bumped) } 'manifest-only version bump' @('1.0.0', '1.1.0')

    foreach ($target in @(@{ min = '9999.0.0' }, @{ max = '0.0.1' }, @{ min = '3.*' },
                         @{ min = '3.0.8'; max = '3.0.7' }, @{ max = '3.*' })) {
        $modified = $originalManifest | ConvertFrom-Json
        $modified.gameHelper = $target
        $modified | ConvertTo-Json | Set-Content $file
        Assert-PackageRejected {
            $invalid = Invoke-PluginMethod PluginManifest Read @($fixture.Directory)
            Invoke-PluginMethod PManager Install @($invalid, $fixture.Directory, $null)
        } "invalid or excluded range $($target | ConvertTo-Json -Compress)"
    }

    $current = $hostAssembly.GetName().Version.ToString(3)
    foreach ($target in @($null, @{}, @{ min = '0.0.1' }, @{ min = '0.0.1'; max = '' },
                         @{ min = $current; max = $current }, @{ max = $current })) {
        $modified = $originalManifest | ConvertFrom-Json
        $modified.gameHelper = $target
        $modified | ConvertTo-Json | Set-Content $file
        $allowed = Invoke-PluginMethod PluginManifest Read @($fixture.Directory)
        Invoke-PluginMethod PluginPackage Validate @($fixture.Directory, $allowed)
        Assert-PluginTest ($null -ne $allowed) "accepted range $($target | ConvertTo-Json -Compress)"
    }

    $originalManifest | Set-Content $file
    $wrongVersion = New-PluginFixture '1.0.1'
    Copy-Item -LiteralPath $file -Destination $wrongVersion.Directory
    Assert-PackageRejected {
        Invoke-PluginMethod PluginPackage Validate @($wrongVersion.Directory, $fixture.Manifest)
    } 'plugin DLL version must still match plugin.json' @('1.0.1', '1.0.0')

    $fixture = New-PluginFixture '1.0.0' -compiledFor '3.0.10.0'
    $info = Invoke-PluginMethod PManager Install @($fixture.Manifest, $fixture.Directory, $null)
    Assert-PluginTest ($info.GameHelperVersion -eq [version]'3.0.10.0') 'load a newer DLL reference when the manifest allows this host'
    $disk = Invoke-PluginMethod PManager InstalledAssembly @('Fixture', $fixture.Manifest.Repository)
    Assert-PluginTest ($disk.GameHelperVersion -eq $info.GameHelperVersion) 'installed and loaded DLL report the same compile-time version'
    $unknown = Invoke-PluginMethod PluginAssemblyInfo Read @("$output\GameOffsets.dll")
    Assert-PluginTest ($null -eq $unknown.GameHelperVersion) 'missing GameHelper reference remains unknown'
    Assert-PluginTest ($plugins.Count -eq 1 -and !$plugins[0].Metadata.Enable) 'installation starts disabled'
    [IO.File]::Open("$folder\Fixture.dll", 'Open', 'ReadWrite', 'None').Dispose()
    Invoke-PluginMethod PManager SetPluginEnabled @($plugins[0], $true)
    New-Item -ItemType Directory "$folder\config" | Out-Null
    'saved' | Set-Content "$folder\config\data.txt"
    'old' | Set-Content "$folder\stale.txt"

    $fixture = New-PluginFixture '1.0.1' 'throw new System.Exception("fixture failure");'
    $failed = $false
    try {
        Invoke-PluginMethod PManager Install @($fixture.Manifest, $fixture.Directory, [version]'1.0.0')
    } catch {
        if ($_.Exception.GetBaseException().Message -ne 'fixture failure') { throw }
        $failed = $true
    }

    Assert-PluginTest ($failed -and $plugins[0].Metadata.Enable -and (Test-Path "$folder\stale.txt") -and
        $plugins[0].Plugin.GetType().Assembly.GetName().Version.ToString(3) -eq '1.0.0') 'rollback after failed enable'
    $fixture = New-PluginFixture '1.0.2' -compiledFor '1.2.3.0'
    $info = Invoke-PluginMethod PManager Install @($fixture.Manifest, $fixture.Directory, [version]'1.0.0')
    Assert-PluginTest ($info.GameHelperVersion -eq [version]'1.2.3.0') 'update to an older DLL reference within the declared range'
    Assert-PluginTest ($plugins[0].Metadata.Enable -and !(Test-Path "$folder\stale.txt") -and
        (Get-Content "$folder\config\data.txt") -eq 'saved') 'enabled update preserves config and removes stale assets'

    $installedManifest = Get-Content "$folder\plugin.json" -Raw | ConvertFrom-Json
    $installedManifest.gameHelper = @{ min = '1.2.3' }
    $installedManifest | ConvertTo-Json | Set-Content "$folder\plugin.json"
    $count = Invoke-PluginMethod PManager ReloadAllPlugins @()
    Assert-PluginTest ($count -eq 1 -and $plugins[0].Metadata.Enable) 'reload keeps an older enabled plugin with no upper bound'
    $installedManifest.gameHelper.max = '1.2.9'
    $installedManifest | ConvertTo-Json | Set-Content "$folder\plugin.json"
    $count = Invoke-PluginMethod PManager ReloadAllPlugins @()
    Assert-PluginTest ($count -eq 0) 'reload skips an explicitly incompatible plugin'
} finally {
    [Environment]::CurrentDirectory = $original
    if ($work.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        $work.Name.StartsWith('gh-plugin-test-')) {
        Remove-Item -LiteralPath $work.FullName -Recurse -Force
    }
}
