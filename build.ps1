$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$output = Join-Path $root 'dist'

# The bundle stays compressed and without ReadyToRun - the fastest of the four combinations
# measured here, one privileged command per launch (argument-only start, median of six):
#   compressed, no R2R   142-174 ms    48 MB   <- this
#   compressed + R2R     360-381 ms    52 MB   (compression loads the assemblies from memory,
#                                               where the precompiled code is not used, and the
#                                               larger bundle costs more than it saves)
#   raw, no R2R          142-155 ms   104 MB
#   raw + R2R            163-164 ms   119 MB
# Re-measure before changing either switch: every sensor read and every write starts this exe.

Remove-Item $output -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish (Join-Path $root 'HonorMagicBookHelper.csproj') `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $output
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

Get-ChildItem $output -File | Where-Object Name -ne 'HonorMagicBookHelper.exe' | Remove-Item -Force
Write-Host "Done: $output\HonorMagicBookHelper.exe"
