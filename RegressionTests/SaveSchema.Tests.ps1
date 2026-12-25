#Requires -Version 7.5
$ErrorActionPreference = 'Stop'
$schema = Join-Path $PSScriptRoot '../documentation/save_data.schema.json'
$sample = Get-Content (Join-Path $PSScriptRoot '../documentation/examples/trial.json') -Raw

function Test-WorkspaceCase([string]$Name, [bool]$Expected, [scriptblock]$Change) {
    # Keep timestamp strings intact, including absent offsets.
    $data = $sample | ConvertFrom-Json -AsHashtable -DateKind String
    $node = $data.projects[0].'task-editor'.nodes[0]
    $details = $node.details
    $entry = $details.'progress-history'[0]
    & $Change
    $json = ConvertTo-Json -InputObject $data -Depth 16
    $actual = Test-Json -Json $json -SchemaFile $schema -ErrorAction SilentlyContinue
    if ($actual -ne $Expected) { throw "Unexpected schema result for $Name" }
    "PASS schema $Name"
}

Test-WorkspaceCase 'UTC and omitted history' $true {}
Test-WorkspaceCase 'legacy offset' $true {
    $entry.Remove('source')
    $entry.'verified-at' = '2024-03-04T10:00:00.0000000+09:00'
}
Test-WorkspaceCase 'complete' $true { $entry.percent = 100; $entry.remaining = ''; $entry.source = $null }
Test-WorkspaceCase 'null history' $true { $details.'progress-history' = $null }
Test-WorkspaceCase 'node type' $false { $node.type = 'UnexpectedNode' }
Test-WorkspaceCase 'missing offset' $false { $entry.'verified-at' = '2024-03-04T01:00:00' }
Test-WorkspaceCase 'invalid offset' $false { $entry.'verified-at' = '2024-03-04T01:00:00+15:00' }
Test-WorkspaceCase 'blank evidence' $false { $entry.evidence = "　`t" }
Test-WorkspaceCase 'partial' $false { $entry.percent = 25; $entry.remaining = '' }
Test-WorkspaceCase 'blank remaining' $false { $entry.percent = 99; $entry.remaining = ' ' }
Test-WorkspaceCase 'unknown property' $false { $entry.extra = $true }
Test-WorkspaceCase 'missing remaining' $false { $entry.Remove('remaining') }
Test-WorkspaceCase 'null entry' $false { $details.'progress-history'[0] = $null }
