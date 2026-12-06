using System.Text.Json;
using System.Text.Json.Serialization;
using NEXUS_WindowsForms.Models;

namespace NEXUS_WindowsForms.Services
{
    internal enum MissionQueueOutcome
    {
        Queued,
        RetryPending,
        AlreadySynchronized,
        LocalOnlyGuidCollision,
        ExistingIdWithDifferentResult,
        AmbiguousHistoryId,
        StorageFailed
    }

    /// <summary>
    /// Lee y guarda resultados de misión en el perfil local del usuario.
    /// </summary>
    internal sealed class MissionHistoryStore
    {
        private readonly object _syncRoot = new();
        private readonly string _filePath;
        private readonly JsonSerializerOptions _jsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        public MissionHistoryStore()
            : this(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NEXUS",
                "mission-history.json"))
        {
        }

        internal MissionHistoryStore(string filePath)
        {
            _filePath = filePath;
            _jsonOptions.Converters.Add(new JsonStringEnumConverter());
        }

        public bool TryLoad(out List<MissionResult> results, out string errorMessage)
        {
            lock (_syncRoot)
            {
                try
                {
                    results = ReadAll();
                    errorMessage = string.Empty;
                    return true;
                }
                catch (Exception exception)
                {
                    results = new List<MissionResult>();
                    errorMessage = $"No se pudo leer el historial: {exception.Message}";
                    return false;
                }
            }
        }

        public bool TrySave(MissionResult result, out bool alreadySaved, out string errorMessage)
        {
            lock (_syncRoot)
            {
                string temporaryPath = _filePath + ".tmp";

                try
                {
                    List<MissionResult> results = ReadAll();
                    alreadySaved = results.Any(item => item.Id == result.Id);
                    if (alreadySaved)
                    {
                        errorMessage = string.Empty;
                        return true;
                    }

                    result.EstadoSincronizacion = MissionSyncStatus.LocalOnly;
                    results.Add(result);
                    WriteAll(results, temporaryPath);

                    errorMessage = string.Empty;
                    return true;
                }
                catch (Exception exception)
                {
                    alreadySaved = false;
                    errorMessage = $"No se pudo guardar el resultado: {exception.Message}";

                    try
                    {
                        if (File.Exists(temporaryPath))
                        {
                            File.Delete(temporaryPath);
                        }
                    }
                    catch
                    {
                        // El error principal se conserva para mostrarlo en la aplicación.
                    }

                    return false;
                }
            }
        }

        public MissionQueueOutcome TryQueuePending(MissionResult result, out string errorMessage)
        {
            lock (_syncRoot)
            {
                string temporaryPath = _filePath + ".tmp";

                try
                {
                    List<MissionResult> results = ReadAll();
                    List<int> matchingIndexes = FindMatchingIndexes(results, result.Id);

                    if (matchingIndexes.Count > 1)
                    {
                        errorMessage = $"No se actualizó el resultado {result.Id}: el historial contiene varias filas con ese ID y requiere revisión manual.";
                        result.ResultadoEnColaLocal = false;
                        return MissionQueueOutcome.AmbiguousHistoryId;
                    }

                    int existingIndex = matchingIndexes.Count == 1 ? matchingIndexes[0] : -1;

                    if (existingIndex >= 0)
                    {
                        MissionResult existing = results[existingIndex];
                        if (existing.EstadoSincronizacion == MissionSyncStatus.LocalOnly)
                        {
                            result.ResultadoEnColaLocal = false;
                            errorMessage = $"El GUID {result.Id} ya pertenece a un registro histórico LocalOnly. Se conserva intacto y no se envía a SQL.";
                            return MissionQueueOutcome.LocalOnlyGuidCollision;
                        }

                        if (!SameMissionPayload(existing, result))
                        {
                            result.ResultadoEnColaLocal = false;
                            errorMessage = $"El GUID {result.Id} ya existe con contenido distinto. Se conserva el registro existente y no se envía a SQL.";
                            return MissionQueueOutcome.ExistingIdWithDifferentResult;
                        }

                        if (existing.EstadoSincronizacion == MissionSyncStatus.Synchronized)
                        {
                            result.EstadoSincronizacion = MissionSyncStatus.Synchronized;
                            result.ResultadoEnColaLocal = true;
                            errorMessage = string.Empty;
                            return MissionQueueOutcome.AlreadySynchronized;
                        }

                        if (existing.EstadoSincronizacion == MissionSyncStatus.Pending)
                        {
                            result.EstadoSincronizacion = MissionSyncStatus.Pending;
                            result.ResultadoEnColaLocal = true;
                            errorMessage = string.Empty;
                            return MissionQueueOutcome.RetryPending;
                        }

                        result.ResultadoEnColaLocal = false;
                        errorMessage = $"El GUID {result.Id} tiene un estado de sincronización no reconocido. Requiere revisión manual.";
                        return MissionQueueOutcome.ExistingIdWithDifferentResult;
                    }

                    result.EstadoSincronizacion = MissionSyncStatus.Pending;
                    result.ResultadoEnColaLocal = true;
                    results.Add(result);

                    WriteAll(results, temporaryPath);
                    errorMessage = string.Empty;
                    return MissionQueueOutcome.Queued;
                }
                catch (Exception exception)
                {
                    result.ResultadoEnColaLocal = false;
                    errorMessage = $"No se pudo encolar el resultado localmente: {exception.Message}";
                    TryDeleteTemporaryFile(temporaryPath);
                    return MissionQueueOutcome.StorageFailed;
                }
            }
        }

        private static bool SameMissionPayload(MissionResult existing, MissionResult candidate)
        {
            return existing.Id == candidate.Id &&
                existing.IdExpedicion == candidate.IdExpedicion &&
                string.Equals(existing.NombreCadete, candidate.NombreCadete, StringComparison.Ordinal) &&
                string.Equals(existing.MissionName, candidate.MissionName, StringComparison.Ordinal) &&
                existing.CompletedAt == candidate.CompletedAt &&
                string.Equals(existing.Outcome, candidate.Outcome, StringComparison.Ordinal) &&
                string.Equals(existing.Summary, candidate.Summary, StringComparison.Ordinal) &&
                existing.Score == candidate.Score &&
                existing.OxygenRemaining == candidate.OxygenRemaining &&
                existing.HullIntegrity == candidate.HullIntegrity &&
                existing.DataRecovered == candidate.DataRecovered &&
                existing.Decisions.SequenceEqual(candidate.Decisions) &&
                existing.DecisionHistory.SequenceEqual(candidate.DecisionHistory);
        }

        public bool TryMarkSynchronized(MissionResult result, out string errorMessage)
        {
            lock (_syncRoot)
            {
                string temporaryPath = _filePath + ".tmp";
                bool hadLocalRecord = result.ResultadoEnColaLocal;

                try
                {
                    List<MissionResult> results = ReadAll();
                    List<int> matchingIndexes = FindMatchingIndexes(results, result.Id);
                    if (matchingIndexes.Count > 1)
                    {
                        result.EstadoSincronizacion = MissionSyncStatus.Pending;
                        result.ResultadoEnColaLocal = hadLocalRecord;
                        errorMessage = $"No se actualizó el estado del resultado {result.Id}: el historial contiene varias filas con ese ID y requiere revisión manual.";
                        return false;
                    }

                    result.EstadoSincronizacion = MissionSyncStatus.Synchronized;
                    result.ResultadoEnColaLocal = true;
                    int existingIndex = matchingIndexes.Count == 1 ? matchingIndexes[0] : -1;

                    if (existingIndex >= 0)
                    {
                        results[existingIndex] = result;
                    }
                    else
                    {
                        results.Add(result);
                    }

                    WriteAll(results, temporaryPath);
                    errorMessage = string.Empty;
                    return true;
                }
                catch (Exception exception)
                {
                    result.EstadoSincronizacion = MissionSyncStatus.Pending;
                    result.ResultadoEnColaLocal = hadLocalRecord;
                    errorMessage = $"SQL confirmó el resultado, pero no se pudo actualizar el historial local: {exception.Message}";
                    TryDeleteTemporaryFile(temporaryPath);
                    return false;
                }
            }
        }

        private void WriteAll(List<MissionResult> results, string temporaryPath)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            string json = JsonSerializer.Serialize(results, _jsonOptions);
            File.WriteAllText(temporaryPath, json);
            File.Move(temporaryPath, _filePath, true);
        }

        private static void TryDeleteTemporaryFile(string temporaryPath)
        {
            try
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
            catch
            {
                // Preserve the original storage error.
            }
        }

        private static List<int> FindMatchingIndexes(List<MissionResult> results, Guid id)
        {
            var indexes = new List<int>();
            for (int index = 0; index < results.Count; index++)
            {
                if (results[index].Id == id)
                {
                    indexes.Add(index);
                }
            }

            return indexes;
        }

        private List<MissionResult> ReadAll()
        {
            if (!File.Exists(_filePath))
            {
                return new List<MissionResult>();
            }

            string json = File.ReadAllText(_filePath);
            if (string.IsNullOrWhiteSpace(json))
            {
                return new List<MissionResult>();
            }

            List<MissionResult>? savedResults = JsonSerializer.Deserialize<List<MissionResult>>(json, _jsonOptions);
            var preservedResults = new List<MissionResult>();

            foreach (MissionResult? result in savedResults ?? new List<MissionResult>())
            {
                if (result is null)
                {
                    throw new InvalidDataException("El historial contiene una fila nula. Se conserva el archivo original y se requiere revisión manual antes de escribirlo.");
                }

                result.Decisions ??= new List<string>();
                result.DecisionHistory ??= new List<MissionDecision>();
                if (string.IsNullOrWhiteSpace(result.NombreCadete))
                {
                    result.NombreCadete = "Cadete Vance";
                }
                preservedResults.Add(result);
            }

            return preservedResults
                .OrderByDescending(result => result.CompletedAt)
                .ToList();
        }
    }
}
