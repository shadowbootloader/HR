<#
.SYNOPSIS
    Unified, low-token Windows validation harness for shadowbootloader/HR.

.DESCRIPTION
    Runs isolated Release build (TreatWarningsAsErrors=true), offline or opt-in
    disposable LocalDB (localdb)\HRSmoke SQL tests, and emits an ultra-compact
    summary to stdout while saving verbose logs and .trx files to -LogDir.

    Compatible with Windows PowerShell 5.1 and PowerShell 7+ (pwsh) with zero
    external module dependencies.

    ABSOLUTE SAFETY RED LINE:
    - Offline mode is the default and strips every SQL fixture variable
      (HR_TEST_SQL*, HR_DI_LIFETIME_SQL*, HR_TEST_SQL_RECOVERY*) from child processes.
    - Opt-in SQL mode (-EnableSql) follows the HR.Tests SqlFixtureSafety contract:
      HR_TEST_SQL_OPT_IN=CREATE_DISPOSABLE_HR_TEST_DATABASE,
      HR_DI_LIFETIME_SQL_OPT_IN=CREATE_DISPOSABLE_HR_DI_LIFETIME_DATABASE,
      HR_TEST_SQL / HR_DI_LIFETIME_SQL = (localdb)\HRSmoke with Database=master,
      HR_TEST_SQL_SERVER_IDENTITY / HR_DI_LIFETIME_SQL_SERVER_IDENTITY =
      SERVERPROPERTY('ServerName') captured through the audited LocalDB guard.
      DisposableSqlCatalog itself creates and drops HR_TEST_* / HR_DI_LIFETIME_*.
    - Only server "(localdb)\HRSmoke" is allowed. Optional custom disposable
      databases must match "^HRSmoke_Val_[A-Za-z0-9_]{4,48}$".
    - Any reference to "Personnel" (case-insensitive) in server, database name,
      connection string, file path, SQL script, or environment map is
      hard-rejected before sqlcmd or dotnet test is started.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\windows-validation\Invoke-HrValidationHarness.ps1 -SkipFullSuite -Filter "FullyQualifiedName~LeaveConcurrency"

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\windows-validation\Invoke-HrValidationHarness.ps1 -UseDetachedWorktree -TargetRef HEAD

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\windows-validation\Invoke-HrValidationHarness.ps1 -EnableSql -ResetDisposableDb -DryRunSql
#>
[CmdletBinding()]
param(
    [string]$RepoPath = '',
    [string]$TargetRef = 'HEAD',
    [switch]$UseDetachedWorktree,
    [string]$WorkRoot = '',
    [string]$ExpectedParent = '',
    [string]$Filter = '',
    [switch]$SkipFullSuite,
    [switch]$SkipRestore,
    [ValidateSet('Compact', 'Json')]
    [string]$OutputFormat = 'Compact',
    [string]$LogDir = '',
    [switch]$EnableSql,
    [string]$SqlInstance = '(localdb)\HRSmoke',
    [string]$DisposableDbName = '',
    [switch]$ResetDisposableDb,
    [switch]$KeepDisposableDb,
    [string]$SqlSchemaScript = '',
    [switch]$DryRunSql,
    [string]$SqlServerIdentityOverride = '',
    [switch]$LoadFunctionsOnly
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$script:HrAllowedSqlInstancePattern = '^(?i)\(localdb\)\\HRSmoke\z'
$script:HrAllowedDisposableDbPattern = '^HRSmoke_Val_[A-Za-z0-9_]{4,48}\z'
$script:HrSqlOptInEnvVars = @(
    'HR_TEST_SQL',
    'HR_TEST_SQL_OPT_IN',
    'HR_TEST_SQL_SERVER_IDENTITY',
    'HR_DI_LIFETIME_SQL',
    'HR_DI_LIFETIME_SQL_OPT_IN',
    'HR_DI_LIFETIME_SQL_SERVER_IDENTITY',
    'HR_TEST_SQL_RECOVERY',
    'HR_TEST_SQL_RECOVERY_ALLOWED_SERVERS',
    'HR_TEST_SQL_RECOVERY_ALLOWED_SERVER_IDENTITIES'
)
$script:HrSqlEnvPrefixPattern = '^(?i)HR_(TEST_SQL|DI_LIFETIME_SQL)'
# Exact contract values from HR.Tests/SqlFixtureSafety.cs
$script:HrLegacyOptInVariable = 'HR_TEST_SQL_OPT_IN'
$script:HrLegacyOptInValue = 'CREATE_DISPOSABLE_HR_TEST_DATABASE'
$script:HrLegacyConnectionVariable = 'HR_TEST_SQL'
$script:HrLegacyServerIdentityVariable = 'HR_TEST_SQL_SERVER_IDENTITY'
$script:HrLifetimeOptInVariable = 'HR_DI_LIFETIME_SQL_OPT_IN'
$script:HrLifetimeOptInValue = 'CREATE_DISPOSABLE_HR_DI_LIFETIME_DATABASE'
$script:HrLifetimeConnectionVariable = 'HR_DI_LIFETIME_SQL'
$script:HrLifetimeServerIdentityVariable = 'HR_DI_LIFETIME_SQL_SERVER_IDENTITY'
$script:HrCatalogConnectionString = 'Server=(localdb)\HRSmoke;Database=master;Integrated Security=true;TrustServerCertificate=true;Connection Timeout=15;'
$script:HrDryRunServerIdentity = 'LOCALDB#DRYRUN'
$script:HrLocalDbServerIdentityPattern = '^[A-Za-z0-9][A-Za-z0-9._-]{0,63}\\LOCALDB#[0-9A-Fa-f]{4,32}\z'
$script:HrRecoveryVariablesTestName = 'Recovery_sql_variables_stay_unset'
$script:HrForbiddenDbNames = @('master', 'model', 'msdb', 'tempdb', 'personnel')

function Test-HrContainsPersonnel {
    param([AllowNull()][string]$Value)
    if ([string]::IsNullOrEmpty($Value)) {
        return $false
    }
    return ($Value -imatch 'personnel')
}

function New-HrDisposableDbName {
    [CmdletBinding()]
    param()
    $stamp = (Get-Date).ToString('yyyyMMdd_HHmmss', [System.Globalization.CultureInfo]::InvariantCulture)
    $hex = [System.Guid]::NewGuid().ToString('N').Substring(0, 4).ToLowerInvariant()
    return ('HRSmoke_Val_{0}_{1}' -f $stamp, $hex)
}

function Assert-HrSafeSqlTarget {
    <#
    .SYNOPSIS
        Fail-closed safety guard enforcing (localdb)\HRSmoke + HRSmoke_Val_* and
        hard-rejecting Personnel everywhere.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyString()]
        [string]$SqlInstance,

        [Parameter(Mandatory = $true)]
        [AllowEmptyString()]
        [string]$DisposableDbName,

        [AllowEmptyString()]
        [string]$ConnectionString = '',

        [AllowEmptyString()]
        [string]$FilePath = '',

        [AllowEmptyString()]
        [string]$SqlScriptContent = '',

        [hashtable]$EnvironmentMap = $null
    )

    if (Test-HrContainsPersonnel -Value $SqlInstance) {
        throw [System.ArgumentException]::new("SAFETY_BLOCK: SqlInstance contains forbidden token 'Personnel'.")
    }
    if (Test-HrContainsPersonnel -Value $DisposableDbName) {
        throw [System.ArgumentException]::new("SAFETY_BLOCK: DisposableDbName contains forbidden token 'Personnel'.")
    }
    if (Test-HrContainsPersonnel -Value $ConnectionString) {
        throw [System.ArgumentException]::new("SAFETY_BLOCK: ConnectionString contains forbidden token 'Personnel'.")
    }
    if (Test-HrContainsPersonnel -Value $FilePath) {
        throw [System.ArgumentException]::new("SAFETY_BLOCK: FilePath contains forbidden token 'Personnel'.")
    }

    if ([string]::IsNullOrWhiteSpace($SqlInstance) -or ($SqlInstance -notmatch $script:HrAllowedSqlInstancePattern)) {
        throw [System.ArgumentException]::new("SAFETY_BLOCK: SqlInstance '$SqlInstance' is not allowed. Only '(localdb)\HRSmoke' is permitted.")
    }

    if ([string]::IsNullOrWhiteSpace($DisposableDbName) -or ($DisposableDbName -cnotmatch $script:HrAllowedDisposableDbPattern)) {
        throw [System.ArgumentException]::new("SAFETY_BLOCK: DisposableDbName '$DisposableDbName' is not allowed. Must match '^HRSmoke_Val_[A-Za-z0-9_]{4,48}$'.")
    }

    $lowerDb = $DisposableDbName.ToLowerInvariant()
    if ($script:HrForbiddenDbNames -contains $lowerDb) {
        throw [System.ArgumentException]::new("SAFETY_BLOCK: DisposableDbName '$DisposableDbName' is a forbidden database name.")
    }

    if (-not [string]::IsNullOrEmpty($ConnectionString)) {
        $hasServer = ($ConnectionString -imatch '(^|;)\s*(Server|Data Source)\s*=\s*\(localdb\)\\HRSmoke\s*(;|\z)')
        if (-not $hasServer) {
            throw [System.ArgumentException]::new("SAFETY_BLOCK: ConnectionString must explicitly target Server=(localdb)\HRSmoke.")
        }
        $escapedDb = [regex]::Escape($DisposableDbName)
        $hasDb = ($ConnectionString -imatch ("(^|;)\s*(Database|Initial Catalog)\s*=\s*{0}\s*(;|\z)" -f $escapedDb))
        if (-not $hasDb) {
            throw [System.ArgumentException]::new("SAFETY_BLOCK: ConnectionString must explicitly target Database=$DisposableDbName.")
        }
    }

    if (-not [string]::IsNullOrEmpty($SqlScriptContent)) {
        if (Test-HrContainsPersonnel -Value $SqlScriptContent) {
            throw [System.ArgumentException]::new("SAFETY_BLOCK: SQL script content references forbidden token 'Personnel'.")
        }
        if ($SqlScriptContent -imatch '\bUSE\s+\[?Personnel\]?') {
            throw [System.ArgumentException]::new("SAFETY_BLOCK: SQL script contains forbidden 'USE Personnel' statement.")
        }
        if ($SqlScriptContent -imatch '\bPersonnel\s*\.') {
            throw [System.ArgumentException]::new("SAFETY_BLOCK: SQL script contains forbidden 'Personnel.' object reference.")
        }
        if ($SqlScriptContent -imatch '\bDROP\s+DATABASE\s+\[?(master|model|msdb|tempdb|Personnel)\]?') {
            throw [System.ArgumentException]::new("SAFETY_BLOCK: SQL script attempts to drop a system or forbidden database.")
        }
    }

    if ($null -ne $EnvironmentMap) {
        foreach ($key in $EnvironmentMap.Keys) {
            $val = [string]$EnvironmentMap[$key]
            if (Test-HrContainsPersonnel -Value $val) {
                throw [System.ArgumentException]::new("SAFETY_BLOCK: Environment variable '$key' contains forbidden token 'Personnel'.")
            }
        }
    }

    return [PSCustomObject]@{
        SqlInstance      = '(localdb)\HRSmoke'
        DisposableDbName = $DisposableDbName
        Validated        = $true
    }
}

function Build-HrDisposableConnectionString {
    [CmdletBinding()]
    param(
        [string]$SqlInstance = '(localdb)\HRSmoke',

        [Parameter(Mandatory = $true)]
        [string]$DisposableDbName
    )

    $null = Assert-HrSafeSqlTarget -SqlInstance $SqlInstance -DisposableDbName $DisposableDbName
    $connStr = 'Server=(localdb)\HRSmoke;Database={0};Integrated Security=true;TrustServerCertificate=true;MultipleActiveResultSets=true;Connection Timeout=15;' -f $DisposableDbName
    $null = Assert-HrSafeSqlTarget -SqlInstance $SqlInstance -DisposableDbName $DisposableDbName -ConnectionString $connStr
    return $connStr
}

function Get-HrSanitizedOfflineEnvironment {
    [CmdletBinding()]
    param(
        [hashtable]$BaseEnvironment = $null
    )

    $result = @{}
    if ($null -ne $BaseEnvironment) {
        foreach ($k in $BaseEnvironment.Keys) {
            $result[[string]$k] = [string]$BaseEnvironment[$k]
        }
    }
    else {
        foreach ($entry in [System.Environment]::GetEnvironmentVariables().GetEnumerator()) {
            $result[[string]$entry.Key] = [string]$entry.Value
        }
    }

    $keysToRemove = @()
    foreach ($k in $result.Keys) {
        $matched = $false
        foreach ($blocked in $script:HrSqlOptInEnvVars) {
            if ($k -ieq $blocked) {
                $matched = $true
            }
        }
        if ($k -match $script:HrSqlEnvPrefixPattern) {
            $matched = $true
        }
        if ($matched) {
            $keysToRemove += $k
        }
    }
    foreach ($k in $keysToRemove) {
        $result.Remove($k)
    }

    $result['DOTNET_CLI_TELEMETRY_OPTOUT'] = '1'
    $result['DOTNET_NOLOGO'] = '1'
    return $result
}

function Get-HrSqlInstanceGuardHeader {
    [CmdletBinding()]
    param()
    $text = @"
USE [master];
GO
SET NOCOUNT ON;
DECLARE @GuardSqlcmdServer nvarchar(256) = N'`$(SQLCMDSERVER)';
DECLARE @GuardInstanceName nvarchar(256) = CONVERT(nvarchar(256), SERVERPROPERTY('InstanceName'));
DECLARE @GuardMasterDataFile nvarchar(512) = N'';
DECLARE @GuardTransport nvarchar(64) = N'';
DECLARE @GuardIdentityOk bit = 0;

BEGIN TRY
    SELECT @GuardMasterDataFile = mf.physical_name
    FROM sys.master_files AS mf
    WHERE mf.database_id = 1 AND mf.type = 0;

    SELECT @GuardTransport = c.net_transport
    FROM sys.dm_exec_connections AS c
    WHERE c.session_id = @@SPID;

    IF LOWER(@GuardSqlcmdServer) COLLATE Latin1_General_BIN2 = N'(localdb)\hrsmoke'
       AND @GuardInstanceName LIKE N'LOCALDB#[0-9A-Fa-f]%'
       AND LOWER(REPLACE(@GuardMasterDataFile, N'/', N'\')) COLLATE Latin1_General_BIN2
           LIKE N'%\appdata\local\microsoft\microsoft sql server local db\instances\hrsmoke\master.mdf'
       AND @GuardTransport = N'Named pipe'
        SET @GuardIdentityOk = 1;
END TRY
BEGIN CATCH
    SET @GuardIdentityOk = 0;
END CATCH;

IF ISNULL(@GuardIdentityOk, 0) <> 1
BEGIN
    RAISERROR(N'ABORTED: Instance identity check failed. Only (localdb)\HRSmoke LocalDB over Named pipe is permitted.', 16, 1);
    SET NOEXEC ON;
END
IF LOWER(DB_NAME()) = N'personnel'
BEGIN
    RAISERROR(N'ABORTED: Current database is forbidden.', 16, 1);
    SET NOEXEC ON;
END
GO
"@
    return $text
}

function Assert-HrSafeCatalogConnectionString {
    <#
    .SYNOPSIS
        Validates the SqlFixtureSafety catalog connection string: (localdb)\HRSmoke,
        Database=master only, no AttachDbFilename/User Instance, never Personnel.
        Database=master is only a login catalog for DisposableSqlCatalog; this
        harness never issues DDL against master/model/msdb/tempdb/Personnel.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyString()]
        [string]$ConnectionString
    )

    if ([string]::IsNullOrWhiteSpace($ConnectionString)) {
        throw [System.ArgumentException]::new('SAFETY_BLOCK: Catalog connection string is empty.')
    }
    if (Test-HrContainsPersonnel -Value $ConnectionString) {
        throw [System.ArgumentException]::new("SAFETY_BLOCK: ConnectionString contains forbidden token 'Personnel'.")
    }

    $serverCount = 0
    $dbCount = 0
    foreach ($part in ($ConnectionString -split ';')) {
        if ([string]::IsNullOrWhiteSpace($part)) {
            continue
        }
        $eq = $part.IndexOf('=')
        if ($eq -lt 1) {
            throw [System.ArgumentException]::new('SAFETY_BLOCK: Catalog connection string is malformed.')
        }
        $key = $part.Substring(0, $eq).Trim().ToLowerInvariant()
        $val = $part.Substring($eq + 1).Trim()
        if (@('server', 'data source', 'address', 'addr', 'network address') -contains $key) {
            $serverCount++
            if ($val -notmatch $script:HrAllowedSqlInstancePattern) {
                throw [System.ArgumentException]::new("SAFETY_BLOCK: Catalog connection string server '$val' is not allowed. Only '(localdb)\HRSmoke' is permitted.")
            }
        }
        elseif (@('database', 'initial catalog') -contains $key) {
            $dbCount++
            if ($val -ine 'master') {
                throw [System.ArgumentException]::new("SAFETY_BLOCK: Catalog connection string must use Database=master (DisposableSqlCatalog creates HR_TEST_* / HR_DI_LIFETIME_*).")
            }
        }
        elseif (@('attachdbfilename', 'extended properties', 'initial file name', 'user instance', 'failover partner', 'failoverpartner') -contains $key) {
            throw [System.ArgumentException]::new("SAFETY_BLOCK: Catalog connection string key '$key' is not allowed.")
        }
    }
    if ($serverCount -ne 1) {
        throw [System.ArgumentException]::new('SAFETY_BLOCK: Catalog connection string must contain exactly one Server=(localdb)\HRSmoke.')
    }
    if ($dbCount -ne 1) {
        throw [System.ArgumentException]::new('SAFETY_BLOCK: Catalog connection string must contain exactly one Database=master.')
    }
    return $true
}

function Build-HrCatalogConnectionString {
    [CmdletBinding()]
    param(
        [string]$SqlInstance = '(localdb)\HRSmoke'
    )

    if (Test-HrContainsPersonnel -Value $SqlInstance) {
        throw [System.ArgumentException]::new("SAFETY_BLOCK: SqlInstance contains forbidden token 'Personnel'.")
    }
    if ([string]::IsNullOrWhiteSpace($SqlInstance) -or ($SqlInstance -notmatch $script:HrAllowedSqlInstancePattern)) {
        throw [System.ArgumentException]::new("SAFETY_BLOCK: SqlInstance '$SqlInstance' is not allowed. Only '(localdb)\HRSmoke' is permitted.")
    }
    $connStr = $script:HrCatalogConnectionString
    $null = Assert-HrSafeCatalogConnectionString -ConnectionString $connStr
    return $connStr
}

function Assert-HrSafeServerIdentity {
    <#
    .SYNOPSIS
        Validates a SERVERPROPERTY('ServerName') value for HR_*_SQL_SERVER_IDENTITY.
        Live values must look like MACHINE\LOCALDB#<hex>. The LOCALDB#DRYRUN
        placeholder is accepted only with -AllowDryRunPlaceholder.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyString()]
        [string]$Identity,

        [switch]$AllowDryRunPlaceholder
    )

    if ([string]::IsNullOrWhiteSpace($Identity) -or $Identity.Trim().Length -lt 2) {
        throw [System.ArgumentException]::new('SAFETY_BLOCK: SQL server identity is empty.')
    }
    if (Test-HrContainsPersonnel -Value $Identity) {
        throw [System.ArgumentException]::new("SAFETY_BLOCK: SQL server identity contains forbidden token 'Personnel'.")
    }
    $value = $Identity.Trim()
    if ($AllowDryRunPlaceholder -and ($value -ceq $script:HrDryRunServerIdentity)) {
        return $value
    }
    if ($value -notmatch $script:HrLocalDbServerIdentityPattern) {
        throw [System.ArgumentException]::new("SAFETY_BLOCK: SQL server identity '$value' is not a LocalDB identity (expected MACHINE\LOCALDB#<hex>).")
    }
    return $value
}

function Build-HrServerIdentityProbeScript {
    [CmdletBinding()]
    param()

    $guardHeader = Get-HrSqlInstanceGuardHeader
    $body = @"
$guardHeader
SELECT N'HR_SERVER_IDENTITY=' + CONVERT(nvarchar(256), SERVERPROPERTY('ServerName')) + N'|';
GO
"@
    return $body
}

function Get-HrServerIdentityFromSqlCmdOutput {
    [CmdletBinding()]
    param(
        [AllowEmptyString()]
        [string]$Output
    )

    $m = [regex]::Matches([string]$Output, 'HR_SERVER_IDENTITY=([^|\r\n]+)\|')
    if ($m.Count -ne 1) {
        throw [System.InvalidOperationException]::new('SAFETY_BLOCK: Could not read exactly one SERVERPROPERTY(''ServerName'') value from (localdb)\HRSmoke.')
    }
    return (Assert-HrSafeServerIdentity -Identity $m[0].Groups[1].Value.Trim())
}

function Set-HrSqlContractEnvironment {
    <#
    .SYNOPSIS
        Writes the exact SqlFixtureSafety contract variables into a child env map.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [hashtable]$EnvironmentMap,

        [Parameter(Mandatory = $true)]
        [string]$ConnectionString,

        [Parameter(Mandatory = $true)]
        [string]$ServerIdentity,

        [switch]$AllowDryRunPlaceholder
    )

    $null = Assert-HrSafeCatalogConnectionString -ConnectionString $ConnectionString
    $identity = Assert-HrSafeServerIdentity -Identity $ServerIdentity -AllowDryRunPlaceholder:$AllowDryRunPlaceholder

    $EnvironmentMap[$script:HrLegacyOptInVariable] = $script:HrLegacyOptInValue
    $EnvironmentMap[$script:HrLegacyConnectionVariable] = $ConnectionString
    $EnvironmentMap[$script:HrLegacyServerIdentityVariable] = $identity
    $EnvironmentMap[$script:HrLifetimeOptInVariable] = $script:HrLifetimeOptInValue
    $EnvironmentMap[$script:HrLifetimeConnectionVariable] = $ConnectionString
    $EnvironmentMap[$script:HrLifetimeServerIdentityVariable] = $identity

    foreach ($key in @($EnvironmentMap.Keys)) {
        if (Test-HrContainsPersonnel -Value ([string]$EnvironmentMap[$key])) {
            throw [System.ArgumentException]::new("SAFETY_BLOCK: Environment variable '$key' contains forbidden token 'Personnel'.")
        }
    }
    return $EnvironmentMap
}

function Build-HrEffectiveTestFilter {
    <#
    .SYNOPSIS
        With -EnableSql, excludes Recovery_sql_variables_stay_unset (it asserts
        HR_TEST_SQL is unset and would fail falsely). Offline: filter unchanged.
    #>
    [CmdletBinding()]
    param(
        [AllowEmptyString()]
        [string]$Filter = '',

        [bool]$EnableSql = $false
    )

    if (-not $EnableSql) {
        return $Filter
    }
    $exclusion = 'FullyQualifiedName!~' + $script:HrRecoveryVariablesTestName
    if ([string]::IsNullOrWhiteSpace($Filter)) {
        return $exclusion
    }
    if ($Filter -match ('!~\s*[A-Za-z0-9_.]*' + [regex]::Escape($script:HrRecoveryVariablesTestName))) {
        return $Filter
    }
    return ('({0})&{1}' -f $Filter.Trim(), $exclusion)
}

function Build-HrSqlLifecycleScript {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [ValidateSet('CreateOrReset', 'Drop')]
        [string]$Mode,

        [Parameter(Mandatory = $true)]
        [string]$DisposableDbName,

        [switch]$ResetIfExists
    )

    $null = Assert-HrSafeSqlTarget -SqlInstance '(localdb)\HRSmoke' -DisposableDbName $DisposableDbName

    $guardHeader = Get-HrSqlInstanceGuardHeader

    if ($Mode -eq 'CreateOrReset') {
        $dropBlock = ''
        if ($ResetIfExists) {
            $dropBlock = @"
IF DB_ID(N'$DisposableDbName') IS NOT NULL
BEGIN
    ALTER DATABASE [$DisposableDbName] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE [$DisposableDbName];
END
"@
        }
        else {
            $dropBlock = @"
IF DB_ID(N'$DisposableDbName') IS NOT NULL
BEGIN
    RAISERROR(N'ABORTED: Disposable database [$DisposableDbName] already exists. Pass -ResetDisposableDb to recreate it.', 16, 1);
    SET NOEXEC ON;
END
"@
        }

        $body = @"
$guardHeader
$dropBlock
IF DB_ID(N'$DisposableDbName') IS NULL
BEGIN
    CREATE DATABASE [$DisposableDbName];
END
GO
"@
        return $body
    }
    else {
        $body = @"
$guardHeader
IF DB_ID(N'$DisposableDbName') IS NOT NULL
BEGIN
    ALTER DATABASE [$DisposableDbName] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE [$DisposableDbName];
END
GO
"@
        return $body
    }
}

function Get-HrTrxSummary {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$TrxPath
    )

    if (-not (Test-Path -LiteralPath $TrxPath -PathType Leaf)) {
        return [PSCustomObject]@{
            Executed    = $false
            Total       = 0
            Passed      = 0
            Failed      = 0
            Skipped     = 0
            DurationSec = 0.0
            FailedTests = @()
            SkipReasons = @()
        }
    }

    [xml]$xml = Get-Content -LiteralPath $TrxPath -Raw -Encoding UTF8
    $nsMgr = New-Object System.Xml.XmlNamespaceManager($xml.NameTable)
    $nsMgr.AddNamespace('t', 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010')

    $results = @($xml.SelectNodes('//t:UnitTestResult', $nsMgr))
    $passed = 0
    $failed = 0
    $skipped = 0
    $failedTests = @()
    $skipMap = @{}

    foreach ($node in $results) {
        $outcome = [string]$node.GetAttribute('outcome')
        $testName = [string]$node.GetAttribute('testName')
        if ($outcome -eq 'Passed') {
            $passed++
        }
        elseif ($outcome -eq 'Failed' -or $outcome -eq 'Timeout' -or $outcome -eq 'Aborted') {
            $failed++
            if (@($failedTests).Count -lt 10) {
                $failedTests += $testName
            }
        }
        else {
            $skipped++
            $reason = ''
            $errMsgNode = $node.SelectSingleNode('t:Output/t:ErrorInfo/t:Message', $nsMgr)
            if ($null -ne $errMsgNode -and -not [string]::IsNullOrWhiteSpace($errMsgNode.InnerText)) {
                $reason = $errMsgNode.InnerText
            }
            else {
                $stdOutNode = $node.SelectSingleNode('t:Output/t:StdOut', $nsMgr)
                if ($null -ne $stdOutNode -and -not [string]::IsNullOrWhiteSpace($stdOutNode.InnerText)) {
                    $reason = $stdOutNode.InnerText
                }
            }
            $reason = ($reason -replace '[\r\n]+', ' ').Trim()
            if ([string]::IsNullOrWhiteSpace($reason)) {
                $reason = '(no reason recorded)'
            }
            if ($reason.Length -gt 140) {
                $reason = $reason.Substring(0, 137) + '...'
            }
            if ($skipMap.ContainsKey($reason)) {
                $skipMap[$reason] = [int]$skipMap[$reason] + 1
            }
            else {
                $skipMap[$reason] = 1
            }
        }
    }

    $durationSec = 0.0
    $timesNode = $xml.SelectSingleNode('//t:Times', $nsMgr)
    if ($null -ne $timesNode) {
        $startStr = [string]$timesNode.GetAttribute('start')
        $finishStr = [string]$timesNode.GetAttribute('finish')
        $startDt = [datetimeoffset]::MinValue
        $finishDt = [datetimeoffset]::MinValue
        if ([datetimeoffset]::TryParse($startStr, [ref]$startDt) -and [datetimeoffset]::TryParse($finishStr, [ref]$finishDt)) {
            $durationSec = [math]::Round(($finishDt - $startDt).TotalSeconds, 2)
        }
    }

    $skipList = @()
    foreach ($entry in ($skipMap.GetEnumerator() | Sort-Object -Property Value -Descending)) {
        $skipList += [PSCustomObject]@{
            Count  = [int]$entry.Value
            Reason = [string]$entry.Key
        }
    }

    return [PSCustomObject]@{
        Executed    = $true
        Total       = ($passed + $failed + $skipped)
        Passed      = $passed
        Failed      = $failed
        Skipped     = $skipped
        DurationSec = $durationSec
        FailedTests = @($failedTests)
        SkipReasons = @($skipList)
    }
}

function Format-HrCompactSummary {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [PSCustomObject]$Summary,

        [ValidateSet('Compact', 'Json')]
        [string]$OutputFormat = 'Compact'
    )

    if ($OutputFormat -eq 'Json') {
        return ($Summary | ConvertTo-Json -Depth 6)
    }

    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add('HARNESS=HR-VAL-V1')
    $lines.Add(('VERDICT={0}' -f $Summary.Verdict))
    $lines.Add(('HEAD={0}' -f $Summary.Head))
    $lines.Add(('PARENT={0}' -f $Summary.Parent))
    $lines.Add(('PARENT_MATCH={0}' -f $Summary.ParentMatch))
    $lines.Add(('STATUS={0}' -f $Summary.GitStatus))
    $lines.Add(('FSCK={0}' -f $Summary.GitFsck))
    $lines.Add(('SDK={0}' -f $Summary.DotnetSdk))
    $lines.Add(('OS={0}' -f $Summary.OsVersion))
    $lines.Add(('RESTORE={0}' -f $Summary.RestoreStatus))
    $lines.Add(('BUILD={0}(exit={1},warn={2},err={3},sec={4})' -f $Summary.BuildStatus, $Summary.BuildExitCode, $Summary.BuildWarnings, $Summary.BuildErrors, $Summary.BuildSeconds))

    if ($null -ne $Summary.FullTests -and $Summary.FullTests.Executed) {
        $lines.Add(('FULL_TESTS=pass={0},fail={1},skip={2},total={3},sec={4}' -f $Summary.FullTests.Passed, $Summary.FullTests.Failed, $Summary.FullTests.Skipped, $Summary.FullTests.Total, $Summary.FullTests.DurationSec))
        if (@($Summary.FullTests.SkipReasons).Count -gt 0) {
            $reasonParts = @()
            foreach ($r in $Summary.FullTests.SkipReasons) {
                $reasonParts += ('{0}x:{1}' -f $r.Count, $r.Reason)
            }
            $lines.Add(('SKIP_REASONS={0}' -f ($reasonParts -join '; ')))
        }
        if (@($Summary.FullTests.FailedTests).Count -gt 0) {
            $lines.Add(('FULL_FAILED={0}' -f ($Summary.FullTests.FailedTests -join ',')))
        }
    }
    else {
        $lines.Add('FULL_TESTS=SKIPPED')
    }

    if ($null -ne $Summary.FocusedTests -and $Summary.FocusedTests.Executed) {
        $lines.Add(('FOCUSED_TESTS=pass={0},fail={1},skip={2},total={3},sec={4},filter={5}' -f $Summary.FocusedTests.Passed, $Summary.FocusedTests.Failed, $Summary.FocusedTests.Skipped, $Summary.FocusedTests.Total, $Summary.FocusedTests.DurationSec, $Summary.Filter))
        if (@($Summary.FocusedTests.FailedTests).Count -gt 0) {
            $lines.Add(('FOCUSED_FAILED={0}' -f ($Summary.FocusedTests.FailedTests -join ',')))
        }
    }
    else {
        $lines.Add('FOCUSED_TESTS=SKIPPED')
    }

    $lines.Add(('SQL_MODE={0}' -f $Summary.SqlMode))
    if (-not [string]::IsNullOrWhiteSpace($Summary.Notes)) {
        $lines.Add(('NOTES={0}' -f $Summary.Notes))
    }
    $lines.Add(('LOG_DIR={0}' -f $Summary.LogDir))

    return ($lines -join [Environment]::NewLine)
}

function Resolve-HrSqlCmdPath {
    [CmdletBinding()]
    param()
    $preferred = 'C:\Program Files\Microsoft SQL Server\Client SDK\ODBC\170\Tools\Binn\SQLCMD.EXE'
    if (Test-Path -LiteralPath $preferred -PathType Leaf) {
        return $preferred
    }
    $cmd = Get-Command -Name 'sqlcmd' -ErrorAction SilentlyContinue
    if ($null -ne $cmd) {
        return $cmd.Source
    }
    return $null
}

function Invoke-HrProcess {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$FileName,

        [Parameter(Mandatory = $true)]
        [string]$Arguments,

        [Parameter(Mandatory = $true)]
        [string]$WorkingDirectory,

        [hashtable]$Environment = $null,

        [string]$LogFile = ''
    )

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $FileName
    $psi.Arguments = $Arguments
    $psi.WorkingDirectory = $WorkingDirectory
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true

    if ($null -ne $Environment) {
        $psi.EnvironmentVariables.Clear()
        foreach ($k in $Environment.Keys) {
            $psi.EnvironmentVariables[$k] = [string]$Environment[$k]
        }
    }

    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    $null = $proc.Start()
    $errTask = $proc.StandardError.ReadToEndAsync()
    $stdout = $proc.StandardOutput.ReadToEnd()
    $stderr = $errTask.GetAwaiter().GetResult()
    $proc.WaitForExit()
    $sw.Stop()

    if (-not [string]::IsNullOrWhiteSpace($LogFile)) {
        $combined = $stdout
        if (-not [string]::IsNullOrEmpty($stderr)) {
            $combined = $combined + [Environment]::NewLine + '--- STDERR ---' + [Environment]::NewLine + $stderr
        }
        [System.IO.File]::WriteAllText($LogFile, $combined, [System.Text.Encoding]::UTF8)
    }

    return [PSCustomObject]@{
        ExitCode = $proc.ExitCode
        StdOut   = $stdout
        StdErr   = $stderr
        Seconds  = [math]::Round($sw.Elapsed.TotalSeconds, 2)
    }
}

function Invoke-HrSqlCmdSafe {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$SqlFilePath,

        [Parameter(Mandatory = $true)]
        [string]$WorkingDirectory,

        [Parameter(Mandatory = $true)]
        [string]$LogFile
    )

    if (-not (Test-Path -LiteralPath $SqlFilePath -PathType Leaf)) {
        throw [System.IO.FileNotFoundException]::new("SQL script file not found: $SqlFilePath")
    }

    $sqlCmdPath = Resolve-HrSqlCmdPath
    if ([string]::IsNullOrWhiteSpace($sqlCmdPath)) {
        throw [System.InvalidOperationException]::new('sqlcmd.exe was not found on this machine.')
    }

    $args = '-S "(localdb)\HRSmoke" -d master -E -f 65001 -b -r1 -l 15 -t 60 -X -i "{0}"' -f $SqlFilePath
    return (Invoke-HrProcess -FileName $sqlCmdPath -Arguments $args -WorkingDirectory $WorkingDirectory -LogFile $LogFile)
}

if ($LoadFunctionsOnly) {
    return
}

# ============================================================================
# MAIN EXECUTION
# ============================================================================

if ([string]::IsNullOrWhiteSpace($RepoPath)) {
    $probeDir = if (-not [string]::IsNullOrWhiteSpace($PSScriptRoot)) { $PSScriptRoot } else { (Get-Location).Path }
    $topRes = Invoke-HrProcess -FileName 'git' -Arguments 'rev-parse --show-toplevel' -WorkingDirectory $probeDir
    if ($topRes.ExitCode -ne 0) {
        throw "Failed to resolve git repository root from '$probeDir'. Pass -RepoPath explicitly."
    }
    $RepoPath = $topRes.StdOut.Trim()
}
$RepoPath = (Resolve-Path -LiteralPath $RepoPath).Path

if ([string]::IsNullOrWhiteSpace($LogDir)) {
    $stamp = (Get-Date).ToString('yyyyMMdd_HHmmss', [System.Globalization.CultureInfo]::InvariantCulture)
    $LogDir = Join-Path ([System.IO.Path]::GetTempPath()) ('hr-val-logs-' + $stamp)
}
$null = New-Item -ItemType Directory -Path $LogDir -Force

$workDir = $RepoPath
$createdWorktree = $false
$createdDisposableDb = $false
$resolvedDisposableDb = ''
$notes = New-Object System.Collections.Generic.List[string]

try {
    # 1. Optional isolated detached worktree
    if ($UseDetachedWorktree) {
        if ([string]::IsNullOrWhiteSpace($WorkRoot)) {
            $WorkRoot = Join-Path ([System.IO.Path]::GetTempPath()) 'hr-val-worktrees'
        }
        $null = New-Item -ItemType Directory -Path $WorkRoot -Force
        $wtName = 'wt-' + (Get-Date).ToString('yyyyMMdd_HHmmss', [System.Globalization.CultureInfo]::InvariantCulture) + '-' + [System.Guid]::NewGuid().ToString('N').Substring(0, 6)
        $workDir = Join-Path $WorkRoot $wtName
        $wtRes = Invoke-HrProcess -FileName 'git' -Arguments ('worktree add --detach "{0}" "{1}"' -f $workDir, $TargetRef) -WorkingDirectory $RepoPath -LogFile (Join-Path $LogDir 'git-worktree.log')
        if ($wtRes.ExitCode -ne 0) {
            throw "git worktree add failed (exit $($wtRes.ExitCode)): $($wtRes.StdErr.Trim())"
        }
        $createdWorktree = $true
    }

    # 2. Git identity, status, fsck, environment metadata
    $headRes = Invoke-HrProcess -FileName 'git' -Arguments 'rev-parse HEAD' -WorkingDirectory $workDir
    $headSha = $headRes.StdOut.Trim()
    $parentRes = Invoke-HrProcess -FileName 'git' -Arguments 'rev-parse HEAD^' -WorkingDirectory $workDir
    $parentSha = if ($parentRes.ExitCode -eq 0) { $parentRes.StdOut.Trim() } else { 'NONE' }

    $parentMatch = 'SKIPPED'
    if (-not [string]::IsNullOrWhiteSpace($ExpectedParent)) {
        if ($parentSha -ieq $ExpectedParent.Trim()) {
            $parentMatch = 'MATCH'
        }
        else {
            $parentMatch = 'MISMATCH'
            $notes.Add("ExpectedParent=$ExpectedParent ActualParent=$parentSha")
        }
    }

    $statusRes = Invoke-HrProcess -FileName 'git' -Arguments 'status --porcelain' -WorkingDirectory $workDir
    $dirtyLines = @($statusRes.StdOut -split '[\r\n]+' | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    $gitStatus = if (@($dirtyLines).Count -eq 0) { 'CLEAN' } else { 'DIRTY({0})' -f @($dirtyLines).Count }

    $fsckRes = Invoke-HrProcess -FileName 'git' -Arguments 'fsck --no-dangling' -WorkingDirectory $workDir -LogFile (Join-Path $LogDir 'git-fsck.log')
    $gitFsck = if ($fsckRes.ExitCode -eq 0) { 'OK' } else { 'FAIL' }

    $dotnetCmd = Get-Command -Name 'dotnet' -ErrorAction SilentlyContinue
    $dotnetSdk = 'NOT_FOUND'
    if ($null -ne $dotnetCmd) {
        $sdkRes = Invoke-HrProcess -FileName $dotnetCmd.Source -Arguments '--version' -WorkingDirectory $workDir
        if ($sdkRes.ExitCode -eq 0) {
            $dotnetSdk = $sdkRes.StdOut.Trim()
        }
    }
    $osVersion = [System.Environment]::OSVersion.VersionString

    # 3. Prepare SQL mode vs Offline mode
    $childEnv = Get-HrSanitizedOfflineEnvironment
    $sqlModeLabel = 'OFF'
    $connString = ''

    if ($EnableSql) {
        $useCustomDisposableDb = ((-not [string]::IsNullOrWhiteSpace($DisposableDbName)) -or [bool]$ResetDisposableDb -or (-not [string]::IsNullOrWhiteSpace($SqlSchemaScript)))
        if ([string]::IsNullOrWhiteSpace($DisposableDbName)) {
            $resolvedDisposableDb = New-HrDisposableDbName
        }
        else {
            $resolvedDisposableDb = $DisposableDbName
        }

        $schemaContent = ''
        if (-not [string]::IsNullOrWhiteSpace($SqlSchemaScript)) {
            if (-not (Test-Path -LiteralPath $SqlSchemaScript -PathType Leaf)) {
                throw "SqlSchemaScript not found: $SqlSchemaScript"
            }
            $schemaContent = Get-Content -LiteralPath $SqlSchemaScript -Raw -Encoding UTF8
        }

        $null = Assert-HrSafeSqlTarget `
            -SqlInstance $SqlInstance `
            -DisposableDbName $resolvedDisposableDb `
            -FilePath $SqlSchemaScript `
            -SqlScriptContent $schemaContent

        $connString = Build-HrCatalogConnectionString -SqlInstance $SqlInstance
        $customDbConnString = Build-HrDisposableConnectionString -SqlInstance $SqlInstance -DisposableDbName $resolvedDisposableDb

        $identityForEnv = $script:HrDryRunServerIdentity
        if (-not [string]::IsNullOrWhiteSpace($SqlServerIdentityOverride)) {
            $identityForEnv = Assert-HrSafeServerIdentity -Identity $SqlServerIdentityOverride -AllowDryRunPlaceholder:$DryRunSql
        }
        $null = Set-HrSqlContractEnvironment -EnvironmentMap $childEnv -ConnectionString $connString -ServerIdentity $identityForEnv -AllowDryRunPlaceholder

        # Legacy unhardened SqlServerFixture.cs static pre-flight guard
        $fixturePath = Join-Path $workDir 'HR.Tests\SqlServerFixture.cs'
        if (-not (Test-Path -LiteralPath $fixturePath -PathType Leaf)) {
            $fixturePath = Join-Path $workDir 'HR.Tests/SqlServerFixture.cs'
        }
        $legacyFixtureDetected = $false
        if (Test-Path -LiteralPath $fixturePath -PathType Leaf) {
            $fixtureText = Get-Content -LiteralPath $fixturePath -Raw -Encoding UTF8
            if (($fixtureText -imatch 'DROP\s+DATABASE\s+\[?Personnel\]?') -or ($fixtureText -imatch 'CREATE\s+DATABASE\s+\[?Personnel\]?')) {
                $legacyFixtureDetected = $true
            }
        }

        $createSql = Build-HrSqlLifecycleScript -Mode 'CreateOrReset' -DisposableDbName $resolvedDisposableDb -ResetIfExists:$ResetDisposableDb
        $dropSql = Build-HrSqlLifecycleScript -Mode 'Drop' -DisposableDbName $resolvedDisposableDb
        $identityProbeSql = Build-HrServerIdentityProbeScript

        if ($DryRunSql) {
            $customLabel = if ($useCustomDisposableDb) { $resolvedDisposableDb } else { 'none' }
            $sqlModeLabel = 'DRY_RUN(instance=(localdb)\HRSmoke,catalog=master,identity={0},customDb={1},reset={2},cleanup={3})' -f $childEnv[$script:HrLegacyServerIdentityVariable], $customLabel, [bool]$ResetDisposableDb, (-not [bool]$KeepDisposableDb)
            if ($legacyFixtureDetected -and [string]::IsNullOrWhiteSpace($Filter)) {
                $notes.Add('LEGACY_SQL_FIXTURE_DETECTED: pass -Filter or merge hardened SqlServerFixture before live -EnableSql')
            }
            $planText = @"
=== HR VALIDATION HARNESS SQL DRY-RUN PLAN ===
Instance:         (localdb)\HRSmoke
DisposableDbName: $resolvedDisposableDb
ResetDisposable:  $([bool]$ResetDisposableDb)
KeepDisposable:   $([bool]$KeepDisposableDb)
SchemaScript:     $SqlSchemaScript
UseCustomDisposableDb: $useCustomDisposableDb
CustomDbConnection: $customDbConnString
ConnectionString: $connString
Env.HR_TEST_SQL:                        $($childEnv['HR_TEST_SQL'])
Env.HR_TEST_SQL_OPT_IN:                 $($childEnv['HR_TEST_SQL_OPT_IN'])
Env.HR_TEST_SQL_SERVER_IDENTITY:        $($childEnv['HR_TEST_SQL_SERVER_IDENTITY'])
Env.HR_DI_LIFETIME_SQL:                 $($childEnv['HR_DI_LIFETIME_SQL'])
Env.HR_DI_LIFETIME_SQL_OPT_IN:          $($childEnv['HR_DI_LIFETIME_SQL_OPT_IN'])
Env.HR_DI_LIFETIME_SQL_SERVER_IDENTITY: $($childEnv['HR_DI_LIFETIME_SQL_SERVER_IDENTITY'])
EffectiveFullFilter:                    $(Build-HrEffectiveTestFilter -Filter '' -EnableSql $true)
EffectiveFocusedFilter:                 $(if ([string]::IsNullOrWhiteSpace($Filter)) { '(none)' } else { Build-HrEffectiveTestFilter -Filter $Filter -EnableSql $true })
LegacyFixtureGuard:            $(if ($legacyFixtureDetected) { 'DETECTED_UNHARDENED_FIXTURE' } else { 'CLEAN' })
SqlCmdCommand:                 sqlcmd -S "(localdb)\HRSmoke" -d master -E -f 65001 -b -r1 -l 15 -t 60 -X -i <script>

--- SERVER IDENTITY PROBE T-SQL (not executed in dry-run) ---
$identityProbeSql

--- CUSTOM DISPOSABLE DB CREATE/RESET T-SQL (only when -DisposableDbName/-ResetDisposableDb/-SqlSchemaScript) ---
$createSql

--- CLEANUP DROP T-SQL ---
$dropSql
"@
            [System.IO.File]::WriteAllText((Join-Path $LogDir 'sql-dry-run.txt'), $planText, [System.Text.Encoding]::UTF8)

            $drySummary = [PSCustomObject]@{
                Verdict       = 'DRY_RUN'
                Head          = $headSha
                Parent        = $parentSha
                ParentMatch   = $parentMatch
                GitStatus     = $gitStatus
                GitFsck       = $gitFsck
                DotnetSdk     = $dotnetSdk
                OsVersion     = $osVersion
                RestoreStatus = 'SKIPPED'
                BuildStatus   = 'SKIPPED'
                BuildExitCode = 0
                BuildWarnings = 0
                BuildErrors   = 0
                BuildSeconds  = 0.0
                FullTests     = [PSCustomObject]@{ Executed = $false; Total = 0; Passed = 0; Failed = 0; Skipped = 0; DurationSec = 0.0; FailedTests = @(); SkipReasons = @() }
                FocusedTests  = [PSCustomObject]@{ Executed = $false; Total = 0; Passed = 0; Failed = 0; Skipped = 0; DurationSec = 0.0; FailedTests = @(); SkipReasons = @() }
                Filter        = $Filter
                SqlMode       = $sqlModeLabel
                Notes         = ($notes -join '; ')
                LogDir        = $LogDir
            }
            $formattedDry = Format-HrCompactSummary -Summary $drySummary -OutputFormat $OutputFormat
            [System.IO.File]::WriteAllText((Join-Path $LogDir 'summary.txt'), (Format-HrCompactSummary -Summary $drySummary -OutputFormat 'Compact'), [System.Text.Encoding]::UTF8)
            [System.IO.File]::WriteAllText((Join-Path $LogDir 'summary.json'), (Format-HrCompactSummary -Summary $drySummary -OutputFormat 'Json'), [System.Text.Encoding]::UTF8)
            Write-Output $formattedDry
            exit 0
        }

        if ($legacyFixtureDetected -and [string]::IsNullOrWhiteSpace($Filter)) {
            throw "SAFETY_BLOCK: Checked-out HR.Tests/SqlServerFixture.cs still contains legacy DROP/CREATE DATABASE Personnel. Pass a focused -Filter excluding legacy SqlServerFixture tests, or run on a commit with hardened SqlServerFixture."
        }

        # Capture SERVERPROPERTY('ServerName') through the audited 4-part LocalDB guard.
        $probeSqlFile = Join-Path $LogDir 'sql-identity-probe.sql'
        [System.IO.File]::WriteAllText($probeSqlFile, $identityProbeSql, [System.Text.Encoding]::UTF8)
        $probeRes = Invoke-HrSqlCmdSafe -SqlFilePath $probeSqlFile -WorkingDirectory $workDir -LogFile (Join-Path $LogDir 'sql-identity-probe.log')
        if ($probeRes.ExitCode -ne 0) {
            throw "SAFETY_BLOCK: (localdb)\HRSmoke identity probe failed (exit $($probeRes.ExitCode)). See $(Join-Path $LogDir 'sql-identity-probe.log')."
        }
        $liveIdentity = Get-HrServerIdentityFromSqlCmdOutput -Output $probeRes.StdOut
        if ((-not [string]::IsNullOrWhiteSpace($SqlServerIdentityOverride)) -and ($liveIdentity -ine $SqlServerIdentityOverride.Trim())) {
            throw "SAFETY_BLOCK: Live SERVERPROPERTY('ServerName') '$liveIdentity' does not match -SqlServerIdentityOverride '$SqlServerIdentityOverride'."
        }
        $null = Set-HrSqlContractEnvironment -EnvironmentMap $childEnv -ConnectionString $connString -ServerIdentity $liveIdentity

        $customLabel = if ($useCustomDisposableDb) { $resolvedDisposableDb } else { 'none' }
        $sqlModeLabel = 'LIVE(instance=(localdb)\HRSmoke,catalog=master,identity={0},customDb={1},reset={2},cleanup={3})' -f $liveIdentity, $customLabel, [bool]$ResetDisposableDb, (-not [bool]$KeepDisposableDb)
        if ($useCustomDisposableDb) {
            $createSqlFile = Join-Path $LogDir 'sql-create.sql'
            [System.IO.File]::WriteAllText($createSqlFile, $createSql, [System.Text.Encoding]::UTF8)
            $sqlCreateRes = Invoke-HrSqlCmdSafe -SqlFilePath $createSqlFile -WorkingDirectory $workDir -LogFile (Join-Path $LogDir 'sql-create.log')
            if ($sqlCreateRes.ExitCode -ne 0) {
                throw "Disposable DB creation failed (exit $($sqlCreateRes.ExitCode)). See $(Join-Path $LogDir 'sql-create.log')."
            }
            $createdDisposableDb = $true
        }

        if (-not [string]::IsNullOrWhiteSpace($SqlSchemaScript)) {
            $schemaRes = Invoke-HrSqlCmdSafe -SqlFilePath $SqlSchemaScript -WorkingDirectory $workDir -LogFile (Join-Path $LogDir 'sql-schema.log')
            if ($schemaRes.ExitCode -ne 0) {
                throw "SqlSchemaScript execution failed (exit $($schemaRes.ExitCode)). See $(Join-Path $LogDir 'sql-schema.log')."
            }
        }
    }

    if ($null -eq $dotnetCmd) {
        throw 'dotnet SDK was not found on PATH.'
    }

    # Resolve solution or test project target
    $slnFiles = @(Get-ChildItem -LiteralPath $workDir -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension -ieq '.slnx' -or $_.Extension -ieq '.sln' } | Sort-Object -Property Name)
    $buildTarget = if (@($slnFiles).Count -gt 0) { $slnFiles[0].FullName } else { Join-Path $workDir 'HR.Tests/HR.Tests.csproj' }

    # 4. Restore
    $restoreStatus = 'SKIPPED'
    $restoreOk = $true
    if (-not $SkipRestore) {
        $restoreRes = Invoke-HrProcess -FileName $dotnetCmd.Source -Arguments ('restore "{0}" --verbosity minimal' -f $buildTarget) -WorkingDirectory $workDir -Environment $childEnv -LogFile (Join-Path $LogDir 'restore.log')
        if ($restoreRes.ExitCode -eq 0) {
            $restoreStatus = 'OK'
        }
        else {
            $restoreStatus = 'FAIL({0})' -f $restoreRes.ExitCode
            $restoreOk = $false
        }
    }

    # 5. Release Build with TreatWarningsAsErrors=true
    $buildArgs = if ($SkipRestore) {
        'build "{0}" -c Release -p:TreatWarningsAsErrors=true --verbosity minimal' -f $buildTarget
    }
    else {
        'build "{0}" -c Release --no-restore -p:TreatWarningsAsErrors=true --verbosity minimal' -f $buildTarget
    }
    $buildRes = Invoke-HrProcess -FileName $dotnetCmd.Source -Arguments $buildArgs -WorkingDirectory $workDir -Environment $childEnv -LogFile (Join-Path $LogDir 'build.log')
    $buildWarn = 0
    $buildErr = 0
    $warnMatches = [regex]::Matches($buildRes.StdOut, '(\d+)\s+Warning\(s\)')
    if ($warnMatches.Count -gt 0) {
        $buildWarn = [int]$warnMatches[$warnMatches.Count - 1].Groups[1].Value
    }
    $errMatches = [regex]::Matches($buildRes.StdOut, '(\d+)\s+Error\(s\)')
    if ($errMatches.Count -gt 0) {
        $buildErr = [int]$errMatches[$errMatches.Count - 1].Groups[1].Value
    }
    $buildStatus = if ($buildRes.ExitCode -eq 0) { 'OK' } else { 'FAIL' }

    # 6. Full Test Suite
    $fullSummary = [PSCustomObject]@{ Executed = $false; Total = 0; Passed = 0; Failed = 0; Skipped = 0; DurationSec = 0.0; FailedTests = @(); SkipReasons = @() }
    $fullExit = 0
    if ($buildRes.ExitCode -eq 0 -and -not $SkipFullSuite) {
        $fullTrx = Join-Path $LogDir 'full-tests.trx'
        $fullFilter = Build-HrEffectiveTestFilter -Filter '' -EnableSql ([bool]$EnableSql)
        $fullFilterArg = if ([string]::IsNullOrWhiteSpace($fullFilter)) { '' } else { ' --filter "{0}"' -f $fullFilter }
        $fullArgs = 'test "{0}" -c Release --no-build{2} --logger "trx;LogFileName=full-tests.trx" --results-directory "{1}" --verbosity minimal' -f $buildTarget, $LogDir, $fullFilterArg
        $fullRes = Invoke-HrProcess -FileName $dotnetCmd.Source -Arguments $fullArgs -WorkingDirectory $workDir -Environment $childEnv -LogFile (Join-Path $LogDir 'full-tests.log')
        $fullExit = $fullRes.ExitCode
        $fullSummary = Get-HrTrxSummary -TrxPath $fullTrx
    }

    # 7. Focused Test Suite
    $focusedSummary = [PSCustomObject]@{ Executed = $false; Total = 0; Passed = 0; Failed = 0; Skipped = 0; DurationSec = 0.0; FailedTests = @(); SkipReasons = @() }
    $focusedExit = 0
    if ($buildRes.ExitCode -eq 0 -and -not [string]::IsNullOrWhiteSpace($Filter)) {
        $focusedTrx = Join-Path $LogDir 'focused-tests.trx'
        $focusedArgs = 'test "{0}" -c Release --no-build --filter "{1}" --logger "trx;LogFileName=focused-tests.trx" --results-directory "{2}" --verbosity minimal' -f $buildTarget, (Build-HrEffectiveTestFilter -Filter $Filter -EnableSql ([bool]$EnableSql)), $LogDir
        $focusedRes = Invoke-HrProcess -FileName $dotnetCmd.Source -Arguments $focusedArgs -WorkingDirectory $workDir -Environment $childEnv -LogFile (Join-Path $LogDir 'focused-tests.log')
        $focusedExit = $focusedRes.ExitCode
        $focusedSummary = Get-HrTrxSummary -TrxPath $focusedTrx
    }

    # 8. Verdict
    $verdict = 'PASS'
    if ($parentMatch -eq 'MISMATCH' -or $gitFsck -ne 'OK') {
        $verdict = 'BLOCKED'
    }
    elseif (-not $restoreOk -or $buildRes.ExitCode -ne 0 -or $fullExit -ne 0 -or $focusedExit -ne 0 -or $fullSummary.Failed -gt 0 -or $focusedSummary.Failed -gt 0) {
        $verdict = 'FAIL'
    }

    $summary = [PSCustomObject]@{
        Verdict       = $verdict
        Head          = $headSha
        Parent        = $parentSha
        ParentMatch   = $parentMatch
        GitStatus     = $gitStatus
        GitFsck       = $gitFsck
        DotnetSdk     = $dotnetSdk
        OsVersion     = $osVersion
        RestoreStatus = $restoreStatus
        BuildStatus   = $buildStatus
        BuildExitCode = $buildRes.ExitCode
        BuildWarnings = $buildWarn
        BuildErrors   = $buildErr
        BuildSeconds  = $buildRes.Seconds
        FullTests     = $fullSummary
        FocusedTests  = $focusedSummary
        Filter        = $Filter
        SqlMode       = $sqlModeLabel
        Notes         = ($notes -join '; ')
        LogDir        = $LogDir
    }

    [System.IO.File]::WriteAllText((Join-Path $LogDir 'summary.txt'), (Format-HrCompactSummary -Summary $summary -OutputFormat 'Compact'), [System.Text.Encoding]::UTF8)
    [System.IO.File]::WriteAllText((Join-Path $LogDir 'summary.json'), (Format-HrCompactSummary -Summary $summary -OutputFormat 'Json'), [System.Text.Encoding]::UTF8)

    Write-Output (Format-HrCompactSummary -Summary $summary -OutputFormat $OutputFormat)
    if ($verdict -eq 'PASS') {
        exit 0
    }
    exit 1
}
finally {
    if ($createdDisposableDb -and -not $KeepDisposableDb -and -not $DryRunSql) {
        try {
            $dropSql = Build-HrSqlLifecycleScript -Mode 'Drop' -DisposableDbName $resolvedDisposableDb
            $dropSqlFile = Join-Path $LogDir 'sql-drop.sql'
            [System.IO.File]::WriteAllText($dropSqlFile, $dropSql, [System.Text.Encoding]::UTF8)
            $null = Invoke-HrSqlCmdSafe -SqlFilePath $dropSqlFile -WorkingDirectory $RepoPath -LogFile (Join-Path $LogDir 'sql-drop.log')
        }
        catch {
            [Console]::Error.WriteLine("CLEANUP_WARNING: Failed to drop disposable database '$resolvedDisposableDb': $($_.Exception.Message)")
        }
    }

    if ($createdWorktree -and (Test-Path -LiteralPath $workDir)) {
        try {
            $null = Invoke-HrProcess -FileName 'git' -Arguments ('worktree remove --force "{0}"' -f $workDir) -WorkingDirectory $RepoPath
        }
        catch {
            [Console]::Error.WriteLine("CLEANUP_WARNING: Failed to remove detached worktree '$workDir': $($_.Exception.Message)")
        }
    }
}
