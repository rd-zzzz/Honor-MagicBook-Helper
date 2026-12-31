$ErrorActionPreference = 'Stop'

$root = [System.Security.SecurityElement]::Escape($PSScriptRoot)
$tempRoot = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath())
$tempDir = Join-Path $tempRoot ("HonorMagicBookHelperVerify_" + [System.Guid]::NewGuid().ToString('N'))
$tempDirCreated = $false

try {
    New-Item -ItemType Directory -Path $tempDir | Out-Null
    $tempDirCreated = $true

    $csproj = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0-windows</TargetFramework>
    <UseWindowsForms>true</UseWindowsForms>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <RootNamespace>HonorMagicBookHelper</RootNamespace>
    <StartupObject>HonorMagicBookHelper.VerifyMain</StartupObject>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="System.Management" Version="10.0.0" />
    <PackageReference Include="System.ServiceProcess.ServiceController" Version="10.0.0" />
  </ItemGroup>
  <ItemGroup>
    <Compile Include="$root\**\*.cs" Exclude="$root\obj\**\*;$root\bin\**\*;$root\reverse_work\**\*;$root\media_work\**\*" />
  </ItemGroup>
</Project>
"@

    Set-Content -Path (Join-Path $tempDir 'Verify.csproj') -Value $csproj -Encoding utf8

    dotnet run --project (Join-Path $tempDir 'Verify.csproj') --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "Verification failed with exit code $LASTEXITCODE"
    }
}
finally {
    if ($tempDirCreated -and (Test-Path -LiteralPath $tempDir)) {
        $resolvedDir = (Resolve-Path -LiteralPath $tempDir).Path
        $tempItem = Get-Item -LiteralPath $resolvedDir
        if ($resolvedDir -ne $tempDir -or !$tempItem.PSIsContainer -or ($tempItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint)) {
            throw "Unexpected verification directory: $resolvedDir"
        }
        Remove-Item -LiteralPath $resolvedDir -Recurse -Force
    }
}
