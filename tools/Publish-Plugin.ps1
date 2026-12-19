# Run from the GameHelper checkout. -WhatIf still builds and verifies the local release.
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory, Position = 0)]
    [ValidatePattern('^[a-zA-Z0-9_][a-zA-Z0-9_.-]*$')]
    [string] $Name,
    [switch] $Draft
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$plugin = (Resolve-Path -LiteralPath (Join-Path $root "Plugins\$Name")).Path
$repositoryRoot = git -C $plugin rev-parse --show-toplevel
if ($LASTEXITCODE -ne 0 -or [IO.Path]::GetFullPath($repositoryRoot) -ne $plugin) {
    throw "Expected a separate plugin Git repository at $plugin."
}

$commit = git -C $plugin rev-parse --verify HEAD
if ($LASTEXITCODE -ne 0) { throw 'Commit the plugin before publishing.' }
$changes = git -C $plugin status --porcelain
if ($LASTEXITCODE -ne 0 -or $changes) { throw 'Commit your plugin changes before publishing.' }

$started = [DateTime]::UtcNow
dotnet build (Join-Path $root 'GameOverlay.sln') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }

$output = Join-Path $plugin 'bin\PluginRelease'
$manifest = Get-Item -LiteralPath (Join-Path $output 'plugin.json')
$zip = Get-Item -LiteralPath (Join-Path $output "$Name.zip")
if ($manifest.LastWriteTimeUtc -lt $started -or $zip.LastWriteTimeUtc -lt $started) {
    throw 'No fresh package. Check PluginRepository and the Release build configuration in GameOverlay.sln.'
}

$package = Get-Content -LiteralPath $manifest.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
if ($package.name -cne $Name -or $package.repository -notmatch '^https://github\.com/([\w.-]+/[\w.-]+)$') {
    throw 'Unexpected plugin name or repository in generated manifest.'
}

$repo = $Matches[1]
$tag = "v$($package.version)"
$afterBuild = git -C $plugin rev-parse --verify HEAD
if ($LASTEXITCODE -ne 0 -or $afterBuild -ne $commit) { throw 'Plugin commit changed during the build.' }
$changes = git -C $plugin status --porcelain
if ($LASTEXITCODE -ne 0 -or $changes) {
    throw 'Plugin files changed during the build. Check your .gitignore and rebuild from a clean commit.'
}
$arguments = @('release', 'create', $tag, $manifest.FullName, $zip.FullName,
    '--repo', $repo, '--target', $commit, '--generate-notes')
if ($Draft) { $arguments += '--draft' }
if ($PSCmdlet.ShouldProcess("$repo $tag at $commit with $manifest and $zip", 'Create GitHub release')) {
    $remoteCommit = gh api "repos/$repo/commits/$commit" --jq .sha
    if ($LASTEXITCODE -ne 0 -or $remoteCommit -ne $commit) {
        throw "Push the plugin commit $commit to $repo before publishing."
    }
    gh @arguments
    if ($LASTEXITCODE -ne 0) { throw 'GitHub release creation failed.' }
}
