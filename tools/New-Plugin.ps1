# Create a plugin locally. No GitHub repository, commit, push or release is created.
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)]
    [ValidatePattern('^[A-Za-z_][A-Za-z0-9_]{0,99}$')]
    [string] $Name,
    [Parameter(Mandatory)]
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9-]{0,38}$')]
    [string] $Owner
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$plugin = Join-Path $root "Plugins\$Name"
$solution = Join-Path $root 'GameOverlay.sln'
$template = Join-Path $root 'Plugins\SamplePluginTemplate\Changeme'
if (Test-Path -LiteralPath $plugin) { throw "Already exists: $plugin" }
if ($Name -match '^(con|prn|aux|nul|com[1-9]|lpt[1-9])$' -or
    (Select-String -LiteralPath $solution -SimpleMatch -Pattern ('= "' + $Name + '",'))) {
    throw "Choose a unique, valid project name."
}

Get-Command dotnet, git | Out-Null
# Scope the template installation to this checkout, including when several GH forks are installed.
$previousHome = $env:DOTNET_NEW_HOME
try {
    $env:DOTNET_NEW_HOME = Join-Path $root 'obj\plugin-templates'
    dotnet new install $template --force
    if ($LASTEXITCODE) { throw 'Could not install the local template.' }
    dotnet new gh-plugin -n $Name -o $plugin --owner $Owner
    if ($LASTEXITCODE) { throw 'Plugin generation failed.' }
} finally {
    $env:DOTNET_NEW_HOME = $previousHome
}

git -C $plugin init -b main
if ($LASTEXITCODE) { throw 'Could not initialize the plugin repository.' }
git -C $plugin remote add origin "https://github.com/$Owner/$Name.git"
if ($LASTEXITCODE) { throw 'Could not set the plugin remote.' }
dotnet sln $solution add "$plugin\$Name.csproj" --solution-folder Plugins
if ($LASTEXITCODE) { throw 'Could not add the plugin to the solution.' }

dotnet build $solution -c Debug
if ($LASTEXITCODE) { throw "Created $plugin. Fix the build error and rebuild the solution." }
Write-Output "Created $plugin. Enable $Name in Settings > Plugins in the Debug build."
