$outputPath = Join-Path $PSScriptRoot 'ULTIMATE_PROJECT_BACKLOG.md'
$output = @()
$output += "# ULTIMATE PROJECT BACKLOG"
$output += "This file contains a comprehensive list of ALL remaining technical debt, TODOs, FIXMEs, bugs, and NotImplementedExceptions across the entire Firefall PIN codebase. (Generated automatically)"
$output += ""

$matches = Get-ChildItem -Path $PSScriptRoot -Include *.cs -Recurse -Exclude "obj", "bin" | Select-String -Pattern "(?i)TODO|FIXME|NotImplementedException"

$grouped = $matches | Group-Object -Property { $_.Path.Replace("$PSScriptRoot\", "") } | Sort-Object Name

foreach ($group in $grouped) {
    $output += "## File: $($group.Name)"
    foreach ($match in $group.Group) {
        $lineText = $match.Line.Trim()
        if ($lineText.Length -gt 150) {
            $lineText = $lineText.Substring(0, 147) + "..."
        }
        $output += "- **Line $($match.LineNumber)**: `$($lineText)`"
    }
    $output += ""
}

$output | Out-File -FilePath $outputPath -Encoding UTF8
Write-Output "Done"
