# Runs with the rights of an administrator. $payload is set by the application: one line for each file with the path, the old and the
# new content, each encoded with Base64. The files keep their permissions, because only their content is replaced.
$ErrorActionPreference = 'Stop'
$main = $null
$changed = @()
function Restore { foreach ($file in $changed) { [IO.File]::WriteAllBytes($file.Path, $file.Old) } }
try {
    $sshd = Join-Path $env:SystemRoot 'System32\OpenSSH\sshd.exe'
    $service = Get-CimInstance Win32_Service -Filter "Name='sshd'"
    if ($service -and $service.PathName) { $sshd = $service.PathName.Trim('"') }
    if (-not (Test-Path -LiteralPath $sshd)) { exit 103 }
    foreach ($line in $payload.Split("`n")) {
        $fields = $line.Split(' ')
        if ($fields.Count -eq 1) { $main = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($fields[0])); continue }
        $path = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($fields[0]))
        $old = [Convert]::FromBase64String($fields[1].Substring(1))
        if ([Convert]::ToBase64String([IO.File]::ReadAllBytes($path)) -cne [Convert]::ToBase64String($old)) { exit 105 }
        $changed += @{ Path = $path; Old = $old; New = [Convert]::FromBase64String($fields[2].Substring(1)) }
    }
    foreach ($file in $changed) {
        Copy-Item -LiteralPath $file.Path -Destination ($file.Path + '.openssh-gui.bak') -Force
        [IO.File]::WriteAllBytes($file.Path, $file.New)
    }
    # An error output of a program would end the script.
    $ErrorActionPreference = 'Continue'
    & $sshd -t -f $main 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) { Restore; exit 106 }
    $ErrorActionPreference = 'Stop'
    if ($service -and $service.State -eq 'Running') {
        # The service starts and then ends if sshd cannot open its port.
        try {
            Restart-Service sshd -Force
            Start-Sleep -Seconds 2
            $running = (Get-Service sshd).Status -eq 'Running'
        } catch { $running = $false }
        if (-not $running) { Restore; Restart-Service sshd -Force; exit 107 }
    }
    exit 0
} catch {
    Restore
    exit 109
}
