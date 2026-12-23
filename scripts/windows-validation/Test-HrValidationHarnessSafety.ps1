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

# 12. SqlFixtureSafety contract constants (exact values from HR.Tests/SqlFixtureSafety.cs)
Assert-True -Name 'Contract: HR_TEST_SQL_OPT_IN token' -Condition ($script:HrLegacyOptInVariable -ceq 'HR_TEST_SQL_OPT_IN' -and $script:HrLegacyOptInValue -ceq 'CREATE_DISPOSABLE_HR_TEST_DATABASE')
Assert-True -Name 'Contract: HR_DI_LIFETIME_SQL_OPT_IN token' -Condition ($script:HrLifetimeOptInVariable -ceq 'HR_DI_LIFETIME_SQL_OPT_IN' -and $script:HrLifetimeOptInValue -ceq 'CREATE_DISPOSABLE_HR_DI_LIFETIME_DATABASE')
Assert-True -Name 'Contract: connection variable names' -Condition ($script:HrLegacyConnectionVariable -ceq 'HR_TEST_SQL' -and $script:HrLifetimeConnectionVariable -ceq 'HR_DI_LIFETIME_SQL')
Assert-True -Name 'Contract: server identity variable names' -Condition ($script:HrLegacyServerIdentityVariable -ceq 'HR_TEST_SQL_SERVER_IDENTITY' -and $script:HrLifetimeServerIdentityVariable -ceq 'HR_DI_LIFETIME_SQL_SERVER_IDENTITY')

# 13. Catalog connection string (Database=master on (localdb)\HRSmoke only)
$catalogConn = Build-HrCatalogConnectionString
Assert-True -Name 'Catalog connection targets (localdb)\HRSmoke Database=master' -Condition ($catalogConn -like 'Server=(localdb)\HRSmoke;Database=master;*')
Assert-True -Name 'Catalog connection accepted by guard' -Condition ((Assert-HrSafeCatalogConnectionString -ConnectionString $catalogConn) -eq $true)
foreach ($badConn in @(
    'Server=(localdb)\HRSmoke;Database=Personnel;Integrated Security=true;',
    'Server=(localdb)\HRSmoke;Database=master;Application Name=personnel;',
    'Server=(localdb)\MSSQLLocalDB;Database=master;Integrated Security=true;',
    'Server=.\SQLEXPRESS;Database=master;Integrated Security=true;',
    'Server=(localdb)\HRSmoke;Database=msdb;Integrated Security=true;',
    'Server=(localdb)\HRSmoke;Database=HR_TEST_ABC;Integrated Security=true;',
    'Server=(localdb)\HRSmoke;Integrated Security=true;',
    'Server=(localdb)\HRSmoke;Database=master;AttachDbFilename=C:\x.mdf;',
    'Server=(localdb)\HRSmoke;Data Source=localhost;Database=master;',
    ''
)) {
    Assert-Throws -Name ("Reject catalog connection: {0}" -f $badConn) -Block {
        Assert-HrSafeCatalogConnectionString -ConnectionString $badConn
    }
}
foreach ($badInst in @('(localdb)\MSSQLLocalDB', '(localdb)\Personnel', 'localhost')) {
    Assert-Throws -Name ("Reject catalog SqlInstance: {0}" -f $badInst) -Block {
        Build-HrCatalogConnectionString -SqlInstance $badInst
    }
}

# 14. Server identity validation
Assert-True -Name 'Accept LocalDB server identity' -Condition ((Assert-HrSafeServerIdentity -Identity 'DESKTOP-C119185\LOCALDB#5A1B2C3D') -eq 'DESKTOP-C119185\LOCALDB#5A1B2C3D')
Assert-True -Name 'Accept LOCALDB#DRYRUN only with placeholder switch' -Condition ((Assert-HrSafeServerIdentity -Identity 'LOCALDB#DRYRUN' -AllowDryRunPlaceholder) -eq 'LOCALDB#DRYRUN')
Assert-Throws -Name 'Reject LOCALDB#DRYRUN without placeholder switch' -Block { Assert-HrSafeServerIdentity -Identity 'LOCALDB#DRYRUN' }
foreach ($badId in @('', ' ', 'PERSONNEL-PC\LOCALDB#ABCD1234', 'DESKTOP-C119185\SQLEXPRESS', 'DESKTOP-C119185', 'x;Database=Personnel')) {
    Assert-Throws -Name ("Reject server identity: '{0}'" -f $badId) -Block { Assert-HrSafeServerIdentity -Identity $badId }
}
$sampleProbeOut = "Changed database context to 'master'." + [Environment]::NewLine + 'HR_SERVER_IDENTITY=DESKTOP-C119185\LOCALDB#5A1B2C3D|' + [Environment]::NewLine + '(1 rows affected)'
Assert-True -Name 'Parse identity from sqlcmd output' -Condition ((Get-HrServerIdentityFromSqlCmdOutput -Output $sampleProbeOut) -eq 'DESKTOP-C119185\LOCALDB#5A1B2C3D')
Assert-Throws -Name 'Reject sqlcmd output without identity' -Block { Get-HrServerIdentityFromSqlCmdOutput -Output 'ABORTED: Instance identity check failed.' }
$probe = Build-HrServerIdentityProbeScript
Assert-True -Name 'Identity probe keeps 4-part LocalDB guard' -Condition (($probe -match 'instances\\hrsmoke\\master\.mdf') -and ($probe -match 'Named pipe') -and ($probe -match 'LOCALDB#') -and ($probe -match "SERVERPROPERTY\('ServerName'\)"))
Assert-True -Name 'Identity probe has zero DDL' -Condition (-not ($probe -match '\b(CREATE|DROP|ALTER)\s+DATABASE\b'))

# 15. Contract env wiring
$envMap = @{ PATH = 'C:\Windows\System32' }
$null = Set-HrSqlContractEnvironment -EnvironmentMap $envMap -ConnectionString $catalogConn -ServerIdentity 'DESKTOP-C119185\LOCALDB#5A1B2C3D'
Assert-True -Name 'Env wiring: HR_TEST_SQL_OPT_IN' -Condition ($envMap['HR_TEST_SQL_OPT_IN'] -ceq 'CREATE_DISPOSABLE_HR_TEST_DATABASE')
Assert-True -Name 'Env wiring: HR_DI_LIFETIME_SQL_OPT_IN' -Condition ($envMap['HR_DI_LIFETIME_SQL_OPT_IN'] -ceq 'CREATE_DISPOSABLE_HR_DI_LIFETIME_DATABASE')
Assert-True -Name 'Env wiring: HR_TEST_SQL and HR_DI_LIFETIME_SQL use catalog connection' -Condition ($envMap['HR_TEST_SQL'] -ceq $catalogConn -and $envMap['HR_DI_LIFETIME_SQL'] -ceq $catalogConn)
Assert-True -Name 'Env wiring: both server identity variables' -Condition ($envMap['HR_TEST_SQL_SERVER_IDENTITY'] -ceq 'DESKTOP-C119185\LOCALDB#5A1B2C3D' -and $envMap['HR_DI_LIFETIME_SQL_SERVER_IDENTITY'] -ceq 'DESKTOP-C119185\LOCALDB#5A1B2C3D')
Assert-Throws -Name 'Env wiring rejects Personnel identity' -Block {
    Set-HrSqlContractEnvironment -EnvironmentMap @{} -ConnectionString $catalogConn -ServerIdentity 'PERSONNEL\LOCALDB#ABCD1234'
}
Assert-Throws -Name 'Env wiring rejects non-master catalog' -Block {
    Set-HrSqlContractEnvironment -EnvironmentMap @{} -ConnectionString 'Server=(localdb)\HRSmoke;Database=HRSmoke_Val_abcd;' -ServerIdentity 'DESKTOP-C119185\LOCALDB#5A1B2C3D'
}
Assert-Throws -Name 'Env wiring rejects Personnel in existing env value' -Block {
    Set-HrSqlContractEnvironment -EnvironmentMap @{ OTHER = 'Personnel' } -ConnectionString $catalogConn -ServerIdentity 'DESKTOP-C119185\LOCALDB#5A1B2C3D'
}

# 16. Offline stripping of every SQL / identity / recovery variable
$sanitizedAll = Get-HrSanitizedOfflineEnvironment -BaseEnvironment @{
    HR_TEST_SQL = 'x'; HR_TEST_SQL_OPT_IN = 'x'; HR_TEST_SQL_SERVER_IDENTITY = 'x'
    HR_DI_LIFETIME_SQL = 'x'; HR_DI_LIFETIME_SQL_OPT_IN = 'x'; HR_DI_LIFETIME_SQL_SERVER_IDENTITY = 'x'
    HR_TEST_SQL_RECOVERY = 'x'; HR_TEST_SQL_RECOVERY_ALLOWED_SERVERS = 'x'; HR_TEST_SQL_RECOVERY_ALLOWED_SERVER_IDENTITIES = 'x'
    hr_test_sql_future_var = 'x'; PATH = 'C:\Windows\System32'
}
foreach ($k in @('HR_TEST_SQL', 'HR_TEST_SQL_OPT_IN', 'HR_TEST_SQL_SERVER_IDENTITY', 'HR_DI_LIFETIME_SQL', 'HR_DI_LIFETIME_SQL_OPT_IN', 'HR_DI_LIFETIME_SQL_SERVER_IDENTITY', 'HR_TEST_SQL_RECOVERY', 'HR_TEST_SQL_RECOVERY_ALLOWED_SERVERS', 'HR_TEST_SQL_RECOVERY_ALLOWED_SERVER_IDENTITIES', 'hr_test_sql_future_var')) {
    Assert-True -Name ("Offline env strips {0}" -f $k) -Condition (-not $sanitizedAll.ContainsKey($k))
}
Assert-True -Name 'Offline env (all) preserves PATH' -Condition ($sanitizedAll['PATH'] -eq 'C:\Windows\System32')

# 17. Build-HrEffectiveTestFilter
Assert-True -Name 'Filter: offline empty stays empty' -Condition ((Build-HrEffectiveTestFilter -Filter '' -EnableSql $false) -eq '')
Assert-True -Name 'Filter: offline custom unchanged' -Condition ((Build-HrEffectiveTestFilter -Filter 'FullyQualifiedName~LeaveConcurrency' -EnableSql $false) -eq 'FullyQualifiedName~LeaveConcurrency')
Assert-True -Name 'Filter: SQL empty excludes Recovery test' -Condition ((Build-HrEffectiveTestFilter -Filter '' -EnableSql $true) -eq 'FullyQualifiedName!~Recovery_sql_variables_stay_unset')
Assert-True -Name 'Filter: SQL custom wrapped with exclusion' -Condition ((Build-HrEffectiveTestFilter -Filter 'FullyQualifiedName~LeaveConcurrencySql|FullyQualifiedName~DiLifetimeSqlServer' -EnableSql $true) -eq '(FullyQualifiedName~LeaveConcurrencySql|FullyQualifiedName~DiLifetimeSqlServer)&FullyQualifiedName!~Recovery_sql_variables_stay_unset')
Assert-True -Name 'Filter: SQL already-excluded filter unchanged' -Condition ((Build-HrEffectiveTestFilter -Filter 'FullyQualifiedName!~Recovery_sql_variables_stay_unset' -EnableSql $true) -eq 'FullyQualifiedName!~Recovery_sql_variables_stay_unset')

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
    Assert-True -Name 'DryRunSql exits cleanly and reports SQL_MODE=DRY_RUN' -Condition (($LASTEXITCODE -eq 0) -and ($dryText -match 'SQL_MODE=DRY_RUN\(instance=\(localdb\)\\HRSmoke,catalog=master,identity=LOCALDB#DRYRUN,customDb=HRSmoke_Val_'))
    Assert-True -Name 'DryRunSql writes sql-dry-run.txt plan file' -Condition (Test-Path -LiteralPath (Join-Path $dryLogDir 'sql-dry-run.txt') -PathType Leaf)
    $planText = Get-Content -LiteralPath (Join-Path $dryLogDir 'sql-dry-run.txt') -Raw -Encoding UTF8
    Assert-True -Name 'DryRunSql plan sets HR_TEST_SQL_OPT_IN contract token' -Condition ($planText -match 'Env\.HR_TEST_SQL_OPT_IN:\s+CREATE_DISPOSABLE_HR_TEST_DATABASE')
    Assert-True -Name 'DryRunSql plan sets HR_DI_LIFETIME_SQL_OPT_IN contract token' -Condition ($planText -match 'Env\.HR_DI_LIFETIME_SQL_OPT_IN:\s+CREATE_DISPOSABLE_HR_DI_LIFETIME_DATABASE')
    Assert-True -Name 'DryRunSql plan uses LOCALDB#DRYRUN identity placeholder' -Condition (($planText -match 'Env\.HR_TEST_SQL_SERVER_IDENTITY:\s+LOCALDB#DRYRUN') -and ($planText -match 'Env\.HR_DI_LIFETIME_SQL_SERVER_IDENTITY:\s+LOCALDB#DRYRUN'))
    Assert-True -Name 'DryRunSql plan uses Database=master catalog connection' -Condition ($planText -match 'Env\.HR_TEST_SQL:\s+Server=\(localdb\)\\HRSmoke;Database=master;')
    Assert-True -Name 'DryRunSql plan excludes Recovery_sql_variables_stay_unset' -Condition ($planText -match 'EffectiveFullFilter:\s+FullyQualifiedName!~Recovery_sql_variables_stay_unset')
    Assert-True -Name 'DryRunSql plan has zero Personnel in env' -Condition (-not ($planText -match 'Env\.[^\r\n]*personnel'))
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
