<#
.SYNOPSIS
    Offline self-test suite for Invoke-HrValidationHarness.ps1 safety guards and formatters.

.DESCRIPTION
    Zero SQL Server, LocalDB, or sqlcmd calls. Runs on Windows PowerShell 5.1 and
    PowerShell 7+ (pwsh). Exits 0 when all assertions pass, 1 on any failure.
#>
[CmdletBinding()]
param()

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$harnessPath = Join-Path $PSScriptRoot 'Invoke-HrValidationHarness.ps1'
if (-not (Test-Path -LiteralPath $harnessPath -PathType Leaf)) {
    throw "Harness script not found: $harnessPath"
}

. $harnessPath -LoadFunctionsOnly

$script:Passed = 0
$script:Failed = 0

function Assert-True {
    param([string]$Name, [bool]$Condition, [string]$Detail = '')
    if ($Condition) {
        $script:Passed++
        Write-Host ("[PASS] {0}" -f $Name)
    }
    else {
        $script:Failed++
        Write-Host ("[FAIL] {0} {1}" -f $Name, $Detail)
    }
}

function Assert-Throws {
    param([string]$Name, [scriptblock]$Block)
    $threw = $false
    try {
        & $Block | Out-Null
    }
    catch {
        $threw = $true
    }
    Assert-True -Name $Name -Condition $threw -Detail '(expected exception, none thrown)'
}

# 1. Hard rejection of Personnel variants in DB name
foreach ($badDb in @('Personnel', 'personnel', 'PERSONNEL', 'Personnel_Copy', 'HRSmoke_Val_Personnel', 'HRSmoke_Val_my_personnel_01')) {
    Assert-Throws -Name ("Reject DB name: {0}" -f $badDb) -Block {
        Assert-HrSafeSqlTarget -SqlInstance '(localdb)\HRSmoke' -DisposableDbName $badDb
    }
}

# 2. Hard rejection of non-allowlisted SQL instances
foreach ($badInst in @('(localdb)\MSSQLLocalDB', '.\SQLEXPRESS', 'localhost', '(local)', '127.0.0.1', '(localdb)\HRSmoke;DROP', '(localdb)\Personnel')) {
    Assert-Throws -Name ("Reject SqlInstance: {0}" -f $badInst) -Block {
        Assert-HrSafeSqlTarget -SqlInstance $badInst -DisposableDbName 'HRSmoke_Val_20261222_010203_ab12'
    }
}

# 3. Hard rejection of system DBs and non-prefixed DB names
foreach ($badDb in @('master', 'model', 'msdb', 'tempdb', 'HR_SMOKE_20261222', 'TestDb', 'HRSmoke_Val_a')) {
    Assert-Throws -Name ("Reject non-allowlisted DB: {0}" -f $badDb) -Block {
        Assert-HrSafeSqlTarget -SqlInstance '(localdb)\HRSmoke' -DisposableDbName $badDb
    }
}

# 4. Hard rejection of connection strings containing Personnel or wrong target
Assert-Throws -Name 'Reject connection string with Personnel' -Block {
    Assert-HrSafeSqlTarget -SqlInstance '(localdb)\HRSmoke' -DisposableDbName 'HRSmoke_Val_20261222_010203_ab12' -ConnectionString 'Server=(localdb)\HRSmoke;Database=Personnel;Integrated Security=true;'
}
Assert-Throws -Name 'Reject connection string with wrong server' -Block {
    Assert-HrSafeSqlTarget -SqlInstance '(localdb)\HRSmoke' -DisposableDbName 'HRSmoke_Val_20261222_010203_ab12' -ConnectionString 'Server=(localdb)\MSSQLLocalDB;Database=HRSmoke_Val_20261222_010203_ab12;Integrated Security=true;'
}

# 5. Hard rejection of SQL scripts referencing Personnel or dropping system DBs
foreach ($badSql in @(
    'USE [Personnel]; SELECT 1;',
    'USE Personnel; GO',
    'SELECT * FROM Personnel.dbo.Employees;',
    'DROP DATABASE [master];'
)) {
    Assert-Throws -Name ("Reject unsafe SQL script: {0}" -f $badSql) -Block {
        Assert-HrSafeSqlTarget -SqlInstance '(localdb)\HRSmoke' -DisposableDbName 'HRSmoke_Val_20261222_010203_ab12' -SqlScriptContent $badSql
    }
}

# 6. Hard rejection of MDF/LDF path or env map referencing Personnel
Assert-Throws -Name 'Reject FilePath containing Personnel' -Block {
    Assert-HrSafeSqlTarget -SqlInstance '(localdb)\HRSmoke' -DisposableDbName 'HRSmoke_Val_20261222_010203_ab12' -FilePath 'C:\Data\Personnel.mdf'
}
Assert-Throws -Name 'Reject EnvironmentMap containing Personnel' -Block {
    Assert-HrSafeSqlTarget -SqlInstance '(localdb)\HRSmoke' -DisposableDbName 'HRSmoke_Val_20261222_010203_ab12' -EnvironmentMap @{ HR_TEST_SQL = 'Server=(localdb)\HRSmoke;Database=Personnel;' }
}

# 7. Acceptance of valid (localdb)\HRSmoke + HRSmoke_Val_* and connection string builder
$validDb = New-HrDisposableDbName
$check = Assert-HrSafeSqlTarget -SqlInstance '(localdb)\HRSmoke' -DisposableDbName $validDb
Assert-True -Name 'Accept generated HRSmoke_Val_* DB name' -Condition ($check.Validated -eq $true)

$conn = Build-HrDisposableConnectionString -DisposableDbName $validDb
Assert-True -Name 'Build-HrDisposableConnectionString targets (localdb)\HRSmoke' -Condition ($conn -like 'Server=(localdb)\HRSmoke;Database=HRSmoke_Val_*')
Assert-True -Name 'Build-HrDisposableConnectionString has zero Personnel token' -Condition ($conn -inotmatch 'personnel')

# 8. Lifecycle T-SQL contains 4-part LocalDB HRSmoke identity guard
$createScript = Build-HrSqlLifecycleScript -Mode 'CreateOrReset' -DisposableDbName $validDb -ResetIfExists
Assert-True -Name 'Lifecycle script includes LocalDB HRSmoke identity guard' -Condition (($createScript -match 'instances\\hrsmoke\\master\.mdf') -and ($createScript -match 'Named pipe'))
Assert-True -Name 'Lifecycle script targets only disposable DB' -Condition ($createScript -match [regex]::Escape("CREATE DATABASE [$validDb]"))

# 9. Offline environment sanitization strips all 3 SQL opt-in vars
$sanitized = Get-HrSanitizedOfflineEnvironment -BaseEnvironment @{
    HR_TEST_SQL                = 'Server=foo;Database=bar;'
    HR_TEST_SQL_OPT_IN         = '1'
    HR_DI_LIFETIME_SQL_OPT_IN  = '1'
    PATH                       = 'C:\Windows\System32'
}
Assert-True -Name 'Offline env strips HR_TEST_SQL' -Condition (-not $sanitized.ContainsKey('HR_TEST_SQL'))
Assert-True -Name 'Offline env strips HR_TEST_SQL_OPT_IN' -Condition (-not $sanitized.ContainsKey('HR_TEST_SQL_OPT_IN'))
Assert-True -Name 'Offline env strips HR_DI_LIFETIME_SQL_OPT_IN' -Condition (-not $sanitized.ContainsKey('HR_DI_LIFETIME_SQL_OPT_IN'))
Assert-True -Name 'Offline env preserves PATH' -Condition ($sanitized['PATH'] -eq 'C:\Windows\System32')

# 10. TRX parser & compact/JSON summary formatter
$tmpDir = Join-Path ([System.IO.Path]::GetTempPath()) ('hr-val-selftest-' + [System.Guid]::NewGuid().ToString('N').Substring(0, 8))
$null = New-Item -ItemType Directory -Path $tmpDir -Force
try {
    $trxFile = Join-Path $tmpDir 'sample.trx'
    $sampleTrx = @'
<?xml version="1.0" encoding="utf-8"?>
<TestRun id="1" name="sample" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Times start="2026-12-22T10:00:00.0000000-08:00" finish="2026-12-22T10:00:04.5000000-08:00" />
  <Results>
    <UnitTestResult testName="TestA" outcome="Passed" />
    <UnitTestResult testName="TestB" outcome="Passed" />
    <UnitTestResult testName="TestSkip1" outcome="NotExecuted">
      <Output><ErrorInfo><Message>HR_TEST_SQL not set</Message></ErrorInfo></Output>
    </UnitTestResult>
    <UnitTestResult testName="TestSkip2" outcome="NotExecuted">
      <Output><ErrorInfo><Message>HR_TEST_SQL not set</Message></ErrorInfo></Output>
    </UnitTestResult>
  </Results>
</TestRun>
'@
    [System.IO.File]::WriteAllText($trxFile, $sampleTrx, [System.Text.Encoding]::UTF8)
    $parsed = Get-HrTrxSummary -TrxPath $trxFile
    Assert-True -Name 'TRX parser counts passed/failed/skipped' -Condition ($parsed.Passed -eq 2 -and $parsed.Failed -eq 0 -and $parsed.Skipped -eq 2 -and $parsed.Total -eq 4)
    Assert-True -Name 'TRX parser groups skip reasons' -Condition (@($parsed.SkipReasons).Count -eq 1 -and $parsed.SkipReasons[0].Count -eq 2)

    $summaryObj = [PSCustomObject]@{
        Verdict       = 'PASS'
        Head          = 'e36eeb959af3db81482450ddf21d8c0f1d9a9c55'
        Parent        = 'a246f36e0b40e6f2ba54ddb741b2808ed51f9045'
        ParentMatch   = 'MATCH'
        GitStatus     = 'CLEAN'
        GitFsck       = 'OK'
        DotnetSdk     = '11.0.101'
        OsVersion     = 'Windows NT 10.0.26300'
        RestoreStatus = 'OK'
        BuildStatus   = 'OK'
        BuildExitCode = 0
        BuildWarnings = 0
        BuildErrors   = 0
        BuildSeconds  = 6.4
        FullTests     = $parsed
        FocusedTests  = [PSCustomObject]@{ Executed = $false; Total = 0; Passed = 0; Failed = 0; Skipped = 0; DurationSec = 0.0; FailedTests = @(); SkipReasons = @() }
        Filter        = ''
        SqlMode       = 'OFF'
        Notes         = ''
        LogDir        = $tmpDir
    }

    $compact = Format-HrCompactSummary -Summary $summaryObj -OutputFormat 'Compact'
    Assert-True -Name 'Compact summary includes VERDICT=PASS and grouped skip reasons' -Condition (($compact -match 'VERDICT=PASS') -and ($compact -match '2x:HR_TEST_SQL not set'))
    $jsonOut = Format-HrCompactSummary -Summary $summaryObj -OutputFormat 'Json' | ConvertFrom-Json
    Assert-True -Name 'JSON summary round-trips Verdict' -Condition ($jsonOut.Verdict -eq 'PASS')

    # 11. -DryRunSql end-to-end check (zero sqlcmd execution)
    $dryLogDir = Join-Path $tmpDir 'dryrun'
    $repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
    $dryOutput = & $harnessPath -RepoPath $repoRoot -EnableSql -ResetDisposableDb -DryRunSql -LogDir $dryLogDir
    $dryText = ($dryOutput -join [Environment]::NewLine)
    Assert-True -Name 'DryRunSql exits cleanly and reports SQL_MODE=DRY_RUN' -Condition (($LASTEXITCODE -eq 0) -and ($dryText -match 'SQL_MODE=DRY_RUN\(instance=\(localdb\)\\HRSmoke,db=HRSmoke_Val_'))
    Assert-True -Name 'DryRunSql writes sql-dry-run.txt plan file' -Condition (Test-Path -LiteralPath (Join-Path $dryLogDir 'sql-dry-run.txt') -PathType Leaf)
}
finally {
    if (Test-Path -LiteralPath $tmpDir) {
        Remove-Item -LiteralPath $tmpDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-Host ("TOTAL: Passed={0} Failed={1}" -f $script:Passed, $script:Failed)
if ($script:Failed -gt 0) {
    exit 1
}
exit 0
