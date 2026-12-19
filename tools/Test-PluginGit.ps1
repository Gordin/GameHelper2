#Requires -Version 7.6
# Run in a fresh pwsh after building GameOverlay.sln. All remotes are local fixtures.
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [string]$BuildRoot = "$PSScriptRoot\.."
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$work = [IO.Directory]::CreateTempSubdirectory('gh-git-test-')
$original = [Environment]::CurrentDirectory
$base = [AppContext]::BaseDirectory
$globalConfig = $env:GIT_CONFIG_GLOBAL
$protocols = $env:GIT_ALLOW_PROTOCOL
$static = [Reflection.BindingFlags]'Static,NonPublic,Public'
$instance = [Reflection.BindingFlags]'Instance,NonPublic,Public'

function Assert-GitTest([bool]$condition, [string]$test) {
    if (!$condition) { throw "Failed $test" }
    Write-Output "Passed $test"
}

function Get-GitProperty($object, [string]$name) {
    $object.GetType().GetProperty($name, $instance).GetValue($object)
}

function Invoke-GitUpdate([string]$action) {
    if ($action -eq 'Fetch') {
        $type.GetMethod('Check', $instance).Invoke($source, @())
    } else {
        $type.GetMethod('StartGit', $instance).Invoke($source, @([Enum]::Parse($operation, $action)))
    }

    $task = $type.GetField('gitTask', $instance).GetValue($source)
    if (!$task) { throw "$action did not start" }
    try { $task.GetAwaiter().GetResult() | Out-Null } catch { } # Poll handles faults on the render thread.
    $type.GetMethod('Poll', $instance).Invoke($source, @())
    if (Get-GitProperty $source 'Busy') { throw "$action did not finish" }
}

function Invoke-ProjectDiscovery([switch]$checkAll) {
    $service.GetMethod('DiscoverProjects', $static).Invoke($null, @())
    if ($checkAll) {
        $service.GetMethod('CheckAll', $static).Invoke($null, @())
    }

    $scan = $service.GetField('discovery', $static).GetValue($null)
    $scan.GetAwaiter().GetResult() | Out-Null
    $service.GetMethod('FinishDiscovery', $static).Invoke($null, @())
}

try {
    $dll = (Resolve-Path "$BuildRoot\GameHelper\bin\$Configuration\net10.0-windows\win-x64\GameHelper.dll").Path
    $root = $work.CreateSubdirectory('Main checkout').FullName
    $run = $work.CreateSubdirectory('Main checkout\GameHelper\bin\Debug').FullName
    $upstream = $work.CreateSubdirectory('upstream').FullName
    $work.CreateSubdirectory('Main checkout\Plugins') | Out-Null
    $work.CreateSubdirectory('Main checkout\GameHelper\bin\Debug\configs') | Out-Null
    Copy-Item "$BuildRoot\GameOverlay.sln" -Destination $root
    Copy-Item "$BuildRoot\Plugins\Directory.Build.targets" -Destination "$root\Plugins"
    Copy-Item "$BuildRoot\GameHelper\GameHelper.csproj" -Destination "$root\GameHelper"
    $env:GIT_CONFIG_GLOBAL = "$work\gitconfig"
    $env:GIT_ALLOW_PROTOCOL = 'file'
    git -C $root init -q
    [Environment]::CurrentDirectory = $run
    [AppContext]::SetData('APP_CONTEXT_BASE_DIRECTORY', "$run\")
    $assembly = [Reflection.Assembly]::LoadFrom($dll)
    $git = $assembly.GetType('GameHelper.Plugin.PluginGit')
    $workspace = $git.GetProperty('Current', $static).GetValue($null)
    if ($Configuration -eq 'Release') {
        Assert-GitTest ($null -eq $workspace) 'Release disables Git integration even in a checkout'
        return
    }

    Assert-GitTest ((Get-GitProperty $workspace 'Root') -eq $root) 'Debug detects the main repository above the output directory'
    Assert-GitTest ($null -eq $git.GetMethod('Detect', $static).Invoke($null, @($upstream))) 'standalone run disables source installs'
    $url = 'https://github.com/TestOrg/Fixture'
    git config --global "url.$([uri]::new($upstream).AbsoluteUri).insteadOf" $url
    git -C $upstream init -q -b main
    git -C $upstream config user.name Fixture
    git -C $upstream config user.email fixture@example.invalid
    '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0-windows</TargetFramework></PropertyGroup><ItemGroup><ProjectReference Include="..\..\GameHelper\GameHelper.csproj" /></ItemGroup></Project>' |
        Set-Content "$upstream\Fixture.csproj"
    'old' | Set-Content "$upstream\data.txt"
    $manifest = @{ name = 'Fixture'; version = '1.0.0'; repository = $url; gameHelper = @{ min = '3.0.7' } }
    $manifest | ConvertTo-Json | Set-Content "$upstream\plugin.json"
    git -C $upstream add .
    git -C $upstream commit -qm first
    $service = $assembly.GetType('GameHelper.Plugin.PluginUpdateService')
    $source = $service.GetMethod('Add', $static).Invoke($null, @($url, $null))
    $type = $source.GetType()
    $operation = $assembly.GetType('GameHelper.Plugin.GitOperation')
    Invoke-GitUpdate Integrate
    $local = "$root\Plugins\Fixture"
    $solution = "$root\GameOverlay.sln"
    Assert-GitTest ((Get-GitProperty $source 'FromSource') -and (Test-Path "$local\.git") -and
        (Get-Content $solution -Raw).Contains('Plugins\Fixture\Fixture.csproj')) 'clone and solution registration'
    Assert-GitTest ((Get-Content "$run\configs\plugin-updates.json" -Raw | ConvertFrom-Json).SourcePlugins -contains 'Fixture') 'source preference persists'
    Assert-GitTest ((Get-Content "$root\configs\plugin-sources\Fixture.txt") -eq $url) 'Debug build receives the linked repository URL'
    Assert-GitTest ((Get-GitProperty $source 'DeclaredMinimum') -eq '3.0.7') 'Git integration reads the checkout minimum before a local build'

    $before = (Get-FileHash $solution).Hash
    $type.GetProperty('FromSource', $instance).SetValue($source, $false)
    Invoke-GitUpdate Integrate
    Assert-GitTest ((Get-GitProperty $source 'FromSource') -and (Get-FileHash $solution).Hash -eq $before) 'switch reuses a matching checkout and solution entry'
    'new' | Set-Content "$upstream\data.txt"
    $manifest.gameHelper.min = '3.0.8'
    $manifest | ConvertTo-Json | Set-Content "$upstream\plugin.json"
    git -C $upstream commit -qam second
    Invoke-GitUpdate Fetch
    Assert-GitTest ((Get-GitProperty $source 'Behind') -eq 1 -and (Get-Content "$local\data.txt") -eq 'old') 'fetch detects a pending pull without changing files'
    Assert-GitTest ((Get-GitProperty $source 'DeclaredMinimum') -eq '3.0.7') 'fetch continues showing the checked-out minimum'
    git -C $local config merge.autoStash true
    'local edits' | Set-Content "$local\data.txt"
    Invoke-GitUpdate Pull
    $failure = Get-GitProperty $source 'Error'
    Assert-GitTest ((Get-GitProperty $failure 'Pending') -and $failure.Git -eq 'Pull' -and $failure.Cause.Message.Contains('data.txt') -and
        (Get-Content "$local\data.txt") -eq 'local edits') 'conflicting pull preserves local edits and queues the Git error'
    'old' | Set-Content "$local\data.txt"
    Invoke-GitUpdate Fetch
    Invoke-GitUpdate Pull
    Assert-GitTest ((Get-GitProperty $source 'Behind') -eq 0 -and (Get-Content "$local\data.txt") -eq 'new' -and
        !(Get-GitProperty $source 'Error')) 'fast-forward pull clears the pending update'
    Assert-GitTest ((Get-GitProperty $source 'DeclaredMinimum') -eq '3.0.8') 'pull refreshes the checkout minimum'
    'independent' | Set-Content "$local\local.txt"
    git -C $local add local.txt
    git -C $local -c user.name=Fixture -c user.email=fixture@example.invalid commit -qm local
    $head = git -C $local rev-parse HEAD
    'another' | Set-Content "$upstream\data.txt"
    git -C $upstream commit -qam third
    Invoke-GitUpdate Fetch
    Invoke-GitUpdate Pull
    Assert-GitTest ((Get-GitProperty $source 'Error').Git -eq 'Pull' -and
        (git -C $local rev-parse HEAD) -eq $head) 'divergent branches never merge or rebase'
    git -C $local remote set-url origin https://github.com/TestOrg/Other
    Invoke-GitUpdate Fetch
    Assert-GitTest ((Get-GitProperty $source 'Error').Cause.Message.Contains('does not match')) 'refuse a changed origin'

    # Discover an existing checkout independently of the link used for the integration tests.
    git -C $local remote set-url origin $url
    $sources = $service.GetField('Sources', $static).GetValue($null)
    $type.GetProperty('FromSource', $instance).SetValue($source, $false)
    $type.GetMethod('RefreshInstalled', $instance).Invoke($source, @())
    Assert-GitTest ($null -eq (Get-GitProperty $source 'DeclaredMinimum')) 'DLL links ignore a matching source manifest'
    Invoke-ProjectDiscovery
    Assert-GitTest ($sources.Count -eq 1 -and !(Get-GitProperty $source 'FromSource')) 'manual DLL choice takes precedence'
    $sources.Clear()
    foreach ($name in 'Radar', 'Unlisted') {
        $dir = $work.CreateSubdirectory("Main checkout\Plugins\$name").FullName
        Copy-Item "$local\Fixture.csproj" "$dir\$name.csproj"
        git -C $dir init -q
        git -C $dir remote add origin "https://github.com/TestOrg/$name"
    }

    $pending = $service.GetMethod('Add', $static).Invoke($null, @('https://github.com/TestOrg/Pending', $null))
    Invoke-ProjectDiscovery -checkAll
    Assert-GitTest (!(Get-GitProperty $pending 'Busy')) 'deferred check skips a pending DLL or Git choice'
    [void]$sources.Remove($pending)
    $source = $sources[0]
    Assert-GitTest ($sources.Count -eq 1 -and (Get-GitProperty $source 'Name') -eq 'Fixture' -and
        (Get-GitProperty $source 'Discovered') -and (Get-GitProperty $source 'FromSource')) 'discover only non-bundled solution checkouts'
    Assert-GitTest ((Get-GitProperty $source 'DeclaredMinimum') -eq '3.0.8') 'automatic discovery reads the checkout minimum'
    $type.GetField('gitTask', $instance).GetValue($source).GetAwaiter().GetResult() | Out-Null
    $type.GetMethod('Poll', $instance).Invoke($source, @())
    Assert-GitTest ((Get-GitProperty $source 'Behind') -eq 1) 'startup check waits for discovery and uses Git'
    $saved = Get-Content "$run\configs\plugin-updates.json" -Raw | ConvertFrom-Json
    Assert-GitTest (!$saved.Links.Fixture -and !$saved.SourcePlugins) 'discovery does not create permanent manual links'

    $originalSolution = Get-Content $solution -Raw
    ($originalSolution -replace 'Plugins\\Fixture\\Fixture.csproj', 'Plugins\Removed\Removed.csproj') | Set-Content $solution
    Invoke-ProjectDiscovery
    Assert-GitTest ($sources.Count -eq 0) 'reload drops a project removed from the solution'
    $originalSolution | Set-Content $solution
    git -C $local remote set-url origin git@github.com:TestOrg/Fixture.git
    Invoke-ProjectDiscovery
    Invoke-ProjectDiscovery
    Assert-GitTest ($sources.Count -eq 1 -and (Get-GitProperty $sources[0] 'Repository') -eq $url) 'SSH origin normalizes without duplicate links on reload'
    $service.GetMethod('Remove', $static).Invoke($null, @($sources[0]))
    Invoke-ProjectDiscovery
    $saved = Get-Content "$run\configs\plugin-updates.json" -Raw | ConvertFrom-Json
    Assert-GitTest ($sources.Count -eq 0 -and $saved.IgnoredRepositories -contains $url) 'removing a discovered link persists across scans'
} finally {
    [Environment]::CurrentDirectory = $original
    [AppContext]::SetData('APP_CONTEXT_BASE_DIRECTORY', $base)
    $env:GIT_CONFIG_GLOBAL = $globalConfig
    $env:GIT_ALLOW_PROTOCOL = $protocols
    if ($work.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        $work.Name.StartsWith('gh-git-test-')) {
        Remove-Item -LiteralPath $work.FullName -Recurse -Force
    }
}
