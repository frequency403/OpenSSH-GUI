$ErrorActionPreference = 'Stop'

$packageArgs = @{
  packageName    = $env:ChocolateyPackageName
  fileType       = 'exe'
  file64         = Join-Path $PSScriptRoot 'OpenSSH-GUI-Setup.exe'
  silentArgs     = '/S'
  validExitCodes = @(0)
  softwareName   = 'OpenSSH GUI'
}

Install-ChocolateyInstallPackage @packageArgs
