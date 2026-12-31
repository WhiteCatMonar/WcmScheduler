#requires -Version 7.5
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Archive,
    [Parameter(Mandatory)][string]$TestDirectory
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$archivePath = (Resolve-Path -LiteralPath $Archive).Path
$version = ([xml](Get-Content -LiteralPath (Join-Path $repo 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
$name = "WcmScheduler-$version-win-x64"
$hash = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
$declared = (Get-Content -LiteralPath "$archivePath.sha256" -Raw).Trim()
if ($declared -cne "$hash  $name.zip") { throw 'Archive SHA-256 mismatch.' }

$testRoot = [IO.Path]::GetFullPath($TestDirectory)
if (Test-Path -LiteralPath $testRoot) { throw 'Use a new test directory.' }
New-Item -Path $testRoot -ItemType Directory | Out-Null
$zip = [IO.Compression.ZipFile]::OpenRead($archivePath)
try {
    $names = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $zip.Entries) {
        $path = $entry.FullName
        if (-not $path.StartsWith("$name/", [StringComparison]::Ordinal) -or
            $path -match '[:\\]' -or ($path.Split('/') -contains '..') -or
            ($path.Split('/') -contains '.') -or -not $names.Add($path)) {
            throw "Invalid ZIP path: $path"
        }
        if ($path -match '/(?:Settings|Themes|ai_operation_manual\.md|PersonalDevelopment[^/]*|[^/]*\.edit\.json)(?:/|$)') {
            throw "Unexpected private or generated file: $path"
        }
    }
} finally { $zip.Dispose() }
[IO.Compression.ZipFile]::ExtractToDirectory($archivePath, $testRoot)
$package = Join-Path $testRoot $name
$gui = Join-Path $package 'gui'
$mcp = Join-Path $package 'mcp/SchedulerMcp.exe'
$guiExe = Join-Path $gui 'MainApplication.exe'
if ([Diagnostics.FileVersionInfo]::GetVersionInfo($guiExe).ProductVersion -cne $version -or
    [Diagnostics.FileVersionInfo]::GetVersionInfo($mcp).ProductVersion -cne $version) {
    throw 'Packaged executable versions differ from release version.'
}
$sample = Join-Path $testRoot 'trial.json'
Copy-Item -LiteralPath (Join-Path $package 'documentation/examples/trial.json') -Destination $sample
$before = (Get-FileHash -LiteralPath $sample).Hash
$requestFile = Join-Path $package 'documentation/examples/read-only.jsonl'
$OutputEncoding = [Text.UTF8Encoding]::new($false)
$replies = @(Get-Content -LiteralPath $requestFile -Encoding utf8 | & $mcp $sample | ForEach-Object { $_ | ConvertFrom-Json })
if ($LASTEXITCODE -ne 0 -or ($replies.id -join ',') -ne '1,2,3,4') { throw 'Packaged MCP request failed.' }
$tools = @('add_project','add_task','list_projects','list_tasks','record_progress','record_work_event','search_tasks','update_task')
$actualTools = @($replies[1].result.tools.name)
if ($replies[0].result.serverInfo.version -cne $version -or $actualTools.Count -ne 8 -or
    (Compare-Object ($tools | Sort-Object) ($actualTools | Sort-Object)) -or
    $replies[2].result.isError -ne $false -or $replies[3].result.isError -ne $false) {
    throw 'Packaged MCP protocol/tool list differs.'
}
$workspace = $replies[2].result.content[0].text | ConvertFrom-Json
$matches = $replies[3].result.content[0].text | ConvertFrom-Json
if ($workspace.projects.Count -ne 2 -or $matches.total -ne 1 -or
    $matches.tasks[0].taskId -ne 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa' -or
    $matches.tasks[0].progress.percent -ne 0 -or $matches.revision -ne $workspace.revision -or
    (Test-Path -LiteralPath ([IO.Path]::ChangeExtension($sample, 'edit.json'))) -or
    (Get-FileHash -LiteralPath $sample).Hash -ne $before) {
    throw 'Packaged MCP sample unexpected result or file change.'
}
'PASS packaged MCP eight tools, product version and unchanged old-format sample'

# The test harness is built from the same clean source revision and is not shipped.
# It tests actual packaged GUI/Core DLLs and the published MCP process, off-screen.
$harness = Join-Path $repo 'RegressionTests/bin/Release/net10.0-windows'
$isolated = Join-Path $testRoot 'regression'
New-Item -ItemType Directory -Path $isolated | Out-Null
foreach ($file in @('RegressionTests.exe','RegressionTests.dll','RegressionTests.deps.json','RegressionTests.runtimeconfig.json')) {
    Copy-Item -LiteralPath (Join-Path $harness $file) -Destination $isolated
}
foreach ($file in @('MainApplication.dll','SchedulerCore.dll','Microsoft.Xaml.Behaviors.dll')) {
    Copy-Item -LiteralPath (Join-Path $gui $file) -Destination $isolated
}
[IO.File]::WriteAllText((Join-Path $isolated '.fixture'), '')
Push-Location $isolated
try {
    & (Join-Path $isolated 'RegressionTests.exe') --isolated $mcp
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath (Join-Path $isolated 'Themes'))) {
        throw 'Packaged assembly regression or first-start theme initialization failed.'
    }
    'PASS packaged WPF fixture theme extraction'
} finally { Pop-Location }
if ((Get-FileHash -LiteralPath $sample).Hash -ne $before) {throw 'Sample changed during regression.'}
'PASS release package smoke and packaged assembly regressions (off-screen)'
