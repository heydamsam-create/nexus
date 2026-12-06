using NEXUS_WindowsForms.Models;

namespace NEXUS_WindowsForms.Services;

internal sealed record MissionSyncAttempt(
    bool SqlConfirmed,
    bool LocalPendingSaved,
    bool LocalStatusSaved,
    string? ErrorMessage);

internal sealed record MissionSyncRetryReport(
    int PendingAtStart,
    int Synchronized,
    int StillPending,
    string? ErrorMessage);

/// <summary>
/// Coordinates the durable local outbox with SQL result persistence.
/// </summary>
internal sealed class MissionResultSyncCoordinator
{
    private readonly MissionHistoryStore _historyStore;
    private readonly Action<MissionResult> _saveToSql;

    public MissionResultSyncCoordinator(MissionHistoryStore historyStore, Action<MissionResult> saveToSql)
    {
        _historyStore = historyStore;
        _saveToSql = saveToSql;
    }

    public MissionSyncAttempt SaveAndSynchronize(MissionResult result)
    {
        result.EstadoSincronizacion = MissionSyncStatus.Pending;
        result.SqlConfirmadoEnEstaEjecucion = false;
        MissionQueueOutcome queueOutcome = _historyStore.TryQueuePending(result, out string localError);
        result.ResultadoEnColaLocal = queueOutcome is MissionQueueOutcome.Queued or
            MissionQueueOutcome.RetryPending or MissionQueueOutcome.AlreadySynchronized;

        if (queueOutcome is MissionQueueOutcome.LocalOnlyGuidCollision or
            MissionQueueOutcome.ExistingIdWithDifferentResult or
            MissionQueueOutcome.AmbiguousHistoryId)
        {
            result.EstadoSincronizacion = MissionSyncStatus.Pending;
            result.ErrorSincronizacion = localError;
            return new MissionSyncAttempt(false, false, false, localError);
        }

        if (queueOutcome == MissionQueueOutcome.AlreadySynchronized)
        {
            result.EstadoSincronizacion = MissionSyncStatus.Synchronized;
            result.SqlConfirmadoEnEstaEjecucion = true;
            result.ErrorSincronizacion = null;
            return new MissionSyncAttempt(true, true, true, null);
        }

        try
        {
            _saveToSql(result);
        }
        catch (MissionResultConflictException conflict)
        {
            result.EstadoSincronizacion = MissionSyncStatus.Pending;
            result.ErrorSincronizacion = conflict.Message;
            return new MissionSyncAttempt(false, result.ResultadoEnColaLocal, false, conflict.Message);
        }
        catch (Exception sqlException)
        {
            result.EstadoSincronizacion = MissionSyncStatus.Pending;
            result.ErrorSincronizacion = result.ResultadoEnColaLocal
                ? $"SQL Server no está disponible: {sqlException.Message}"
                : $"SQL Server no está disponible y tampoco se pudo guardar la cola local ({localError}): {sqlException.Message}";
            return new MissionSyncAttempt(false, result.ResultadoEnColaLocal, false, result.ErrorSincronizacion);
        }

        result.SqlConfirmadoEnEstaEjecucion = true;
        bool localStatusSaved = _historyStore.TryMarkSynchronized(result, out string statusError);
        if (!localStatusSaved)
        {
            result.EstadoSincronizacion = MissionSyncStatus.Pending;
            result.ErrorSincronizacion = statusError;
            return new MissionSyncAttempt(true, result.ResultadoEnColaLocal, false, statusError);
        }

        result.EstadoSincronizacion = MissionSyncStatus.Synchronized;
        result.ErrorSincronizacion = null;
        return new MissionSyncAttempt(true, true, true, null);
    }

    public MissionSyncRetryReport RetryPending()
    {
        if (!_historyStore.TryLoad(out List<MissionResult> results, out string loadError))
        {
            return new MissionSyncRetryReport(0, 0, 0, loadError);
        }

        List<MissionResult> pending = results
            .Where(result => result.EstadoSincronizacion == MissionSyncStatus.Pending)
            .ToList();
        int synchronized = 0;
        int stillPending = 0;
        string? lastError = null;

        foreach (MissionResult result in pending)
        {
            result.ResultadoEnColaLocal = true;
            result.SqlConfirmadoEnEstaEjecucion = false;
            try
            {
                _saveToSql(result);
                result.SqlConfirmadoEnEstaEjecucion = true;
                if (_historyStore.TryMarkSynchronized(result, out string markError))
                {
                    synchronized++;
                }
                else
                {
                    stillPending++;
                    lastError = markError;
                }
            }
            catch (Exception exception)
            {
                stillPending++;
                lastError = exception.Message;
            }
        }

        return new MissionSyncRetryReport(pending.Count, synchronized, stillPending, lastError);
    }
}
