#Requires -Version 7.6
[CmdletBinding(DefaultParameterSetName='Interactive')]
param(
    [Parameter(ParameterSetName='Automated', Mandatory)][switch]$Automated,
    [Parameter(ParameterSetName='Interactive')]
    [ValidateSet('Valid','CorruptZip','InvalidSignature','WrongSigningKey','MissingSignature','ModifiedManifest','Offline','OlderRelease')]
    [string]$Scenario = 'Valid'
)
$ErrorActionPreference = 'Stop'
[string[]]$arguments = if ($Automated) { '--automated' } else { '--scenario', $Scenario }
python -u "$PSScriptRoot/LocalUpdate/harness.py" @arguments
if ($LASTEXITCODE) { throw "Local updater test failed ($LASTEXITCODE)" }
