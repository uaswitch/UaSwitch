$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$referenceDir = if ($env:NET48_REFS) {
    $env:NET48_REFS
} else {
    Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
}
if (-not (Test-Path -LiteralPath (Join-Path $referenceDir 'mscorlib.dll'))) {
    throw "Missing .NET Framework 4.8 reference assemblies at: $referenceDir (set NET48_REFS)"
}

$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$sdkRoot = Join-Path (Split-Path -Parent $dotnet) 'sdk'
$sdk = Get-ChildItem -LiteralPath $sdkRoot -Directory |
    Sort-Object { [version]($_.Name -replace '-.*$', '') } -Descending |
    Select-Object -First 1
if (-not $sdk) {
    throw "No .NET SDK found under: $sdkRoot"
}
$csc = Join-Path $sdk.FullName 'Roslyn\bincore\csc.dll'
if (-not (Test-Path -LiteralPath $csc)) {
    throw "Roslyn compiler not found: $csc"
}

$buildDir = Join-Path ([System.IO.Path]::GetTempPath()) ("UaSwitch-AutostartTests-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $buildDir | Out-Null
$output = Join-Path $buildDir 'AutostartTests.exe'
$sources = @(Get-ChildItem -LiteralPath (Join-Path $repoRoot 'src') -Filter '*.cs' -File |
    Where-Object Name -ne 'Program.cs' |
    Sort-Object Name |
    ForEach-Object FullName)
$sources += Join-Path $PSScriptRoot 'AutostartTests.cs'

$arguments = @(
    $csc, '-nologo', '-noconfig', '-nostdlib+', '-target:exe',
    '-langversion:latest', '-nullable:enable', '-optimize+',
    "-out:$output",
    "-r:$(Join-Path $referenceDir 'mscorlib.dll')",
    "-r:$(Join-Path $referenceDir 'System.dll')",
    "-r:$(Join-Path $referenceDir 'System.Core.dll')",
    "-r:$(Join-Path $referenceDir 'System.Drawing.dll')",
    "-r:$(Join-Path $referenceDir 'System.Windows.Forms.dll')",
    "-r:$(Join-Path $referenceDir 'Accessibility.dll')",
    "-r:$(Join-Path $referenceDir 'Facades\System.Runtime.dll')",
    "-r:$(Join-Path $referenceDir 'Facades\System.ValueTuple.dll')"
) + $sources

& $dotnet @arguments
if ($LASTEXITCODE -ne 0) {
    throw "Roslyn compilation failed with exit code $LASTEXITCODE"
}

Write-Host "Test executable: $output"
& $output
if ($LASTEXITCODE -ne 0) {
    throw "Autostart regression tests failed with exit code $LASTEXITCODE"
}
