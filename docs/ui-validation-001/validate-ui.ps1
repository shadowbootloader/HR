<#
 TASK-UI-VALIDATION-001 — reproducible Windows validation (validation only: no source edits, no commits, no push).
 Usage (PowerShell, Git for Windows + .NET 10 SDK installed):
   .\validate-ui.ps1 -Bundle .\HR-ui-validation.bundle -Work C:\hr-validate
 Output: logs under <Work>\logs\*.log  and  <Work>\logs\SUMMARY.txt
#>
param(
  [Parameter(Mandatory)][string]$Bundle,
  [Parameter(Mandatory)][string]$Work
)
$ErrorActionPreference = 'Stop'

# ---- Safety guards: never allow SQL/Recovery fixtures to run ----
foreach ($v in 'HR_TEST_SQL','HR_TEST_SQL_RECOVERY') {
  if (-not [string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($v))) {
    throw "$v is set. Unset it before validation (SqlServerFixture drops/creates database 'Personnel')."
  }
}

$expectedSha = '3646a47989270a7353189d65dc84ed85ddb21da008b418929f44bb12bfc97990'
$logs = Join-Path $Work 'logs'
New-Item -ItemType Directory -Force -Path $logs | Out-Null
$summary = Join-Path $logs 'SUMMARY.txt'
function Log($m){ $m | Tee-Object -FilePath $summary -Append }

Log "== Environment =="
Log ("Date: " + (Get-Date -Format o))
Log ("OS: " + [Environment]::OSVersion.VersionString)
Log ("git: " + (git --version))
Log ("dotnet --info:"); dotnet --info 2>&1 | Tee-Object -FilePath (Join-Path $logs 'dotnet-info.log') | Out-Null
Log ((dotnet --version))

# ---- A. Bundle integrity ----
$sha = (Get-FileHash $Bundle -Algorithm SHA256).Hash.ToLower()
Log "Bundle SHA256: $sha"
if ($sha -ne $expectedSha) { throw "SHA256 mismatch (expected $expectedSha)" }
$repoDir = Join-Path $Work 'hr'
if (Test-Path $repoDir) { throw "$repoDir already exists; use a clean work folder" }
git clone -b ui-007/department-kpi-refresh $Bundle $repoDir 2>&1 | Out-Null
Push-Location $repoDir
git bundle verify $Bundle 2>&1 | Tee-Object -FilePath (Join-Path $logs 'bundle-verify.log') | Out-Null
git fetch origin "refs/heads/*:refs/remotes/origin/*" 2>&1 | Out-Null
git rev-parse --is-shallow-repository | ForEach-Object { Log "shallow: $_" }
git fsck --full 2>&1 | Tee-Object -FilePath (Join-Path $logs 'fsck.log') | Out-Null

# ---- B. Expected refs ----
$expected = @{
 'baseline-b1f83b3'                              = 'b1f83b36cd8ac456728066505955cfd3c11d612d'
 'ui-004/department-static-event-lifetime'       = '2fcfed7f6c4409bd9d69db3a8c1bdb8e605e1f8b'
 'ui-005/loginwindow-constructor-injection'      = '49283b34f4f8c7d60c43c768eddd8b33b303d89f'
 'ui-006/department-staff-refresh'               = 'a2e8015d79de7ba62886c282655422eca81835ff'
 'ui-006/department-staff-refresh-review-fixes'  = 'b2707627914976a6d03e4bb2c4f4f67612058ea0'
 'ui-007/department-kpi-refresh'                 = '44f48dd7fbce96a3ca49103231f1f0858f84767b'
}
foreach ($k in $expected.Keys) {
  $a = (git rev-parse "origin/$k").Trim()
  if ($a -ne $expected[$k]) { throw "REF MISMATCH $k : $a" }
  Log "REF OK $k $a"
}

# ---- Safe offline tests: exclude every class that uses SqlServerFixture ----
$sqlClasses = 'AssignmentTests','AuthFlowTests','DashboardFlowTests','DashboardTests','DepartmentRulesTests','DirectManagerTests','EmployeeDeleteTests','EmployeeDepartmentFlowTests','EmployeeFileFlowTests','EmployeeFormFieldFlowTests','EmployeeFormFieldRules','InterviewTests','LeaveFlowTests','LeaveTests','LookupSeedTests','PhotoSelfAssessmentUpdateTests'
$filter = ($sqlClasses | ForEach-Object { "FullyQualifiedName!~.$_" }) -join '&'

function Validate($branch) {
  Log "== $branch =="
  git checkout -q "origin/$branch" 2>&1 | Out-Null
  $head = (git rev-parse HEAD).Trim(); Log "HEAD $head"
  $tag = $branch.Replace('/','_')
  dotnet restore HR.slnx 2>&1 | Tee-Object -FilePath (Join-Path $logs "$tag-restore.log") | Out-Null
  dotnet build HR.slnx -c Release --no-restore -p:TreatWarningsAsErrors=true 2>&1 | Tee-Object -FilePath (Join-Path $logs "$tag-build.log") | Select-Object -Last 8 | ForEach-Object { Log $_ }
  Log "build exit code: $LASTEXITCODE"
  dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter $filter 2>&1 | Tee-Object -FilePath (Join-Path $logs "$tag-test.log") | Select-Object -Last 8 | ForEach-Object { Log $_ }
  Log "test exit code: $LASTEXITCODE"
}
Validate 'ui-007/department-kpi-refresh'
Validate 'ui-005/loginwindow-constructor-injection'
# Optional intermediate points of the linear chain (build only matters if ui-007 fails):
# Validate 'ui-004/department-static-event-lifetime'; Validate 'ui-006/department-staff-refresh'; Validate 'ui-006/department-staff-refresh-review-fixes'
Pop-Location
Log "Done. Complete RUNTIME-SMOKE-CHECKLIST.md manually; attach logs."
