# Accession Capture: self-test on a station, for the NinjaOne script library.
#
# Run as: LOGGED_ON_USER (the camera and the share need the signed-in user's session and login).
# Parameter: the folder holding AccessionCapture.exe, for example  -Source "\\server\IT\AccessionCapture"
#
# Copies the exe to C:\Tools\AccessionCapture (only if it differs), runs --selftest against the
# camera chosen in the app's settings (or the first camera on a station that has never run it) and
# the configured share, and prints the report. Test files on the share are removed by the self-test.
# Exit code 0 = every check passed. Nothing is installed; nothing else on the PC is changed.
param([Parameter(Mandatory = $true)][string]$Source)

$ErrorActionPreference = 'Stop'
$dst = 'C:\Tools\AccessionCapture'
$exe = Join-Path $dst 'AccessionCapture.exe'
$src = Join-Path $Source 'AccessionCapture.exe'

"Machine: $env:COMPUTERNAME  User: $env:USERDOMAIN\$env:USERNAME"
if (Get-Process AccessionCapture -ErrorAction SilentlyContinue) {
    "Accession Capture is open on this PC: close it first (it holds the camera). Nothing was run."
    exit 2
}

New-Item -ItemType Directory -Force -Path $dst | Out-Null
if (-not (Test-Path $exe) -or (Get-FileHash $src).Hash -ne (Get-FileHash $exe).Hash) {
    Copy-Item -Force $src $exe
}
"Build: " + (Get-FileHash $exe).Hash.Substring(0, 12)

"Cameras Windows sees:"
Get-PnpDevice -Class Camera, Image -PresentOnly | ForEach-Object { "  $($_.Status)  $($_.FriendlyName)  $($_.InstanceId)" }

$p = Start-Process -FilePath $exe -ArgumentList '--selftest' -Wait -PassThru
$report = Join-Path $env:LOCALAPPDATA 'AccessionCapture\selftest-report.json'
if (Test-Path $report) {
    $r = Get-Content $report -Raw | ConvertFrom-Json
    "Passed: $($r.Passed)"
    foreach ($c in $r.Checks) { "{0,-5} {1}: {2}" -f $(if ($c.Ok) { 'PASS' } else { 'FAIL' }), $c.Name, $c.Detail }
} else {
    "No report was written."
}
exit $p.ExitCode
