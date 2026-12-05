<#
.SYNOPSIS
HTTPS for the PrintServer page on Windows: a private nginx in front of the service, with a certificate from step-ca (ACME, http-01).

.DESCRIPTION
  https-setup.ps1 setup -Hostname <name> -CaUrl <https://ca:9000> -Fingerprint <sha256> [-Provisioner <name>] [-Duration 2160h] [-Upstream http://127.0.0.1:5000] [-NginxDir <folder>] [-StepPath <step.exe>]
  https-setup.ps1 ask        asks the questions on the console (also: setup without options, on a console)
  https-setup.ps1 renew      renews the certificate when it is close to its end (a scheduled task runs it every six hours)
  https-setup.ps1 status
  https-setup.ps1 remove [-Purge]

Run it from an elevated PowerShell. nginx for Windows and step are not installed by this script: put nginx.exe in a folder
(download the zip from nginx.org, for example to C:\nginx) and install step (winget install Smallstep.step); the script
finds them in the usual places, in PATH, or through -NginxDir and -StepPath.

It uses its own copy of the configuration (C:\ProgramData\PrintServer\nginx), so any other nginx on the machine is left alone:
nginx is started at boot by the scheduled task "PrintServer nginx" and the certificate is renewed by "PrintServer HTTPS renew".
The service gets ASPNETCORE_FORWARDEDHEADERS_ENABLED=true and WebUi__LocalLogin=true, and the firewall opens ports 80 and 443.
PRINTSERVER_DATA puts the data folder somewhere else (tests).
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [ValidateSet('setup', 'ask', 'renew', 'status', 'remove')]
    [string]$Command,
    [string]$Hostname,
    [string]$CaUrl,
    [string]$Fingerprint,
    [string]$Provisioner = '',
    [string]$Duration = '2160h',
    [string]$Upstream = 'http://127.0.0.1:5000',
    [string]$NginxDir,
    [string]$StepPath,
    [switch]$Purge,
    [switch]$Elevated
)

$ErrorActionPreference = 'Stop'

$DataDir = if ($env:PRINTSERVER_DATA) { $env:PRINTSERVER_DATA } else { Join-Path $env:ProgramData 'PrintServer' }
$NginxPrefix = Join-Path $DataDir 'nginx'
$TlsDir = Join-Path $DataDir 'tls'
$StepHome = Join-Path $DataDir 'step'
$Webroot = Join-Path $NginxPrefix 'acme'
$Settings = Join-Path $DataDir 'https.json'
$Certificate = Join-Path $TlsDir 'printserver.crt'
$PrivateKey = Join-Path $TlsDir 'printserver.key'
$NginxTask = 'PrintServer nginx'
$RenewTask = 'PrintServer HTTPS renew'
$FirewallRule = 'PrintServer HTTPS (nginx)'
$ServiceName = 'PrintServer'
$ExpiresIn = '33%'

function Show-Info([string]$Text) { Write-Host $Text }

function Wait-ForEnter {
    if ($Elevated) { Read-Host 'Press Enter to close this window' | Out-Null }
}

function Stop-Setup([string]$Text, [int]$Code = 1) {
    [Console]::Error.WriteLine("printserver https: $Text")
    Wait-ForEnter
    exit $Code
}

# Asks Windows for administrator rights (the UAC prompt) and runs this script again in a new window with the same options.
function Start-Elevated($Bound) {
    $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ('"' + $PSCommandPath + '"'), $Command, '-Elevated')
    foreach ($name in 'Hostname', 'CaUrl', 'Fingerprint', 'Provisioner', 'Duration', 'Upstream', 'NginxDir', 'StepPath') {
        if ($Bound.ContainsKey($name)) { $arguments += @("-$name", ('"' + $Bound[$name] + '"')) }
    }
    if ($Purge) { $arguments += '-Purge' }
    Start-Process -FilePath 'powershell.exe' -ArgumentList $arguments -Verb RunAs
}

function Test-Parameters {
    param([string]$Hostname, [string]$CaUrl, [string]$Fingerprint, [string]$Provisioner, [string]$Upstream, [string]$Duration = '')
    $errors = @()
    if ($Hostname -notmatch '^[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?$') { $errors += "the host name '$Hostname' is not valid." }
    if ($CaUrl -notmatch '^https://[A-Za-z0-9._:-]+/?$') { $errors += "the CA address '$CaUrl' must look like https://ca.example.lan:9000" }
    if ($Fingerprint -notmatch '^[0-9a-f]{64}$') { $errors += 'the fingerprint of the CA must be 64 hexadecimal characters (step certificate fingerprint root_ca.crt).' }
    if ($Provisioner -and $Provisioner -notmatch '^[A-Za-z0-9._-]+$') { $errors += "the provisioner name '$Provisioner' is not valid." }
    if ($Duration -and $Duration -notmatch '^[0-9]+h$') { $errors += "the duration '$Duration' must be a number of hours, like 2160h (90 days)." }
    if ($Upstream -notmatch '^http://(127\.0\.0\.1|localhost|\[::1\]):[0-9]+$') { $errors += 'the address of the service must be a local one, like http://127.0.0.1:5000' }
    return $errors
}

function ConvertTo-NginxPath([string]$Path) { return ($Path -replace '\\', '/') }

# The nginx configuration. $Phase is 'http' (only port 80, to get the certificate) or 'full'.
function New-NginxConfiguration {
    param([string]$Phase, [string]$Hostname, [string]$Upstream, [string]$WebrootPath, [string]$CertificatePath, [string]$KeyPath)
    $web = ConvertTo-NginxPath $WebrootPath
    $crt = ConvertTo-NginxPath $CertificatePath
    $key = ConvertTo-NginxPath $KeyPath
    $text = @'
# Managed by printserver (https-setup.ps1): changes are overwritten by the next setup.
worker_processes 1;
error_log logs/error.log;
pid logs/nginx.pid;

events {
    worker_connections 256;
}

http {
    access_log logs/access.log;
    client_body_temp_path temp/client_body;
    proxy_temp_path temp/proxy;
    fastcgi_temp_path temp/fastcgi;
    uwsgi_temp_path temp/uwsgi;
    scgi_temp_path temp/scgi;

    map $http_upgrade $printserver_connection_upgrade {
        default upgrade;
        ''      close;
    }

    server {
        listen 80;
        listen [::]:80;
        server_name @HOST@;

        location /.well-known/acme-challenge/ {
            root "@WEBROOT@";
        }

        location / {
            return 301 https://@HOST@$request_uri;
        }
    }
'@
    if ($Phase -eq 'full') {
        $text += @'


    server {
        listen 443 ssl;
        listen [::]:443 ssl;
        server_name @HOST@;

        ssl_certificate     "@CRT@";
        ssl_certificate_key "@KEY@";
        ssl_protocols TLSv1.2 TLSv1.3;

        client_max_body_size 30m;

        location / {
            proxy_pass @UPSTREAM@;
            proxy_http_version 1.1;
            proxy_set_header Host $host;
            proxy_set_header X-Forwarded-For $remote_addr;
            proxy_set_header X-Forwarded-Proto $scheme;
            proxy_set_header Upgrade $http_upgrade;
            proxy_set_header Connection $printserver_connection_upgrade;
            proxy_read_timeout 1h;
            proxy_buffering off;
        }
    }
'@
    }
    $text += "`n}`n"
    return $text.Replace('@HOST@', $Hostname).Replace('@WEBROOT@', $web).Replace('@CRT@', $crt).Replace('@KEY@', $key).Replace('@UPSTREAM@', $Upstream)
}

function Find-Program([string]$Name, [string]$Explicit, [string[]]$Candidates) {
    if ($Explicit) {
        if (Test-Path -LiteralPath $Explicit -PathType Container) { $Explicit = Join-Path $Explicit $Name }
        if (Test-Path -LiteralPath $Explicit -PathType Leaf) { return (Resolve-Path -LiteralPath $Explicit).Path }
        return $null
    }
    $found = Get-Command $Name -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($found) { return $found.Source }
    foreach ($pattern in $Candidates) {
        if (-not $pattern) { continue }
        $match = Get-ChildItem -Path $pattern -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($match) { return $match.FullName }
    }
    return $null
}

function Find-Nginx([string]$Explicit) {
    $saved = $null
    if (-not $Explicit -and (Test-Path -LiteralPath $Settings)) { $saved = (Get-Content -LiteralPath $Settings -Raw | ConvertFrom-Json).NginxExe }
    if ($saved) { $Explicit = $saved }
    $candidates = @('C:\nginx\nginx.exe', 'C:\nginx-*\nginx.exe', (Join-Path $env:ProgramFiles 'nginx\nginx.exe'), 'C:\tools\nginx*\nginx.exe')
    if ($env:ChocolateyInstall) { $candidates += (Join-Path $env:ChocolateyInstall 'lib\nginx\tools\nginx-*\nginx.exe') }
    return Find-Program 'nginx.exe' $Explicit $candidates
}

function Find-Step([string]$Explicit) {
    $candidates = @((Join-Path $env:ProgramFiles 'Smallstep\step*\bin\step.exe'), (Join-Path $env:ProgramFiles 'Smallstep\step.exe'))
    if ($env:LOCALAPPDATA) { $candidates += (Join-Path $env:LOCALAPPDATA 'Microsoft\WinGet\Links\step.exe') }
    if ($env:ChocolateyInstall) { $candidates += (Join-Path $env:ChocolateyInstall 'bin\step.exe') }
    return Find-Program 'step.exe' $Explicit $candidates
}

function Read-Settings {
    if (-not (Test-Path -LiteralPath $Settings)) { Stop-Setup "HTTPS is not set up (no $Settings). Run: https-setup.ps1 setup ..." }
    $values = Get-Content -LiteralPath $Settings -Raw | ConvertFrom-Json
    if (-not $values.PSObject.Properties['Duration']) { $values | Add-Member -NotePropertyName Duration -NotePropertyValue '2160h' }
    return $values
}

function Invoke-Native {
    param([string]$File, [string[]]$Arguments)
    & $File @Arguments | Out-Host
    return $LASTEXITCODE
}

function Invoke-Nginx {
    param([string]$Exe, [string[]]$Arguments)
    $all = @('-p', ($NginxPrefix + '\'), '-c', 'conf/nginx.conf') + $Arguments
    return Invoke-Native $Exe $all
}

function Initialize-NginxFolders {
    foreach ($folder in @($NginxPrefix, (Join-Path $NginxPrefix 'conf'), (Join-Path $NginxPrefix 'logs'), (Join-Path $NginxPrefix 'temp'), $Webroot, $TlsDir, $StepHome)) {
        New-Item -ItemType Directory -Force -Path $folder | Out-Null
    }
}

function Write-NginxConfiguration([string]$Phase, $Values) {
    $path = Join-Path $NginxPrefix 'conf\nginx.conf'
    $text = New-NginxConfiguration -Phase $Phase -Hostname $Values.Hostname -Upstream $Values.Upstream -WebrootPath $Webroot -CertificatePath $Certificate -KeyPath $PrivateKey
    Set-Content -LiteralPath "$path.new" -Value $text -Encoding Ascii
    if (Test-Path -LiteralPath $path) { Copy-Item -LiteralPath $path -Destination "$path.previous" -Force }
    Move-Item -LiteralPath "$path.new" -Destination $path -Force
}

function Restore-NginxConfiguration {
    $path = Join-Path $NginxPrefix 'conf\nginx.conf'
    if (Test-Path -LiteralPath "$path.previous") {
        Move-Item -LiteralPath "$path.previous" -Destination $path -Force
    } else {
        Remove-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
    }
}

function Test-NginxRunning {
    $pidFile = Join-Path $NginxPrefix 'logs\nginx.pid'
    if (-not (Test-Path -LiteralPath $pidFile)) { return $false }
    $id = [int](Get-Content -LiteralPath $pidFile -TotalCount 1)
    return [bool](Get-Process -Id $id -ErrorAction SilentlyContinue)
}

# Starts nginx (through its scheduled task) or, when it already runs, makes it read the new configuration.
function Update-Nginx([string]$Exe) {
    if ((Invoke-Nginx $Exe @('-t')) -ne 0) { return $false }
    if (Test-NginxRunning) { return ((Invoke-Nginx $Exe @('-s', 'reload')) -eq 0) }
    Start-ScheduledTask -TaskName $NginxTask
    for ($i = 0; $i -lt 20; $i++) {
        Start-Sleep -Milliseconds 500
        if (Test-NginxRunning) { return $true }
    }
    return $false
}

function Register-NginxTask([string]$Exe) {
    $action = New-ScheduledTaskAction -Execute $Exe -Argument ('-p "' + $NginxPrefix + '\" -c conf/nginx.conf') -WorkingDirectory (Split-Path -Parent $Exe)
    $trigger = New-ScheduledTaskTrigger -AtStartup
    $principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
    $taskSettings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 5 -RestartInterval (New-TimeSpan -Minutes 1) -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
    Register-ScheduledTask -TaskName $NginxTask -Action $action -Trigger $trigger -Principal $principal -Settings $taskSettings -Force | Out-Null
}

function Register-RenewTask {
    $script = if ($PSCommandPath) { $PSCommandPath } else { $MyInvocation.MyCommand.Path }
    $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument ('-NoProfile -ExecutionPolicy Bypass -File "' + $script + '" renew')
    $trigger = New-ScheduledTaskTrigger -Once -At '03:17' -RepetitionInterval (New-TimeSpan -Hours 6) -RepetitionDuration (New-TimeSpan -Days 3650)
    $principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
    $taskSettings = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
    Register-ScheduledTask -TaskName $RenewTask -Action $action -Trigger $trigger -Principal $principal -Settings $taskSettings -Force | Out-Null
}

function Set-ServiceEnvironment {
    $key = "HKLM:\SYSTEM\CurrentControlSet\Services\$ServiceName"
    if (-not (Test-Path -LiteralPath $key)) {
        Show-Info "The service $ServiceName is not installed: set ASPNETCORE_FORWARDEDHEADERS_ENABLED=true and WebUi__LocalLogin=true for it by hand."
        return
    }
    $current = @((Get-ItemProperty -LiteralPath $key -Name Environment -ErrorAction SilentlyContinue).Environment) | Where-Object { $_ }
    $kept = @($current | Where-Object { $_ -notlike 'ASPNETCORE_FORWARDEDHEADERS_ENABLED=*' -and $_ -notlike 'WebUi__LocalLogin=*' })
    $values = $kept + @('ASPNETCORE_FORWARDEDHEADERS_ENABLED=true', 'WebUi__LocalLogin=true')
    New-ItemProperty -LiteralPath $key -Name Environment -PropertyType MultiString -Value $values -Force | Out-Null
    Restart-Service -Name $ServiceName -ErrorAction SilentlyContinue
}

function Clear-ServiceEnvironment {
    $key = "HKLM:\SYSTEM\CurrentControlSet\Services\$ServiceName"
    if (-not (Test-Path -LiteralPath $key)) { return }
    $current = @((Get-ItemProperty -LiteralPath $key -Name Environment -ErrorAction SilentlyContinue).Environment) | Where-Object { $_ }
    $kept = @($current | Where-Object { $_ -notlike 'ASPNETCORE_FORWARDEDHEADERS_ENABLED=*' -and $_ -notlike 'WebUi__LocalLogin=*' })
    if ($kept.Count -gt 0) {
        New-ItemProperty -LiteralPath $key -Name Environment -PropertyType MultiString -Value $kept -Force | Out-Null
    } else {
        Remove-ItemProperty -LiteralPath $key -Name Environment -ErrorAction SilentlyContinue
    }
    Restart-Service -Name $ServiceName -ErrorAction SilentlyContinue
}

function Set-KeyPermissions([string]$Path) {
    & icacls.exe $Path /inheritance:r /grant:r '*S-1-5-18:(F)' '*S-1-5-32-544:(F)' | Out-Null
}

function Test-CertificateGood([string]$Step) {
    if (-not ((Test-Path -LiteralPath $Certificate) -and (Test-Path -LiteralPath $PrivateKey))) { return $false }
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & $Step certificate needs-renewal $Certificate --expires-in $ExpiresIn *> $null } finally { $ErrorActionPreference = $previous }
    return ($LASTEXITCODE -ne 0)
}

# The names of the ACME provisioners of the CA (it lists them to anyone who trusts it).
function Get-AcmeProvisioners([string]$Step) {
    $env:STEPPATH = $StepHome
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $text = (& $Step ca provisioners 2>$null | Out-String)
        return @(($text | ConvertFrom-Json) | Where-Object { $_.type -eq 'ACME' } | ForEach-Object { $_.name })
    } catch {
        return @()
    } finally {
        $ErrorActionPreference = $previous
    }
}

function Select-Provisioner([string]$Step) {
    $names = @(Get-AcmeProvisioners $Step)
    if ($names.Count -eq 1) { Show-Info "ACME provisioner of the CA: $($names[0])"; return $names[0] }
    if ($names.Count -eq 0) {
        Show-Info 'The CA did not list an ACME provisioner: trying the name acme. If it fails, add one to the CA (step ca provisioner add <name> --type ACME) or pass -Provisioner <name>.'
        return 'acme'
    }
    Stop-Setup "the CA has more than one ACME provisioner ($($names -join ' ')): choose one with -Provisioner <name>." 2
}

function Request-Certificate([string]$Step, $Values) {
    $env:STEPPATH = $StepHome
    $arguments = @('ca', 'certificate', $Values.Hostname, "$Certificate.new", "$PrivateKey.new", '--provisioner', $Values.Provisioner, '--webroot', $Webroot, '--force')
    $code = 1
    if ($Values.Duration) { $code = Invoke-Native $Step ($arguments + @('--not-after', $Values.Duration)) }
    if ($code -ne 0) {
        if ($Values.Duration) { Show-Info "The CA did not give a certificate of $($Values.Duration): asking for the duration it chooses. To allow longer ones set maxTLSCertDuration and defaultTLSCertDuration in the claims of the provisioner $($Values.Provisioner) in ca.json." }
        $code = Invoke-Native $Step $arguments
    }
    if ($code -ne 0) { return $false }
    Move-Item -LiteralPath "$Certificate.new" -Destination $Certificate -Force
    Move-Item -LiteralPath "$PrivateKey.new" -Destination $PrivateKey -Force
    Set-KeyPermissions $PrivateKey
    return $true
}

function Read-HttpsAnswers {
    $answer = Read-Host 'Set up HTTPS for the PrintServer page now (nginx and a certificate from your step-ca)? [y/N]'
    if ($answer -notmatch '^(y|yes|s|si|sì)$') { return $null }
    $defaultName = [System.Net.Dns]::GetHostEntry([string]::Empty).HostName
    $name = Read-Host "Name of this computer for the HTTPS page (the one the other computers use) [$defaultName]"
    if (-not $name) { $name = $defaultName }
    $url = Read-Host 'Address of the step-ca (for example https://ca.example.lan:9000)'
    $print = Read-Host 'SHA-256 fingerprint of the root certificate of the step-ca (step certificate fingerprint root_ca.crt)'
    $prov = Read-Host 'Name of the ACME provisioner of the step-ca (empty: ask the CA)'
    return [pscustomobject]@{ Hostname = $name; CaUrl = $url; Fingerprint = $print; Provisioner = $prov }
}

function Get-SetupAnswers {
    if ($Hostname -or $CaUrl -or $Fingerprint) {
        return [pscustomobject]@{ Hostname = $Hostname; CaUrl = $CaUrl; Fingerprint = $Fingerprint; Provisioner = $Provisioner }
    }
    if (-not [Environment]::UserInteractive -or $env:PRINTSERVER_NONINTERACTIVE) {
        Stop-Setup 'give -Hostname, -CaUrl and -Fingerprint (or run this on a console to be asked).' 2
    }
    return Read-HttpsAnswers
}

function Request-FirstCertificate([string]$Nginx, [string]$Step, $Values) {
    if (Test-CertificateGood $Step) {
        Show-Info "The certificate for $($Values.Hostname) is still good: not asking for a new one."
        return
    }
    Show-Info "Asking the CA for a certificate for $($Values.Hostname) (ACME, through nginx on port 80)"
    Write-NginxConfiguration 'http' $Values
    if (-not (Update-Nginx $Nginx)) { Restore-NginxConfiguration; Stop-Setup 'nginx does not accept the temporary configuration (nginx -t).' }
    if (-not (Request-Certificate $Step $Values)) { Stop-Setup "the CA did not issue the certificate. It must reach this computer on port 80 by the name $($Values.Hostname)." }
}

function Open-Firewall([string]$Nginx) {
    if (Get-NetFirewallRule -DisplayName $FirewallRule -ErrorAction SilentlyContinue) { return }
    New-NetFirewallRule -DisplayName $FirewallRule -Direction Inbound -Action Allow -Protocol TCP -LocalPort 80, 443 -Program $Nginx -Profile Domain, Private | Out-Null
}

function Invoke-Setup {
    $answers = Get-SetupAnswers
    if (-not $answers) { Show-Info 'HTTPS skipped. You can do it later with: https-setup.ps1 ask'; return }
    $fingerprintValue = ($answers.Fingerprint -replace '[: ]', '').ToLowerInvariant()
    $problems = Test-Parameters -Hostname $answers.Hostname -CaUrl $answers.CaUrl -Fingerprint $fingerprintValue -Provisioner $answers.Provisioner -Upstream $Upstream -Duration $Duration
    if ($problems.Count -gt 0) { Stop-Setup ($problems -join ' ') 2 }

    $nginx = Find-Nginx $NginxDir
    if (-not $nginx) { Stop-Setup 'nginx.exe not found. Download the Windows zip from nginx.org, extract it (for example to C:\nginx) and run this again, or pass -NginxDir.' }
    $step = Find-Step $StepPath
    if (-not $step) { Stop-Setup 'step not found. Install it with: winget install Smallstep.step (then open a new PowerShell) and run this again, or pass -StepPath.' }

    $values = [pscustomobject]@{ Hostname = $answers.Hostname; CaUrl = $answers.CaUrl; Fingerprint = $fingerprintValue; Provisioner = $answers.Provisioner; Duration = $Duration; Upstream = $Upstream; NginxExe = $nginx }
    Initialize-NginxFolders
    $values | ConvertTo-Json | Set-Content -LiteralPath $Settings -Encoding Ascii

    Show-Info "Trusting the CA $($values.CaUrl)"
    $env:STEPPATH = $StepHome
    if ((Invoke-Native $step @('ca', 'bootstrap', '--ca-url', $values.CaUrl, '--fingerprint', $fingerprintValue, '--force')) -ne 0) { Stop-Setup 'the CA could not be trusted (check the address and the fingerprint).' }

    if (-not $values.Provisioner) {
        $values.Provisioner = Select-Provisioner $step
        $values | ConvertTo-Json | Set-Content -LiteralPath $Settings -Encoding Ascii
    }

    Register-NginxTask $nginx
    Request-FirstCertificate $nginx $step $values

    Write-NginxConfiguration 'full' $values
    if (-not (Update-Nginx $nginx)) {
        Restore-NginxConfiguration
        Update-Nginx $nginx | Out-Null
        Stop-Setup 'nginx does not accept the configuration (nginx -t): the previous one was put back.'
    }
    Remove-Item -LiteralPath (Join-Path $NginxPrefix 'conf\nginx.conf.previous') -Force -ErrorAction SilentlyContinue

    Set-ServiceEnvironment
    Register-RenewTask
    Open-Firewall $nginx
    Show-Info ''
    Show-Info "HTTPS is ready: https://$($values.Hostname)/"
    Show-Info "The certificate is renewed by itself (scheduled task '$RenewTask'). Ports 80 and 443 are open on the private and domain networks."
    Show-Info 'Sign-in is required: create the first user with  & "C:\Program Files\PrintServer\PrintServer.Host.exe" user create <name> --superadmin'
}

function Invoke-Renew {
    $values = Read-Settings
    $nginx = Find-Nginx $null
    $step = Find-Step $StepPath
    if (-not $nginx) { Stop-Setup 'nginx.exe not found.' }
    if (-not $step) { Stop-Setup 'step not found.' }
    if (Test-CertificateGood $step) {
        Show-Info "The certificate for $($values.Hostname) does not need to be renewed yet."
        return
    }
    Show-Info "Renewing the certificate for $($values.Hostname)"
    if (-not (Request-Certificate $step $values)) { Stop-Setup 'the CA did not renew the certificate.' }
    if (-not (Update-Nginx $nginx)) { Stop-Setup 'nginx does not accept the configuration after the renewal (nginx -t).' }
    Show-Info 'Renewed.'
}

function Invoke-Status {
    $values = Read-Settings
    Show-Info "Host name:    $($values.Hostname)"
    Show-Info "CA:           $($values.CaUrl)"
    Show-Info "Provisioner:  $($values.Provisioner)"
    Show-Info "Service:      $($values.Upstream)"
    Show-Info "nginx:        $(if (Test-NginxRunning) { 'running' } else { 'not running' })"
    $step = Find-Step $StepPath
    if ($step -and (Test-Path -LiteralPath $Certificate)) {
        & $step certificate inspect $Certificate --short
    } else {
        Show-Info 'Certificate:  none yet'
    }
}

function Invoke-Remove {
    $saved = $null
    if (Test-Path -LiteralPath $Settings) { $saved = Read-Settings }
    Unregister-ScheduledTask -TaskName $RenewTask -Confirm:$false -ErrorAction SilentlyContinue
    if ($saved -and $saved.NginxExe -and (Test-NginxRunning)) { Invoke-Nginx $saved.NginxExe @('-s', 'quit') | Out-Null }
    Unregister-ScheduledTask -TaskName $NginxTask -Confirm:$false -ErrorAction SilentlyContinue
    Get-NetFirewallRule -DisplayName $FirewallRule -ErrorAction SilentlyContinue | Remove-NetFirewallRule
    Clear-ServiceEnvironment
    Remove-Item -LiteralPath (Join-Path $NginxPrefix 'conf') -Recurse -Force -ErrorAction SilentlyContinue
    if ($Purge) {
        Remove-Item -LiteralPath $StepHome, $TlsDir, $NginxPrefix, $Settings -Recurse -Force -ErrorAction SilentlyContinue
    }
    $suffix = if ($Purge) { ' (certificate and CA included)' } else { '' }
    Show-Info "The HTTPS configuration is removed$suffix."
}

# Dot-sourcing this file (the tests do) only defines the functions.
if ($MyInvocation.InvocationName -ne '.') {
    if (-not $Command) { Get-Help $PSCommandPath -Detailed | Out-String | Write-Host; exit 2 }
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not (New-Object Security.Principal.WindowsPrincipal($identity)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        if (-not [Environment]::UserInteractive -or $Elevated -or $env:PRINTSERVER_NONINTERACTIVE) {
            Stop-Setup 'run this from an elevated PowerShell (Run as administrator).' 2
        }
        Start-Elevated $PSBoundParameters
        exit 0
    }
    switch ($Command) {
        'setup' { Invoke-Setup }
        'ask' { Invoke-Setup }
        'renew' { Invoke-Renew }
        'status' { Invoke-Status }
        'remove' { Invoke-Remove }
    }
    Wait-ForEnter
}
