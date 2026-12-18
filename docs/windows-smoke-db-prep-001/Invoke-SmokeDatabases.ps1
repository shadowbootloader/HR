<#
.SYNOPSIS
    Runs the disposable smoke database scripts through sqlcmd with a validated date suffix
    and a fixed LocalDB target.

.DESCRIPTION
    TASK-WINDOWS-SMOKE-DB-PREP-003.

    The wrapper accepts only an optional date suffix and an optional action.
    It has no parameter for a server, an instance, a database, or a script path.

    The date suffix must be exactly eight ASCII digits in the form yyyyMMdd and must be
    a valid calendar date. If -SmokeDate is omitted, the wrapper uses today's local date.
    Any other supplied value is rejected with exit code 2 before sqlcmd is located or started.

    sqlcmd is always started with:
      -S "(localdb)\HRSmoke"   fixed server target
      -d master                fixed initial database
      -E                       Windows integrated authentication
      -f 65001                 UTF-8 input
      -b                       nonzero exit code on SQL errors
      -X                       disable sqlcmd commands ED and !!, the SQLCMDINI startup script,
                               and scripting variables supplied through environment variables
      -v SMOKE_DATE=<validated date>
      -i <fixed script file next to this wrapper>

    Exit codes:
      0  Every requested sqlcmd run finished with exit code 0.
      2  The input was rejected. sqlcmd was not started.
      3  sqlcmd or a required script file was not found, or sqlcmd could not be started.
      other nonzero value  The exit code returned by sqlcmd, passed through unchanged.
                           If both scripts are requested and the creation script fails,
                           the verification script is not started.

    This wrapper has not been executed. It was reviewed statically only.

.PARAMETER SmokeDate
    Optional date suffix. Must match ^[0-9]{8}$ and be a valid yyyyMMdd calendar date.

.PARAMETER Action
    Create runs CREATE-SMOKE-DATABASES.sql.
    Verify runs VERIFY-SMOKE-DATABASES.sql.
    Both, the default, runs the creation script and then the verification script.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\Invoke-SmokeDatabases.ps1

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\Invoke-SmokeDatabases.ps1 -SmokeDate 20261218 -Action Verify
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [AllowEmptyString()]
    [AllowNull()]
    [string]$SmokeDate,

    [Parameter(Position = 1)]
    [ValidateSet('Create', 'Verify', 'Both')]
    [string]$Action = 'Both',

    [Parameter(ValueFromRemainingArguments = $true)]
    [object[]]$UnexpectedArguments
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

# Fixed targets. These values are constants and are never taken from user input.
$FixedServer = '(localdb)\HRSmoke'
$FixedInitialDatabase = 'master'
$ScriptDirectory = $PSScriptRoot
$CreateScript = Join-Path $ScriptDirectory 'CREATE-SMOKE-DATABASES.sql'
$VerifyScript = Join-Path $ScriptDirectory 'VERIFY-SMOKE-DATABASES.sql'

function Stop-WithCode {
    param(
        [int]$Code,
        [string]$Message
    )
    [Console]::Error.WriteLine($Message)
    exit $Code
}

# 1. Reject any argument that is not one of the declared parameters.
if ($null -ne $UnexpectedArguments -and @($UnexpectedArguments).Count -gt 0) {
    Stop-WithCode -Code 2 -Message 'REJECTED: Unexpected arguments were supplied. Only -SmokeDate and -Action are accepted. sqlcmd was not started.'
}

# 2. Validate the date suffix before sqlcmd is located or started.
if ($PSBoundParameters.ContainsKey('SmokeDate')) {
    if ($null -eq $SmokeDate -or $SmokeDate -cnotmatch '^[0-9]{8}\z') {
        Stop-WithCode -Code 2 -Message 'REJECTED: -SmokeDate must be exactly eight ASCII digits in the form yyyyMMdd. sqlcmd was not started.'
    }

    $parsedDate = [datetime]::MinValue
    $isCalendarDate = [datetime]::TryParseExact(
        $SmokeDate,
        'yyyyMMdd',
        [System.Globalization.CultureInfo]::InvariantCulture,
        [System.Globalization.DateTimeStyles]::None,
        [ref]$parsedDate)

    if (-not $isCalendarDate) {
        Stop-WithCode -Code 2 -Message 'REJECTED: -SmokeDate is not a valid calendar date in the form yyyyMMdd. sqlcmd was not started.'
    }
}
else {
    $SmokeDate = (Get-Date).ToString('yyyyMMdd', [System.Globalization.CultureInfo]::InvariantCulture)
    if ($SmokeDate -cnotmatch '^[0-9]{8}\z') {
        Stop-WithCode -Code 2 -Message 'REJECTED: The generated date suffix is not eight ASCII digits. sqlcmd was not started.'
    }
}

# 3. Select only the fixed script files.
$scriptsToRun = @()
switch ($Action) {
    'Create' { $scriptsToRun = @($CreateScript) }
    'Verify' { $scriptsToRun = @($VerifyScript) }
    'Both'   { $scriptsToRun = @($CreateScript, $VerifyScript) }
    default  { Stop-WithCode -Code 2 -Message 'REJECTED: -Action must be Create, Verify, or Both. sqlcmd was not started.' }
}

foreach ($scriptPath in $scriptsToRun) {
    if (-not (Test-Path -LiteralPath $scriptPath -PathType Leaf)) {
        Stop-WithCode -Code 3 -Message ("NOT STARTED: Required script file was not found: {0}" -f $scriptPath)
    }
}

$sqlcmdCommand = Get-Command -Name 'sqlcmd.exe' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if ($null -eq $sqlcmdCommand) {
    Stop-WithCode -Code 3 -Message 'NOT STARTED: sqlcmd.exe was not found on PATH.'
}
$sqlcmdPath = $sqlcmdCommand.Source

Write-Output ("Date suffix: {0}" -f $SmokeDate)
Write-Output ("Server target: {0}" -f $FixedServer)
Write-Output ("Initial database: {0}" -f $FixedInitialDatabase)

# 4. Run each fixed script and propagate the sqlcmd exit code.
foreach ($scriptPath in $scriptsToRun) {
    $sqlcmdArguments = @(
        '-S', $FixedServer,
        '-d', $FixedInitialDatabase,
        '-E',
        '-f', '65001',
        '-b',
        '-X',
        '-v', ('SMOKE_DATE={0}' -f $SmokeDate),
        '-i', $scriptPath
    )

    Write-Output ("Running: {0}" -f (Split-Path -Leaf $scriptPath))

    $global:LASTEXITCODE = $null
    try {
        & $sqlcmdPath @sqlcmdArguments
    }
    catch {
        Stop-WithCode -Code 3 -Message ("FAILED: sqlcmd could not be started: {0}" -f $_.Exception.Message)
    }

    $exitCode = $LASTEXITCODE
    if ($null -eq $exitCode) {
        Stop-WithCode -Code 3 -Message 'FAILED: sqlcmd did not return an exit code.'
    }
    if ($exitCode -ne 0) {
        [Console]::Error.WriteLine(("FAILED: {0} ended with sqlcmd exit code {1}." -f (Split-Path -Leaf $scriptPath), $exitCode))
        exit $exitCode
    }
}

Write-Output 'Completed: every requested sqlcmd run ended with exit code 0.'
exit 0
