$hadPreviousFlag = Test-Path Env:NEXUS_RUN_SQL_INTEGRATION_TESTS
$previousFlag = $env:NEXUS_RUN_SQL_INTEGRATION_TESTS
$testExitCode = 1

$filter = 'FullyQualifiedName=NEXUS_WindowsForms.Tests.DatabaseServiceSqlIntegrationTests.SaveSameGuidAndContent_UsesRealDatabaseService_AndDoesNotDuplicateOrIncrementStatsTwice|FullyQualifiedName=NEXUS_WindowsForms.Tests.DatabaseServiceSqlIntegrationTests.SaveDifferentGuid_InsertsAnotherResultAndUpdatesStatisticsOncePerGuid|FullyQualifiedName=NEXUS_WindowsForms.Tests.DatabaseServiceSqlIntegrationTests.SameGuidWithDifferentContent_ReportsConflictAndPreservesOriginalResultAndStats|FullyQualifiedName=NEXUS_WindowsForms.Tests.DatabaseServiceSqlIntegrationTests.SameGuidAndSummaryWithDifferentDecision_ReportsConflictAndPreservesOriginalDecisionAndStats'

try {
    $env:NEXUS_RUN_SQL_INTEGRATION_TESTS = '1'
    & dotnet test tests/NEXUS_WindowsForms.Tests/NEXUS_WindowsForms.Tests.csproj --no-build --filter $filter
    $testExitCode = $LASTEXITCODE
}
finally {
    if ($hadPreviousFlag) {
        Set-Item Env:NEXUS_RUN_SQL_INTEGRATION_TESTS -Value $previousFlag
    }
    else {
        Remove-Item Env:NEXUS_RUN_SQL_INTEGRATION_TESTS -ErrorAction SilentlyContinue
    }
}

exit $testExitCode
