#Requires -Version 7.0
<#
.SYNOPSIS
  TASK-UI-VALIDATION-003 hardened Windows validation harness (validation only:
  no source edits, no commits, no push, no SQL connection, no SqlServerFixture execution).

.DESCRIPTION
  REQUIRES PowerShell 7.0 or later (run with `pwsh`, NOT `powershell.exe`), Git for Windows
  and the .NET 10 SDK.

  What it does
    1. Safety guards (fail closed): HR_TEST_SQL, HR_TEST_SQL_RECOVERY and PERSONNEL_CONNECTION
       must NOT be set in the calling environment.
    2. Bundle: exact SHA-256, `git bundle verify` in a scratch bare repo, exact six heads.
    3. For each of UI-007 and UI-005: a FRESH, ISOLATED clone (own bin/obj), then
       expected HEAD, non-shallow, git fsck, clean tree / no bin|obj, SqlServerFixture scan
       (fail closed), SDK version + global.json, restore, build (TreatWarningsAsErrors),
       test discovery check, offline test run, TRX result counts.
    4. SUMMARY.txt with PASS/FAIL per ref. Any failure => process exit code 1.

  Native commands are run through Invoke-Native (System.Diagnostics.Process). Exit codes are
  read directly from the process object and checked immediately; the script does not rely on
  $ErrorActionPreference for native commands and does not depend on PowerShell 5.1 stderr
  behaviour.

  Database isolation (what is and is not enforced)
    ENFORCED: the calling environment must not define HR_TEST_SQL, HR_TEST_SQL_RECOVERY or
    PERSONNEL_CONNECTION. Every `dotnet test` child process (discovery and run) gets
    PERSONNEL_CONNECTION = an unreachable local endpoint (127.0.0.1,1, Connect Timeout=1,
    database name that is NOT Personnel) and HR_TEST_SQL* removed. The effective child
    environment is verified before launch. PersonnelConnection.Resolve() reads the environment
    variable first, so appsettings.json and the localhost "Database=Personnel" fallback are
    never reached by those children. Environment changes are made on the child
    ProcessStartInfo only; the parent environment is never modified.
    NOT ENFORCED: this does not firewall the machine; if something listens on 127.0.0.1:1 it
    would be contacted. Tests may also read/set environment variables themselves (the
    SqlServerFixture-dependent classes, which are excluded, do).

.PARAMETER Bundle
  Path to HR-ui-validation.bundle.
.PARAMETER Work
  Work folder. Must not exist (or be empty) and must not be inside a git work tree.

.EXAMPLE
  pwsh -NoProfile -File .\validate-ui.ps1 -Bundle .\HR-ui-validation.bundle -Work C:\hr-validate
#>
[CmdletBinding()]
param(
  [Parameter(Mandatory)][string]$Bundle,
  [Parameter(Mandatory)][string]$Work
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false   # exit codes are checked explicitly below

# ----------------------------------------------------------------------------------------
# Constants
# ----------------------------------------------------------------------------------------
$ExpectedBundleSha = '3646a47989270a7353189d65dc84ed85ddb21da008b418929f44bb12bfc97990'

$ExpectedRefs = [ordered]@{
  'baseline-b1f83b3'                             = 'b1f83b36cd8ac456728066505955cfd3c11d612d'
  'ui-004/department-static-event-lifetime'      = '2fcfed7f6c4409bd9d69db3a8c1bdb8e605e1f8b'
  'ui-005/loginwindow-constructor-injection'     = '49283b34f4f8c7d60c43c768eddd8b33b303d89f'
  'ui-006/department-staff-refresh'              = 'a2e8015d79de7ba62886c282655422eca81835ff'
  'ui-006/department-staff-refresh-review-fixes' = 'b2707627914976a6d03e4bb2c4f4f67612058ea0'
  'ui-007/department-kpi-refresh'                = '44f48dd7fbce96a3ca49103231f1f0858f84767b'
}

# Refs that are built and tested, each in its own fresh clone.
$BuildTargets = @(
  [pscustomobject]@{ Label = 'UI-007'; Branch = 'ui-007/department-kpi-refresh';            StaticNoServiceLocator = $false },
  [pscustomobject]@{ Label = 'UI-005'; Branch = 'ui-005/loginwindow-constructor-injection'; StaticNoServiceLocator = $true  }
)

# Test classes that depend on SqlServerFixture (directly, or through [Collection("AuthSession")],
# which SqlServerCollection binds to ICollectionFixture<SqlServerFixture>).
# The last two entries were found by the dynamic scan (VALIDATION-003): they carry no direct
# SqlServerFixture reference but are members of the fixture-bound collection. This list is an
# explicit, reviewed allowlist: the scan FAILS CLOSED on anything not listed. It is never
# extended automatically.
$ExcludedFixtureClasses = @(
  'AssignmentTests', 'AuthFlowTests', 'DashboardFlowTests', 'DashboardTests',
  'DepartmentRulesTests', 'DirectManagerTests', 'EmployeeDeleteTests',
  'EmployeeDepartmentFlowTests', 'EmployeeFileFlowTests', 'EmployeeFormFieldFlowTests',
  'EmployeeFormFieldRules', 'InterviewTests', 'LeaveFlowTests', 'LeaveTests',
  'LookupSeedTests', 'PhotoSelfAssessmentUpdateTests',
  'AuthServiceFactoryLifetimeTests', 'LeaveServiceFactoryLifetimeTests'
)
# Fixture infrastructure classes (no tests of their own).
$InfraClasses = @('SqlServerFixture', 'SqlServerCollection')

# Unreachable local endpoint for child test processes. Database name is deliberately not Personnel.
$SafeConnection = 'Server=tcp:127.0.0.1,1;Database=HR_VALIDATION_UNREACHABLE;Integrated Security=True;Connect Timeout=1;ConnectRetryCount=0;Pooling=False;Encrypt=False;TrustServerCertificate=True'

$script:SummaryPath = $null
$script:SafeConnection = $SafeConnection
$script:Rows = [System.Collections.Generic.List[object]]::new()

# ----------------------------------------------------------------------------------------
# Helpers
# ----------------------------------------------------------------------------------------
function Write-Log {
  param([string]$Message)
  $line = '{0} {1}' -f (Get-Date -Format 'o'), $Message
  Write-Host $line
  if ($script:SummaryPath) { Add-Content -LiteralPath $script:SummaryPath -Value $line -Encoding utf8 }
}

function Invoke-Native {
  # Runs a native command, captures stdout/stderr to a log, returns the real exit code.
  param(
    [Parameter(Mandatory)][string]$File,
    [Parameter(Mandatory)][string[]]$Arguments,
    [Parameter(Mandatory)][string]$WorkingDirectory,
    [Parameter(Mandatory)][string]$LogPath,
    [hashtable]$ChildEnv = @{},
    [string[]]$RemoveEnv = @(),
    [switch]$VerifyIsolation
  )
  $psi = [System.Diagnostics.ProcessStartInfo]::new($File)
  foreach ($a in $Arguments) { $psi.ArgumentList.Add($a) }
  $psi.WorkingDirectory = $WorkingDirectory
  $psi.UseShellExecute = $false
  $psi.RedirectStandardOutput = $true
  $psi.RedirectStandardError = $true
  $psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
  $psi.StandardErrorEncoding = [System.Text.Encoding]::UTF8
  foreach ($k in $RemoveEnv) { [void]$psi.Environment.Remove($k) }
  foreach ($k in $ChildEnv.Keys) { $psi.Environment[[string]$k] = [string]$ChildEnv[$k] }
  $psi.Environment['GIT_TERMINAL_PROMPT'] = '0'
  $psi.Environment['DOTNET_NOLOGO'] = '1'
  $psi.Environment['DOTNET_CLI_TELEMETRY_OPTOUT'] = '1'

  $isolationNote = ''
  if ($VerifyIsolation) {
    # Verify the EFFECTIVE environment of the child before it is launched.
    $eff = $psi.Environment
    if (-not $eff.ContainsKey('PERSONNEL_CONNECTION') -or $eff['PERSONNEL_CONNECTION'] -cne $script:SafeConnection) {
      throw 'isolation check failed: child PERSONNEL_CONNECTION is not the harness-controlled safe value'
    }
    if ($eff['PERSONNEL_CONNECTION'] -match '(?i)Database\s*=\s*Personnel\s*(;|$)') {
      throw 'isolation check failed: child connection targets database Personnel'
    }
    foreach ($n in 'HR_TEST_SQL', 'HR_TEST_SQL_RECOVERY') {
      if ($eff.ContainsKey($n) -and -not [string]::IsNullOrWhiteSpace($eff[$n])) {
        throw "isolation check failed: child environment defines $n"
      }
    }
    $isolationNote = "CHILD ENV VERIFIED: PERSONNEL_CONNECTION=$($eff['PERSONNEL_CONNECTION']); HR_TEST_SQL=<unset>; HR_TEST_SQL_RECOVERY=<unset>`n"
  }

  $p = [System.Diagnostics.Process]::new()
  $p.StartInfo = $psi
  [void]$p.Start()
  $outTask = $p.StandardOutput.ReadToEndAsync()
  $errTask = $p.StandardError.ReadToEndAsync()
  $p.WaitForExit()
  $out = $outTask.GetAwaiter().GetResult()
  $err = $errTask.GetAwaiter().GetResult()
  $code = $p.ExitCode
  $p.Dispose()

  $text = "COMMAND: $File $($Arguments -join ' ')`nCWD: $WorkingDirectory`n${isolationNote}EXIT CODE: $code`n--- STDOUT ---`n$out`n--- STDERR ---`n$err`n"
  [System.IO.File]::WriteAllText($LogPath, $text, [System.Text.UTF8Encoding]::new($false))
  [pscustomobject]@{ ExitCode = $code; Stdout = $out; Stderr = $err; Log = $LogPath }
}

function Invoke-Checked {
  # Same as Invoke-Native but any non-zero exit code is a failure.
  param(
    [Parameter(Mandatory)][string]$File,
    [Parameter(Mandatory)][string[]]$Arguments,
    [Parameter(Mandatory)][string]$WorkingDirectory,
    [Parameter(Mandatory)][string]$LogPath,
    [hashtable]$ChildEnv = @{},
    [string[]]$RemoveEnv = @(),
    [switch]$VerifyIsolation
  )
  $r = Invoke-Native @PSBoundParameters
  if ($r.ExitCode -ne 0) {
    throw "exit code $($r.ExitCode): $([System.IO.Path]::GetFileName($File)) $($Arguments -join ' ') (log: $LogPath)"
  }
  $r
}

function New-Row {
  param([string]$Name)
  $row = [pscustomobject]@{
    Name   = $Name
    Failed = $false
    Stages = [System.Collections.Generic.List[object]]::new()
  }
  $script:Rows.Add($row)
  $row
}

function Invoke-Stage {
  param($Row, [string]$Name, [scriptblock]$Body)
  if ($Row.Failed) {
    $Row.Stages.Add([pscustomobject]@{ Stage = $Name; Status = 'SKIPPED'; Detail = 'an earlier stage failed' })
    return
  }
  try {
    $detail = & $Body
    $Row.Stages.Add([pscustomobject]@{ Stage = $Name; Status = 'PASS'; Detail = [string]$detail })
    Write-Log "[$($Row.Name)] $Name : PASS $detail"
  }
  catch {
    $Row.Failed = $true
    $msg = $_.Exception.Message
    $Row.Stages.Add([pscustomobject]@{ Stage = $Name; Status = 'FAIL'; Detail = $msg })
    Write-Log "[$($Row.Name)] $Name : FAIL $msg"
  }
}

function Test-InsideGitWorkTree {
  param([string]$Path)
  $d = $Path
  while (-not [string]::IsNullOrEmpty($d)) {
    if (Test-Path -LiteralPath (Join-Path $d '.git')) { return $true }
    $parent = Split-Path -Parent $d
    if ([string]::IsNullOrEmpty($parent) -or $parent -eq $d) { break }
    $d = $parent
  }
  return $false
}

function Get-FixtureDependentClasses {
  # Static scan of HR.Tests sources. Returns a hashtable: class name -> file.
  # A class is fixture-dependent if its file references SqlServerFixture, or it is in a
  # [Collection("X")] where X is declared via [CollectionDefinition("X")] ... ICollectionFixture<SqlServerFixture>.
  param([Parameter(Mandatory)][string]$TestsDir)
  $files = Get-ChildItem -LiteralPath $TestsDir -Filter '*.cs' -Recurse -File |
    Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }
  if (-not $files) { throw "no .cs files found under $TestsDir" }
  $texts = @{}
  foreach ($f in $files) { $texts[$f.FullName] = [System.IO.File]::ReadAllText($f.FullName) }

  $bound = [System.Collections.Generic.HashSet[string]]::new()
  $rxDef = [regex]'\[\s*CollectionDefinition\(\s*"([^"]+)"[^\]]*\]\s*[^;{]*?ICollectionFixture<\s*SqlServerFixture\s*>'
  foreach ($t in $texts.Values) {
    foreach ($m in $rxDef.Matches($t)) { [void]$bound.Add($m.Groups[1].Value) }
  }

  $rxClass = [regex]'(?m)^\s*(?:public|internal)\s+(?:(?:sealed|static|abstract|partial)\s+)*class\s+(\w+)'
  $rxNonLiteralCollection = [regex]'\[\s*Collection\(\s*(?!")'
  $result = @{}
  foreach ($path in $texts.Keys) {
    $t = $texts[$path]
    if ($rxNonLiteralCollection.IsMatch($t)) {
      throw "unresolvable [Collection(...)] argument (non string literal) in $path; cannot prove it is not fixture-bound"
    }
    $dependent = $t -match '\bSqlServerFixture\b'
    if (-not $dependent) {
      foreach ($name in $bound) {
        if ($t -match ('\[\s*Collection\(\s*"' + [regex]::Escape($name) + '"\s*\)\s*\]')) { $dependent = $true; break }
      }
    }
    if ($dependent) {
      foreach ($m in $rxClass.Matches($t)) { $result[$m.Groups[1].Value] = $path }
    }
  }
  $result
}

function Get-DiscoveredTests {
  param([string]$Stdout)
  $names = [System.Collections.Generic.List[string]]::new()
  $inList = $false
  foreach ($line in ($Stdout -split "\r?\n")) {
    if ($line -match '^\s*The following Tests are available:') { $inList = $true; continue }
    if ($inList) {
      if ($line -match '^\s+\S') { $names.Add($line.Trim()) }
      elseif ($line.Trim() -ne '') { $inList = $false }
    }
  }
  , $names.ToArray()
}

function Get-TrxCounter {
  param($Counters, [string]$Name)
  $v = $Counters.GetAttribute($Name)
  if ([string]::IsNullOrEmpty($v)) { return 0 }
  [int]$v
}

# ----------------------------------------------------------------------------------------
# Main
# ----------------------------------------------------------------------------------------
$overallOk = $false
try {
  # ---- 1. Guards (fail closed, before touching the disk) ----
  foreach ($v in 'HR_TEST_SQL', 'HR_TEST_SQL_RECOVERY') {
    if (-not [string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($v))) {
      throw "$v is set. Unset it before validation (SqlServerFixture drops/creates database 'Personnel')."
    }
  }
  if (-not [string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable('PERSONNEL_CONNECTION'))) {
    throw 'PERSONNEL_CONNECTION is set in the calling environment. It is not controlled by this harness; unset it (the harness sets its own safe value for child test processes only).'
  }

  $Bundle = [System.IO.Path]::GetFullPath($Bundle)
  $Work = [System.IO.Path]::GetFullPath($Work)
  if (-not (Test-Path -LiteralPath $Bundle -PathType Leaf)) { throw "bundle not found: $Bundle" }
  if (Test-InsideGitWorkTree $Work) { throw "work folder is inside a git work tree: $Work (use a folder outside any repository)" }
  if (Test-Path -LiteralPath $Work) {
    if (Get-ChildItem -LiteralPath $Work -Force | Select-Object -First 1) { throw "work folder is not empty: $Work (use a fresh folder)" }
  }

  $logs = Join-Path $Work 'logs'
  New-Item -ItemType Directory -Force -Path $logs | Out-Null
  $script:SummaryPath = Join-Path $logs 'SUMMARY.txt'

  $git = (Get-Command git -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
  $dotnet = (Get-Command dotnet -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source

  Write-Log '== Environment =='
  Write-Log "PowerShell: $($PSVersionTable.PSVersion)"
  Write-Log "OS: $([System.Runtime.InteropServices.RuntimeInformation]::OSDescription)"
  Write-Log "git: $((Invoke-Checked -File $git -Arguments @('--version') -WorkingDirectory $Work -LogPath (Join-Path $logs 'git-version.log')).Stdout.Trim())"
  Write-Log "Guards: HR_TEST_SQL unset, HR_TEST_SQL_RECOVERY unset, PERSONNEL_CONNECTION unset (caller env)"
  Write-Log "Bundle: $Bundle"

  # ---- 2. Bundle integrity and exact refs ----
  $bundleRow = New-Row 'BUNDLE'
  $ctxB = @{}
  Invoke-Stage $bundleRow 'sha256' {
    $sha = (Get-FileHash -LiteralPath $Bundle -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($sha -ne $ExpectedBundleSha) { throw "SHA-256 mismatch: got $sha expected $ExpectedBundleSha" }
    $sha
  }
  Invoke-Stage $bundleRow 'bundle-verify' {
    $scratch = Join-Path $Work 'bundle-check.git'
    [void](Invoke-Checked -File $git -Arguments @('init', '--bare', '--quiet', $scratch) -WorkingDirectory $Work -LogPath (Join-Path $logs 'bundle-init.log'))
    $ctxB.Scratch = $scratch
    $r = Invoke-Checked -File $git -Arguments @('bundle', 'verify', $Bundle) -WorkingDirectory $scratch -LogPath (Join-Path $logs 'bundle-verify.log')
    if (($r.Stdout + $r.Stderr) -notmatch 'records a complete history') { throw 'bundle does not report a complete history' }
    'git bundle verify: okay, complete history'
  }
  Invoke-Stage $bundleRow 'six-refs' {
    $r = Invoke-Checked -File $git -Arguments @('bundle', 'list-heads', $Bundle) -WorkingDirectory $ctxB.Scratch -LogPath (Join-Path $logs 'bundle-heads.log')
    $heads = @{}
    foreach ($line in ($r.Stdout -split "\r?\n")) {
      if ($line -match '^([0-9a-f]{40})\s+(refs/heads/\S+)$') { $heads[$Matches[2]] = $Matches[1] }
    }
    foreach ($k in $ExpectedRefs.Keys) {
      $key = "refs/heads/$k"
      if (-not $heads.ContainsKey($key)) { throw "missing ref $k" }
      if ($heads[$key] -ne $ExpectedRefs[$k]) { throw "REF MISMATCH $k : $($heads[$key]) expected $($ExpectedRefs[$k])" }
      Write-Log "REF OK $k $($heads[$key])"
    }
    $extra = @($heads.Keys | Where-Object { $_ -notin ($ExpectedRefs.Keys | ForEach-Object { "refs/heads/$_" }) })
    if ($extra.Count -gt 0) { Write-Log "WARNING: bundle has extra heads (ignored): $($extra -join ', ')" }
    'all six refs match'
  }

  # ---- 3. Per-ref isolated build + offline tests ----
  $filter = ($ExcludedFixtureClasses | ForEach-Object { "FullyQualifiedName!~.$_." }) -join '&'
  $testEnv = @{ PERSONNEL_CONNECTION = $SafeConnection }
  $testRemove = @('HR_TEST_SQL', 'HR_TEST_SQL_RECOVERY', 'HR_FILE_STORAGE')

  foreach ($t in $BuildTargets) {
    $row = New-Row "$($t.Label) ($($t.Branch))"
    if ($bundleRow.Failed) {
      $row.Failed = $true
      $row.Stages.Add([pscustomobject]@{ Stage = 'all'; Status = 'SKIPPED'; Detail = 'bundle integrity failed' })
      continue
    }
    $expectedSha = $ExpectedRefs[$t.Branch]
    $tag = $t.Label.ToLowerInvariant()
    $dir = Join-Path $Work "wt-$tag"          # own fresh clone => own bin/obj
    $ctx = @{ Dir = $dir }
    Write-Log "== $($t.Label) : $($t.Branch) =="

    Invoke-Stage $row 'clone' {
      [void](Invoke-Checked -File $git -Arguments @('-c', 'core.autocrlf=false', '-c', 'core.longpaths=true', 'clone', '--quiet', '--no-tags', '--branch', $t.Branch, $Bundle, $dir) -WorkingDirectory $Work -LogPath (Join-Path $logs "$tag-clone.log"))
      "fresh clone at $dir"
    }
    Invoke-Stage $row 'head==expected' {
      $head = (Invoke-Checked -File $git -Arguments @('rev-parse', 'HEAD') -WorkingDirectory $dir -LogPath (Join-Path $logs "$tag-head.log")).Stdout.Trim()
      if ($head -ne $expectedSha) { throw "HEAD $head expected $expectedSha" }
      $head
    }
    Invoke-Stage $row 'not-shallow' {
      $s = (Invoke-Checked -File $git -Arguments @('rev-parse', '--is-shallow-repository') -WorkingDirectory $dir -LogPath (Join-Path $logs "$tag-shallow.log")).Stdout.Trim()
      if ($s -ne 'false') { throw "repository is shallow (got '$s')" }
      'shallow=false'
    }
    Invoke-Stage $row 'git-fsck' {
      [void](Invoke-Checked -File $git -Arguments @('fsck', '--full') -WorkingDirectory $dir -LogPath (Join-Path $logs "$tag-fsck.log"))
      'fsck exit 0'
    }
    Invoke-Stage $row 'clean-tree' {
      $st = (Invoke-Checked -File $git -Arguments @('status', '--porcelain', '--untracked-files=all') -WorkingDirectory $dir -LogPath (Join-Path $logs "$tag-status.log")).Stdout
      if (-not [string]::IsNullOrWhiteSpace($st)) { throw "working tree not clean:`n$st" }
      $stale = @(Get-ChildItem -LiteralPath $dir -Directory -Recurse -Force -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -in 'bin', 'obj' -and $_.FullName -notmatch '[\\/]\.git[\\/]' })
      if ($stale.Count -gt 0) { throw "pre-existing bin/obj: $($stale[0].FullName)" }
      'clean, no untracked files, no bin/obj'
    }
    Invoke-Stage $row 'fixture-scan(fail-closed)' {
      $found = Get-FixtureDependentClasses -TestsDir (Join-Path $dir 'HR.Tests')
      $unknown = @($found.Keys | Where-Object { $_ -notin $ExcludedFixtureClasses -and $_ -notin $InfraClasses } | Sort-Object)
      if ($unknown.Count -gt 0) {
        throw "UNRECOGNIZED fixture-dependent test class(es): $($unknown -join ', '). Not in the reviewed allowlist; refusing to run tests. Do NOT extend the allowlist without Architect approval."
      }
      $stale = @($ExcludedFixtureClasses | Where-Object { $_ -notin $found.Keys })
      if ($stale.Count -gt 0) { Write-Log "WARNING [$($t.Label)]: allowlist entries not found by scan: $($stale -join ', ')" }
      "scan found $($found.Count) fixture-dependent classes, all in allowlist"
    }
    Invoke-Stage $row 'sdk+global.json' {
      $ver = (Invoke-Checked -File $dotnet -Arguments @('--version') -WorkingDirectory $dir -LogPath (Join-Path $logs "$tag-sdk-version.log")).Stdout.Trim()
      [void](Invoke-Checked -File $dotnet -Arguments @('--info') -WorkingDirectory $dir -LogPath (Join-Path $logs "$tag-dotnet-info.log"))
      if ($ver -notmatch '^(\d+)\.') { throw "cannot parse SDK version '$ver'" }
      if ([int]$Matches[1] -lt 10) { throw "SDK $ver is older than .NET 10" }
      $gj = Join-Path $dir 'global.json'
      $gjText = if (Test-Path -LiteralPath $gj) { 'global.json present: ' + ((Get-Content -LiteralPath $gj -Raw) -replace '\s+', ' ') } else { 'global.json absent (latest installed SDK used)' }
      Write-Log "[$($t.Label)] SDK $ver; $gjText"
      "SDK $ver; $gjText"
    }
    if ($t.StaticNoServiceLocator) {
      Invoke-Stage $row 'static: no App.Services in LoginWindow' {
        $rel = 'HR/Pages/LoginWindow.xaml.cs'
        if (-not (Test-Path -LiteralPath (Join-Path $dir $rel))) { throw "$rel not found (a missing path would make git grep look clean)" }
        $r = Invoke-Native -File $git -Arguments @('grep', '-n', '-F', '-e', 'App.Services', '--', $rel) -WorkingDirectory $dir -LogPath (Join-Path $logs "$tag-static-grep.log")
        if ($r.ExitCode -eq 1) { return 'git grep exit 1 = no match' }
        if ($r.ExitCode -eq 0) { throw "App.Services found:`n$($r.Stdout)" }
        throw "git grep error, exit $($r.ExitCode)"
      }
    }
    Invoke-Stage $row 'restore' {
      [void](Invoke-Checked -File $dotnet -Arguments @('restore', 'HR.slnx', '--nologo') -WorkingDirectory $dir -LogPath (Join-Path $logs "$tag-restore.log"))
      'restore exit 0'
    }
    Invoke-Stage $row 'build (TreatWarningsAsErrors)' {
      $r = Invoke-Checked -File $dotnet -Arguments @('build', 'HR.slnx', '-c', 'Release', '--no-restore', '--nologo', '-p:TreatWarningsAsErrors=true') -WorkingDirectory $dir -LogPath (Join-Path $logs "$tag-build.log")
      $w = if ($r.Stdout -match '(?m)^\s*(\d+) Warning\(s\)') { $Matches[1] } else { 'n/a' }
      $e = if ($r.Stdout -match '(?m)^\s*(\d+) Error\(s\)') { $Matches[1] } else { 'n/a' }
      if ($e -ne 'n/a' -and [int]$e -ne 0) { throw "build reported $e error(s)" }
      $exe = Get-ChildItem -LiteralPath (Join-Path $dir 'HR\bin\Release') -Recurse -Filter 'HR.exe' -File -ErrorAction SilentlyContinue | Select-Object -First 1
      $exeText = if ($exe) { $exe.FullName } else { 'HR.exe not found' }
      Write-Log "[$($t.Label)] app binary for runtime checklist: $exeText"
      "exit 0; warnings=$w errors=$e; app=$exeText"
    }
    Invoke-Stage $row 'test-discovery + filter proof' {
      $proj = 'HR.Tests/HR.Tests.csproj'
      $all = Invoke-Checked -File $dotnet -Arguments @('test', $proj, '-c', 'Release', '--no-build', '--nologo', '--list-tests') -WorkingDirectory $dir -LogPath (Join-Path $logs "$tag-list-all.log") -ChildEnv $testEnv -RemoveEnv $testRemove -VerifyIsolation
      $sel = Invoke-Checked -File $dotnet -Arguments @('test', $proj, '-c', 'Release', '--no-build', '--nologo', '--list-tests', '--filter', $filter) -WorkingDirectory $dir -LogPath (Join-Path $logs "$tag-list-filtered.log") -ChildEnv $testEnv -RemoveEnv $testRemove -VerifyIsolation
      $allNames = Get-DiscoveredTests $all.Stdout
      $selNames = Get-DiscoveredTests $sel.Stdout
      if ($selNames.Count -eq 0) { throw 'filtered discovery found ZERO tests' }
      $rx = '(^|\.)(' + (($ExcludedFixtureClasses | ForEach-Object { [regex]::Escape($_) }) -join '|') + ')\.'
      $excludedInAll = @($allNames | Where-Object { $_ -match $rx }).Count
      $excludedInSel = @($selNames | Where-Object { $_ -match $rx }).Count
      if ($excludedInAll -eq 0) { throw 'sanity: unfiltered discovery shows none of the excluded classes (cannot prove the filter works)' }
      if ($excludedInSel -ne 0) { throw "filter leak: $excludedInSel fixture-dependent test(s) still selected" }
      if ($selNames.Count -ge $allNames.Count) { throw 'filter did not reduce the selected test set' }
      $ctx.Selected = $selNames.Count
      "all=$($allNames.Count) selected=$($selNames.Count) excluded-in-all=$excludedInAll excluded-in-selected=0"
    }
    Invoke-Stage $row 'test (offline, SQL fixtures excluded)' {
      $resultsDir = Join-Path $logs "$tag-testresults"
      $r = Invoke-Native -File $dotnet -Arguments @('test', 'HR.Tests/HR.Tests.csproj', '-c', 'Release', '--no-build', '--nologo', '--filter', $filter, '--logger', 'trx;LogFileName=tests.trx', '--results-directory', $resultsDir, '--verbosity', 'normal') -WorkingDirectory $dir -LogPath (Join-Path $logs "$tag-test.log") -ChildEnv $testEnv -RemoveEnv $testRemove -VerifyIsolation
      $trxFile = Get-ChildItem -LiteralPath $resultsDir -Filter 'tests.trx' -Recurse -File -ErrorAction SilentlyContinue | Select-Object -First 1
      if (-not $trxFile) { throw "no TRX result file produced (dotnet test exit $($r.ExitCode))" }
      [xml]$trx = Get-Content -LiteralPath $trxFile.FullName -Raw
      $c = $trx.TestRun.ResultSummary.Counters
      $total = Get-TrxCounter $c 'total'
      $executed = Get-TrxCounter $c 'executed'
      $passed = Get-TrxCounter $c 'passed'
      $failed = Get-TrxCounter $c 'failed'
      $skipped = Get-TrxCounter $c 'notExecuted'
      $bad = (Get-TrxCounter $c 'error') + (Get-TrxCounter $c 'timeout') + (Get-TrxCounter $c 'aborted')
      $counts = "total=$total executed=$executed passed=$passed failed=$failed skipped=$skipped errors/timeouts/aborted=$bad dotnet-exit=$($r.ExitCode)"
      Write-Log "[$($t.Label)] TEST COUNTS: $counts"
      if ($r.ExitCode -ne 0) { throw "dotnet test exit code $($r.ExitCode); $counts" }
      if ($total -le 0 -or $executed -le 0) { throw "zero tests executed; $counts" }
      if ($failed -ne 0 -or $bad -ne 0) { throw "failures present; $counts" }
      if ($passed -ne $executed) { throw "passed != executed; $counts" }
      $counts
    }
    if (-not $row.Failed) { Write-Log "== $($t.Label) RESULT: PASS ==" } else { Write-Log "== $($t.Label) RESULT: FAIL ==" }
  }

  $overallOk = -not (@($script:Rows | Where-Object { $_.Failed }).Count -gt 0)
}
catch {
  Write-Log "FATAL: $($_.Exception.Message)"
  $overallOk = $false
}

# ----------------------------------------------------------------------------------------
# Summary (PASS/FAIL per ref) and exit code
# ----------------------------------------------------------------------------------------
$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add('')
$lines.Add('================ FINAL SUMMARY ================')
foreach ($row in $script:Rows) {
  $lines.Add(('{0,-8} {1}' -f ($(if ($row.Failed) { 'FAIL' } else { 'PASS' })), $row.Name))
  foreach ($s in $row.Stages) { $lines.Add(('    {0,-8} {1} {2}' -f $s.Status, $s.Stage, $s.Detail)) }
}
if ($script:Rows.Count -gt 0 -and -not $script:Rows[0].Failed) {
  foreach ($k in $ExpectedRefs.Keys) {
    if ($k -notin ($BuildTargets | ForEach-Object { $_.Branch })) { $lines.Add(('{0,-8} {1} (head == expected; not built)' -f 'VERIFIED', $k)) }
  }
}
$lines.Add('')
$lines.Add("OVERALL: $(if ($overallOk) { 'PASS' } else { 'FAIL' })")
$lines.Add('Scope: bundle integrity + exact refs + build + offline tests of UI-007 and UI-005 only.')
$lines.Add('This is NOT Windows runtime validation: complete RUNTIME-SMOKE-CHECKLIST.md manually; attach logs.')
foreach ($l in $lines) {
  Write-Host $l
  if ($script:SummaryPath) { Add-Content -LiteralPath $script:SummaryPath -Value $l -Encoding utf8 }
}
if ($overallOk) { exit 0 } else { exit 1 }
