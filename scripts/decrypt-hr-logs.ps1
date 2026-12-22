param(
    [Parameter(Mandatory = $true)][string]$LogPath,
    [Parameter(Mandatory = $true)][string]$PrivateKeyPath
)

$ErrorActionPreference = "Stop"
if (-not (Test-Path $LogPath)) { throw "فایل لاگ پیدا نشد: $LogPath" }
if (-not (Test-Path $PrivateKeyPath)) { throw "کلید خصوصی پیدا نشد: $PrivateKeyPath" }

$code = @"
using System;
using System.IO;
using HR.Services.Logging;

var logPath = args[0];
var keyPath = args[1];
foreach (var line in EncryptedLogDecryptor.DecryptFile(logPath, File.ReadAllText(keyPath)))
    Console.WriteLine(line);
"@

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("hr-decrypt-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    Set-Content -Path (Join-Path $tmp "Decrypt.csproj") -Value @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="$PSScriptRoot\..\HR.Core\HR.Core.csproj" />
  </ItemGroup>
</Project>
"@
    Set-Content -Path (Join-Path $tmp "Program.cs") -Value $code
    dotnet run --project (Join-Path $tmp "Decrypt.csproj") -c Release -- $LogPath $PrivateKeyPath
}
finally {
    Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
}
