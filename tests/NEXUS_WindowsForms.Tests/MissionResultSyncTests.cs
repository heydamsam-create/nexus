using System.Text.Json;
using NEXUS_WindowsForms.Models;
using NEXUS_WindowsForms.Services;
using Xunit;

namespace NEXUS_WindowsForms.Tests;

public class MissionResultSyncTests
{
    [Fact]
    public void SaveAndSynchronize_QueuesCompleteResultBeforeSql_ThenMarksItSynchronized()
    {
        using var history = new TemporaryHistory();
        var result = CreatePendingResult();
        bool writerObservedDurablePendingRecord = false;
        var coordinator = new MissionResultSyncCoordinator(history.Store, currentResult =>
        {
            Assert.True(history.Store.TryLoad(out List<MissionResult> saved, out _));
            MissionResult queued = Assert.Single(saved);
            writerObservedDurablePendingRecord = queued.Id == currentResult.Id &&
                queued.EstadoSincronizacion == MissionSyncStatus.Pending &&
                queued.IdExpedicion == currentResult.IdExpedicion &&
                queued.NombreCadete == currentResult.NombreCadete &&
                queued.DecisionHistory.SequenceEqual(currentResult.DecisionHistory);
        });

        MissionSyncAttempt attempt = coordinator.SaveAndSynchronize(result);

        Assert.True(writerObservedDurablePendingRecord);
        Assert.True(attempt.SqlConfirmed);
        Assert.True(attempt.LocalStatusSaved);
        Assert.Equal(MissionSyncStatus.Synchronized, result.EstadoSincronizacion);
        Assert.True(history.Store.TryLoad(out List<MissionResult> finalResults, out _));
        Assert.Equal(MissionSyncStatus.Synchronized, Assert.Single(finalResults).EstadoSincronizacion);
    }

    [Fact]
    public void SqlUnavailable_LeavesPendingForRestartAndReconnect()
    {
        using var history = new TemporaryHistory();
        MissionResult result = CreatePendingResult();
        var offlineCoordinator = new MissionResultSyncCoordinator(history.Store, _ =>
            throw new InvalidOperationException("SQL offline"));

        MissionSyncAttempt failedAttempt = offlineCoordinator.SaveAndSynchronize(result);

        Assert.False(failedAttempt.SqlConfirmed);
        Assert.True(failedAttempt.LocalPendingSaved);
        Assert.Equal(MissionSyncStatus.Pending, result.EstadoSincronizacion);

        var restartedStore = new MissionHistoryStore(history.FilePath);
        var availableWriter = new FakeIdempotentSqlWriter();
        var restartedCoordinator = new MissionResultSyncCoordinator(restartedStore, availableWriter.Save);
        MissionSyncRetryReport retry = restartedCoordinator.RetryPending();

        Assert.Equal(1, retry.PendingAtStart);
        Assert.Equal(1, retry.Synchronized);
        Assert.Equal(0, retry.StillPending);
        Assert.Equal(1, availableWriter.InsertCount);
        Assert.True(restartedStore.TryLoad(out List<MissionResult> results, out _));
        MissionResult restored = Assert.Single(results);
        Assert.Equal(result.Id, restored.Id);
        Assert.Equal(result.IdExpedicion, restored.IdExpedicion);
        Assert.Equal(result.NombreCadete, restored.NombreCadete);
        Assert.Equal(result.DecisionHistory, restored.DecisionHistory);
        Assert.Equal(MissionSyncStatus.Synchronized, restored.EstadoSincronizacion);
    }

    [Fact]
    public void RetryOfAlreadySynchronizedResult_DoesNotCallSqlAgain()
    {
        using var history = new TemporaryHistory();
        var writer = new FakeIdempotentSqlWriter();
        var coordinator = new MissionResultSyncCoordinator(history.Store, writer.Save);
        coordinator.SaveAndSynchronize(CreatePendingResult());

        MissionSyncRetryReport retry = coordinator.RetryPending();

        Assert.Equal(0, retry.PendingAtStart);
        Assert.Equal(1, writer.CallCount);
        Assert.Equal(1, writer.InsertCount);
        Assert.Equal(1, writer.CadetExpeditionsTotal);
    }

    [Fact]
    public void AmbiguousSqlConfirmation_RetryWithSameIdDoesNotDuplicateResultOrCadetStats()
    {
        using var history = new TemporaryHistory();
        var writer = new FakeIdempotentSqlWriter { ThrowAfterFirstCommit = true };
        MissionResult result = CreatePendingResult();
        var coordinator = new MissionResultSyncCoordinator(history.Store, writer.Save);

        MissionSyncAttempt ambiguousAttempt = coordinator.SaveAndSynchronize(result);

        Assert.False(ambiguousAttempt.SqlConfirmed);
        Assert.True(ambiguousAttempt.LocalPendingSaved);
        Assert.Equal(1, writer.InsertCount);
        Assert.Equal(1, writer.CadetExpeditionsTotal);

        MissionSyncRetryReport retry = coordinator.RetryPending();

        Assert.Equal(1, retry.Synchronized);
        Assert.Equal(0, retry.StillPending);
        Assert.Equal(2, writer.CallCount);
        Assert.Equal(1, writer.InsertCount);
        Assert.Equal(1, writer.CadetExpeditionsTotal);
    }

    [Fact]
    public void LegacyJsonRecord_RemainsLocalOnlyAndIsNotAutomaticallyQueued()
    {
        using var history = new TemporaryHistory();
        string legacyJson = """
            [{
              "Id":"6d0a52bc-8c73-4a0c-9d83-163d41fe8760",
              "MissionName":"Operación Umbral de Eos",
              "CompletedAt":"2026-01-02T03:04:05",
              "Outcome":"ANOMALÍA CONTENIDA",
              "Summary":"Legacy result",
              "Score":180,
              "OxygenRemaining":60,
              "HullIntegrity":70,
              "DataRecovered":50,
              "Decisions":["CONTENER EL NÚCLEO"]
            }]
            """;
        File.WriteAllText(history.FilePath, legacyJson);
        var writer = new FakeIdempotentSqlWriter();
        var coordinator = new MissionResultSyncCoordinator(history.Store, writer.Save);

        MissionSyncRetryReport retry = coordinator.RetryPending();

        Assert.Equal(0, retry.PendingAtStart);
        Assert.Equal(0, writer.CallCount);
        Assert.True(history.Store.TryLoad(out List<MissionResult> results, out _));
        MissionResult legacy = Assert.Single(results);
        Assert.Equal(MissionSyncStatus.LocalOnly, legacy.EstadoSincronizacion);
        Assert.Null(legacy.IdExpedicion);
        Assert.Empty(legacy.DecisionHistory);
        Assert.Equal("Cadete Vance", legacy.NombreCadete);
    }

    [Fact]
    public void QueueAndStatusUpdates_UpsertByResultIdWithoutDuplicateJsonEntries()
    {
        using var history = new TemporaryHistory();
        MissionResult result = CreatePendingResult();

        Assert.Equal(MissionQueueOutcome.Queued, history.Store.TryQueuePending(result, out _));
        Assert.Equal(MissionQueueOutcome.RetryPending, history.Store.TryQueuePending(result, out _));
        Assert.True(history.Store.TryMarkSynchronized(result, out _));

        Assert.True(history.Store.TryLoad(out List<MissionResult> results, out _));
        Assert.Equal(MissionSyncStatus.Synchronized, Assert.Single(results).EstadoSincronizacion);
    }

    [Fact]
    public void LegacyHistoryWithDuplicateIds_IsPreservedAndAmbiguousUpdateDoesNotRewriteFile()
    {
        using var history = new TemporaryHistory();
        Guid duplicateId = Guid.Parse("9b24e053-50d5-44a6-896b-24a1ec90d453");
        string legacyJson = JsonSerializer.Serialize(new[]
        {
            CreateLegacyResult(duplicateId, "Legacy entry A"),
            CreateLegacyResult(duplicateId, "Legacy entry B")
        });
        File.WriteAllText(history.FilePath, legacyJson);
        string originalContents = File.ReadAllText(history.FilePath);

        Assert.True(history.Store.TryLoad(out List<MissionResult> loaded, out _));
        Assert.Equal(2, loaded.Count);
        Assert.All(loaded, result => Assert.Equal(MissionSyncStatus.LocalOnly, result.EstadoSincronizacion));

        MissionResult pending = CreatePendingResult();
        pending.Id = duplicateId;
        MissionQueueOutcome outcome = history.Store.TryQueuePending(pending, out string error);

        Assert.Equal(MissionQueueOutcome.AmbiguousHistoryId, outcome);
        Assert.Contains("varias filas", error);
        Assert.Equal(originalContents, File.ReadAllText(history.FilePath));
    }

    [Fact]
    public void SamePendingResultIdAndPayload_IsRecognizedAsLegitimateRetry()
    {
        using var history = new TemporaryHistory();
        MissionResult original = CreatePendingResult();

        Assert.Equal(MissionQueueOutcome.Queued, history.Store.TryQueuePending(original, out _));
        var retry = new MissionResult
        {
            Id = original.Id,
            IdExpedicion = original.IdExpedicion,
            NombreCadete = original.NombreCadete,
            MissionName = original.MissionName,
            CompletedAt = original.CompletedAt,
            Outcome = original.Outcome,
            Summary = original.Summary,
            Score = original.Score,
            OxygenRemaining = original.OxygenRemaining,
            HullIntegrity = original.HullIntegrity,
            DataRecovered = original.DataRecovered,
            Decisions = original.Decisions.ToList(),
            DecisionHistory = original.DecisionHistory.ToList(),
            EstadoSincronizacion = MissionSyncStatus.Pending
        };

        Assert.Equal(MissionQueueOutcome.RetryPending, history.Store.TryQueuePending(retry, out _));
        Assert.True(history.Store.TryLoad(out List<MissionResult> results, out _));
        Assert.Equal(original.Id, Assert.Single(results).Id);
    }

    [Fact]
    public void LocalOnlyGuidCollision_IsNotReplacedOrSentToSql()
    {
        using var history = new TemporaryHistory();
        Guid sharedId = Guid.Parse("25d35db4-c3bc-4d3c-b435-247bf0de6549");
        MissionResult historical = CreateLegacyResult(sharedId, "Historically preserved summary");
        historical.IdExpedicion = 73;
        Assert.True(history.Store.TrySave(historical, out bool alreadySaved, out _));
        Assert.False(alreadySaved);
        string originalJson = File.ReadAllText(history.FilePath);

        MissionResult newResult = CreatePendingResult();
        newResult.Id = sharedId;
        newResult.IdExpedicion = 99;
        newResult.Summary = "Different result that happens to share the GUID";
        var writer = new FakeIdempotentSqlWriter();
        var coordinator = new MissionResultSyncCoordinator(history.Store, writer.Save);

        MissionSyncAttempt attempt = coordinator.SaveAndSynchronize(newResult);

        Assert.False(attempt.SqlConfirmed);
        Assert.False(attempt.LocalPendingSaved);
        Assert.Contains("LocalOnly", attempt.ErrorMessage);
        Assert.Equal(0, writer.CallCount);
        Assert.Equal(originalJson, File.ReadAllText(history.FilePath));
        Assert.True(history.Store.TryLoad(out List<MissionResult> stored, out _));
        MissionResult preserved = Assert.Single(stored);
        Assert.Equal(sharedId, preserved.Id);
        Assert.Equal(73, preserved.IdExpedicion);
        Assert.Equal("Historically preserved summary", preserved.Summary);
        Assert.Equal(MissionSyncStatus.LocalOnly, preserved.EstadoSincronizacion);
    }

    [Fact]
    public void EmptyLegacyGuid_IsPreservedWhenReadingHistory()
    {
        using var history = new TemporaryHistory();
        string legacyJson = JsonSerializer.Serialize(new[]
        {
            CreateLegacyResult(Guid.Empty, "Legacy entry with empty ID")
        });
        File.WriteAllText(history.FilePath, legacyJson);

        Assert.True(history.Store.TryLoad(out List<MissionResult> loaded, out _));

        MissionResult legacy = Assert.Single(loaded);
        Assert.Equal(Guid.Empty, legacy.Id);
        Assert.Equal(MissionSyncStatus.LocalOnly, legacy.EstadoSincronizacion);
    }

    [Fact]
    public void HistoryWithNullEntry_IsNotRewrittenByQueueAttempt()
    {
        using var history = new TemporaryHistory();
        string originalContents = "[null]";
        File.WriteAllText(history.FilePath, originalContents);

        MissionQueueOutcome outcome = history.Store.TryQueuePending(CreatePendingResult(), out string error);

        Assert.Equal(MissionQueueOutcome.StorageFailed, outcome);
        Assert.Contains("fila nula", error);
        Assert.Equal(originalContents, File.ReadAllText(history.FilePath));
    }

    [Fact]
    public void QueueingNewResult_PreservesUnknownFieldsOnLegacyJsonRecords()
    {
        using var history = new TemporaryHistory();
        string legacyJson = """
            [{
              "Id": "11111111-1111-1111-1111-111111111111",
              "MissionName": "Legacy mission",
              "Summary": "Legacy summary",
              "HistoricalMetadata": { "source": "archive", "reviewed": true }
            }]
            """;
        File.WriteAllText(history.FilePath, legacyJson);

        MissionQueueOutcome outcome = history.Store.TryQueuePending(CreatePendingResult(), out string error);

        Assert.Equal(MissionQueueOutcome.Queued, outcome);
        Assert.Equal(string.Empty, error);
        using JsonDocument updatedHistory = JsonDocument.Parse(File.ReadAllText(history.FilePath));
        JsonElement historicalEntry = updatedHistory.RootElement
            .EnumerateArray()
            .Single(entry => entry.GetProperty("Id").GetGuid() == Guid.Parse("11111111-1111-1111-1111-111111111111"));
        JsonElement metadata = historicalEntry.GetProperty("HistoricalMetadata");
        Assert.Equal("archive", metadata.GetProperty("source").GetString());
        Assert.True(metadata.GetProperty("reviewed").GetBoolean());
        Assert.Equal("Legacy summary", historicalEntry.GetProperty("Summary").GetString());
        Assert.Equal("LocalOnly", historicalEntry.GetProperty("EstadoSincronizacion").GetString());
    }

    [Fact]
    public void LocalAndSqlFailure_RetainsResultAndExpeditionIdForSameIdRetry()
    {
        using var blockedHistory = new BlockedHistory();
        MissionResult result = CreatePendingResult();
        Guid originalId = result.Id;
        int? originalExpeditionId = result.IdExpedicion;
        var offlineCoordinator = new MissionResultSyncCoordinator(blockedHistory.Store, _ =>
            throw new InvalidOperationException("SQL offline"));

        MissionSyncAttempt failedAttempt = offlineCoordinator.SaveAndSynchronize(result);

        Assert.False(failedAttempt.LocalPendingSaved);
        Assert.False(failedAttempt.SqlConfirmed);
        Assert.Equal(originalId, result.Id);
        Assert.Equal(originalExpeditionId, result.IdExpedicion);
        Assert.Equal(MissionSyncStatus.Pending, result.EstadoSincronizacion);

        blockedHistory.MakeWritable();
        var availableWriter = new FakeIdempotentSqlWriter();
        var retryCoordinator = new MissionResultSyncCoordinator(blockedHistory.Store, availableWriter.Save);
        MissionSyncAttempt retry = retryCoordinator.SaveAndSynchronize(result);

        Assert.True(retry.SqlConfirmed);
        Assert.Equal(originalId, result.Id);
        Assert.Equal(originalExpeditionId, result.IdExpedicion);
        Assert.Equal(1, availableWriter.InsertCount);
        Assert.Equal(1, availableWriter.CadetExpeditionsTotal);
        Assert.True(blockedHistory.Store.TryLoad(out List<MissionResult> stored, out _));
        MissionResult saved = Assert.Single(stored);
        Assert.Equal(originalId, saved.Id);
        Assert.Equal(originalExpeditionId, saved.IdExpedicion);
    }

    [Fact]
    public void RestartGuard_RetriesWhenUnpersistedAndBlocksRestartIfRetryFails()
    {
        MissionResult result = CreatePendingResult();
        Guid originalId = result.Id;
        int? originalExpeditionId = result.IdExpedicion;
        bool retryRequested = false;

        bool canRestart = FormMision.CanRestartAfterResultCheck(result, pendingResult =>
        {
            retryRequested = true;
            Assert.Same(result, pendingResult);
            return false;
        });

        Assert.False(canRestart);
        Assert.True(retryRequested);
        Assert.Equal(originalId, result.Id);
        Assert.Equal(originalExpeditionId, result.IdExpedicion);
    }

    [Fact]
    public void RestartGuard_DoesNotChangeNormalFlowWhenResultIsAlreadyPersisted()
    {
        MissionResult result = CreatePendingResult();
        result.ResultadoEnColaLocal = true;
        bool retryRequested = false;

        bool canRestart = FormMision.CanRestartAfterResultCheck(result, _ =>
        {
            retryRequested = true;
            return false;
        });

        Assert.True(canRestart);
        Assert.False(retryRequested);
    }

    [Fact]
    public void PersistedResultComparison_RejectsDifferentPayloadOrDecisionStage()
    {
        MissionResult incoming = CreatePendingResult();
        incoming.CompletedAt = new DateTime(2026, 11, 30, 12, 0, 0).AddTicks(1_234_567);
        var persisted = new PersistedMissionResultSnapshot(
            41,
            7,
            incoming.MissionName,
            incoming.Outcome,
            incoming.Summary,
            incoming.Score,
            incoming.OxygenRemaining,
            incoming.HullIntegrity,
            incoming.DataRecovered,
            incoming.CompletedAt,
            incoming.DecisionHistory.ToList());

        Assert.True(DatabaseService.CoincideResultadoPersistido(incoming, 41, 7, incoming.DecisionHistory, persisted));

        MissionResult changedSummary = CreatePendingResult();
        changedSummary.Id = incoming.Id;
        changedSummary.Summary = "Different summary";
        Assert.False(DatabaseService.CoincideResultadoPersistido(
            changedSummary,
            41,
            7,
            changedSummary.DecisionHistory,
            persisted));

        List<MissionDecision> changedStage = new() { new("Approach", "CONTENER EL NÚCLEO") };
        Assert.False(DatabaseService.CoincideResultadoPersistido(
            incoming,
            41,
            7,
            changedStage,
            persisted));

        MissionResult differentTimestamp = CreatePendingResult();
        differentTimestamp.CompletedAt = incoming.CompletedAt.AddTicks(1);
        Assert.False(DatabaseService.CoincideResultadoPersistido(
            differentTimestamp,
            41,
            7,
            incoming.DecisionHistory,
            persisted));
    }

    [Fact]
    public void AmbiguousSqlConfirmation_RejectsDifferentPayloadAndLeavesLocalResultPending()
    {
        using var history = new TemporaryHistory();
        MissionResult result = CreatePendingResult();
        var persisted = new PersistedMissionResultSnapshot(
            result.IdExpedicion,
            7,
            result.MissionName,
            result.Outcome,
            result.Summary,
            result.Score,
            result.OxygenRemaining,
            result.HullIntegrity,
            result.DataRecovered,
            result.CompletedAt,
            result.DecisionHistory.ToList());

        DatabaseService.ValidarResultadoPersistido(
            result,
            result.IdExpedicion,
            7,
            result.DecisionHistory,
            persisted);

        PersistedMissionResultSnapshot conflictingPersisted = persisted with
        {
            Resumen = "Another concurrent result with the same GUID"
        };
        var coordinator = new MissionResultSyncCoordinator(history.Store, _ =>
            DatabaseService.ValidarResultadoPersistido(
                result,
                result.IdExpedicion,
                7,
                result.DecisionHistory,
                conflictingPersisted));

        MissionSyncAttempt attempt = coordinator.SaveAndSynchronize(result);

        Assert.False(attempt.SqlConfirmed);
        Assert.True(attempt.LocalPendingSaved);
        Assert.Contains("contenido distinto", attempt.ErrorMessage);
        Assert.Equal(MissionSyncStatus.Pending, result.EstadoSincronizacion);
        Assert.True(history.Store.TryLoad(out List<MissionResult> stored, out _));
        Assert.Equal(MissionSyncStatus.Pending, Assert.Single(stored).EstadoSincronizacion);
    }

    private static MissionResult CreateLegacyResult(Guid id, string summary)
    {
        return new MissionResult
        {
            Id = id,
            MissionName = "Legacy mission",
            CompletedAt = new DateTime(2026, 1, 2, 3, 4, 5),
            Outcome = "Legacy outcome",
            Summary = summary,
            Decisions = new List<string> { "Legacy decision" },
            EstadoSincronizacion = MissionSyncStatus.LocalOnly
        };
    }

    private static MissionResult CreatePendingResult()
    {
        return new MissionResult
        {
            Id = Guid.NewGuid(),
            IdExpedicion = 41,
            NombreCadete = "Cadete Test",
            MissionName = "Operación Umbral de Eos",
            CompletedAt = new DateTime(2026, 11, 30, 12, 0, 0),
            Outcome = "ANOMALÍA CONTENIDA",
            Summary = "Test result",
            Score = 180,
            OxygenRemaining = 60,
            HullIntegrity = 70,
            DataRecovered = 50,
            Decisions = new List<string> { "CONTENER EL NÚCLEO" },
            DecisionHistory = new List<MissionDecision>
            {
                new("Core", "CONTENER EL NÚCLEO")
            },
            EstadoSincronizacion = MissionSyncStatus.Pending
        };
    }

    private sealed class FakeIdempotentSqlWriter
    {
        private readonly HashSet<Guid> _syncedIds = new();

        public int CallCount { get; private set; }
        public int InsertCount { get; private set; }
        public int CadetExpeditionsTotal { get; private set; }
        public bool ThrowAfterFirstCommit { get; set; }

        public void Save(MissionResult result)
        {
            CallCount++;
            if (_syncedIds.Add(result.Id))
            {
                InsertCount++;
                CadetExpeditionsTotal++;
                if (ThrowAfterFirstCommit)
                {
                    ThrowAfterFirstCommit = false;
                    throw new InvalidOperationException("Ambiguous commit acknowledgement");
                }
            }
        }
    }

    private sealed class TemporaryHistory : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "NEXUS.Tests", Guid.NewGuid().ToString("N"));

        public string FilePath => Path.Combine(_directory, "mission-history.json");
        public MissionHistoryStore Store { get; }

        public TemporaryHistory()
        {
            Directory.CreateDirectory(_directory);
            Store = new MissionHistoryStore(FilePath);
        }

        public void Dispose()
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
    }

    private sealed class BlockedHistory : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "NEXUS.Tests", Guid.NewGuid().ToString("N"));
        private string BlockedParentPath => Path.Combine(_directory, "blocked-parent");

        public MissionHistoryStore Store { get; }

        public BlockedHistory()
        {
            Directory.CreateDirectory(_directory);
            File.WriteAllText(BlockedParentPath, "temporary blocker");
            Store = new MissionHistoryStore(Path.Combine(BlockedParentPath, "mission-history.json"));
        }

        public void MakeWritable()
        {
            File.Delete(BlockedParentPath);
            Directory.CreateDirectory(BlockedParentPath);
        }

        public void Dispose()
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
            else if (File.Exists(_directory))
            {
                File.Delete(_directory);
            }
        }
    }
}
