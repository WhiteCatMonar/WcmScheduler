#requires -Version 7.5
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$OutputDirectory,
    [string]$OfflinePackageCache
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$version = ([xml](Get-Content -LiteralPath (Join-Path $repo 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$') { throw 'Invalid release version.' }

function Invoke-Checked([scriptblock]$Command) {
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "Command failed: $Command (exit $LASTEXITCODE)" }
}

Push-Location $repo
try {
    $status = @(git status --porcelain --untracked-files=all)
    if ($LASTEXITCODE -ne 0 -or $status.Count -ne 0) {
        throw 'Publish from a clean checkout. Uncommitted data or documents must not be packaged.'
    }
    $output = [IO.Path]::GetFullPath($OutputDirectory)
    $name = "WcmScheduler-$version-win-x64"
    $archive = Join-Path $output "$name.zip"
    $hashFile = "$archive.sha256"
    if ((Test-Path -LiteralPath $archive) -or (Test-Path -LiteralPath $hashFile)) {
        throw "Release output already exists: $archive"
    }
    New-Item -ItemType Directory -Path $output -Force | Out-Null
    $stage = Join-Path $output ("stage-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $stage | Out-Null

    # Framework-dependent build uses the OS-installed, patched .NET 10 Desktop Runtime.
    # Offline mode is for an already-populated, trusted NuGet package cache.
    $restore = @('-p:SelfContained=false', '-p:PlatformTarget=x64', '-p:UseAppHost=true')
    if ($OfflinePackageCache) {
        $cache = (Resolve-Path -LiteralPath $OfflinePackageCache).Path
        $restore += @('--source', $cache, '-p:NuGetAudit=false')
    }
    foreach ($project in @('MainApplication', 'SchedulerMcp')) {
        $projectFile = Join-Path $project "$project.csproj"
        $folder = if ($project -eq 'MainApplication') { 'gui' } else { 'mcp' }
        Invoke-Checked { dotnet restore $projectFile @restore }
        Invoke-Checked {
            dotnet publish $projectFile -c Release --self-contained false --no-restore -p:PlatformTarget=x64 -p:UseAppHost=true -p:ContinuousIntegrationBuild=true -p:DebugType=None -p:DebugSymbols=false "-p:PathMap=$repo=/_/" -o (Join-Path $stage $folder)
        }
    }

    # The portable FDD apphost is generated for the Windows SDK host. Confirm both executable
    # PE machine fields (AMD64 = 0x8664) instead of pulling RID-specific runtime packs.
    foreach ($exe in @('gui/MainApplication.exe','mcp/SchedulerMcp.exe')) {
        $reader = [IO.BinaryReader]::new([IO.File]::OpenRead((Join-Path $stage $exe)))
        try {
            if ($reader.ReadUInt16() -ne 0x5a4d) { throw "Not a PE executable: $exe" }
            $reader.BaseStream.Position = 0x3c
            $reader.BaseStream.Position = $reader.ReadUInt32()
            if ($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne 0x8664) {
                throw "Not a Windows x64 executable: $exe"
            }
        } finally { $reader.Dispose() }
    }

    # Explicit allowlist: runtime binaries; public documentation; fictional examples only.
    $publicFiles = @(
        'LICENSE','THIRD-PARTY-NOTICES.md','README.md','CHANGELOG.md','CONTRIBUTING.md',
        'documentation/architecture.md','documentation/acceptance.md','documentation/collaboration.md',
        'documentation/gantt_chart.md','documentation/mcp.md','documentation/member_manager.md',
        'documentation/operation_manual.adoc','documentation/save_data.md','documentation/save_data.schema.json',
        'documentation/status_bar.md','documentation/task_editor_spec.md',
        'documentation/examples/trial.json','documentation/examples/read-only.jsonl'
    )
    foreach ($relative in $publicFiles) {
        $target = Join-Path $stage $relative
        New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force | Out-Null
        Copy-Item -LiteralPath (Join-Path $repo $relative) -Destination $target
    }
    # Fail closed if publishing a project unexpectedly emits content beyond the known runtime files.
    $expected = @(
        'gui/MainApplication.exe','gui/MainApplication.dll','gui/MainApplication.deps.json',
        'gui/MainApplication.runtimeconfig.json','gui/SchedulerCore.dll','gui/Microsoft.Xaml.Behaviors.dll',
        'mcp/SchedulerMcp.exe','mcp/SchedulerMcp.dll','mcp/SchedulerMcp.deps.json',
        'mcp/SchedulerMcp.runtimeconfig.json','mcp/SchedulerCore.dll'
    ) + $publicFiles
    $actual = @(Get-ChildItem -LiteralPath $stage -Recurse -File |
        ForEach-Object { [IO.Path]::GetRelativePath($stage, $_.FullName).Replace('\','/') })
    if (Compare-Object ($expected | Sort-Object -CaseSensitive) ($actual | Sort-Object -CaseSensitive) -CaseSensitive) {
        throw "Unexpected publish file set. Inspect: $stage"
    }
    # Stable order, paths and timestamp; no machine-specific manifest or timestamp.
    $stream = [IO.File]::Open($archive, [IO.FileMode]::CreateNew)
    try {
        $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create, $true)
        try {
            $entries = [string[]]$expected
            [Array]::Sort($entries, [StringComparer]::Ordinal)
            foreach ($relative in $entries) {
                $entry = $zip.CreateEntry("$name/$relative", [IO.Compression.CompressionLevel]::Optimal)
                $entry.LastWriteTime = [DateTimeOffset]::new(1980,1,1,0,0,0,[TimeSpan]::Zero)
                $source = [IO.File]::OpenRead((Join-Path $stage $relative))
                try {
                    $destination = $entry.Open()
                    try { $source.CopyTo($destination) } finally { $destination.Dispose() }
                } finally { $source.Dispose() }
            }
        } finally { $zip.Dispose() }
    } finally { $stream.Dispose() }
    $hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText($hashFile, "$hash  $name.zip" + [Environment]::NewLine, [Text.UTF8Encoding]::new($false))
    Write-Output "ZIP: $archive"
    Write-Output "SHA256: $hash"
    Write-Output "Staging files: $stage"
} finally {
    Pop-Location
}
