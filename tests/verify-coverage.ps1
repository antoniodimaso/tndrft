param(
    [Parameter(Mandatory = $false)]
    [string] $ResultsDirectory = "TestResults"
)

$ErrorActionPreference = "Stop"
$coverageFile = Get-ChildItem -LiteralPath $ResultsDirectory -Recurse -Filter "coverage.cobertura.xml" |
    Sort-Object LastWriteTimeUtc -Descending |
    Select-Object -First 1

if ($null -eq $coverageFile) {
    throw "No coverage.cobertura.xml file was found under '$ResultsDirectory'."
}

[xml] $coverage = Get-Content -LiteralPath $coverageFile.FullName
$thresholds = [ordered]@{
    "tndrft.Domain" = @(0.85, 0.75)
    "tndrft.Application" = @(0.85, 0.75)
    "tndrft.Infrastructure" = @(0.85, 0.75)
    "tndrft.Extensibility" = @(0.85, 0.75)
    "tndrft.ImportExport" = @(0.70, 0.60)
    "tndrft.Presentation" = @(0.70, 0.60)
    "tndrft" = @(0.70, 0.60)
}

$failures = [System.Collections.Generic.List[string]]::new()
foreach ($packageName in $thresholds.Keys) {
    $package = $coverage.coverage.packages.package | Where-Object { $_.name -eq $packageName }
    if ($null -eq $package) {
        $failures.Add("$packageName is absent from the coverage report.")
        continue
    }

    $lineRate = [double]::Parse($package.'line-rate', [Globalization.CultureInfo]::InvariantCulture)
    $branchRate = [double]::Parse($package.'branch-rate', [Globalization.CultureInfo]::InvariantCulture)
    $requiredLineRate = $thresholds[$packageName][0]
    $requiredBranchRate = $thresholds[$packageName][1]
    Write-Host ("{0,-24} lines {1,6:P1}  branches {2,6:P1}" -f $packageName, $lineRate, $branchRate)

    if ($lineRate -lt $requiredLineRate) {
        $failures.Add("$packageName line coverage is $($lineRate.ToString('P1')), below $($requiredLineRate.ToString('P0')).")
    }
    if ($branchRate -lt $requiredBranchRate) {
        $failures.Add("$packageName branch coverage is $($branchRate.ToString('P1')), below $($requiredBranchRate.ToString('P0')).")
    }
}

if ($failures.Count -gt 0) {
    throw "Coverage gate failed:`n - $($failures -join "`n - ")"
}

Write-Host "All .NET coverage thresholds are satisfied."
