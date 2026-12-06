using Microsoft.Data.SqlClient;
using NEXUS_WindowsForms.Models;
using NEXUS_WindowsForms.Services;
using System.Runtime.ExceptionServices;
using Xunit;

namespace NEXUS_WindowsForms.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SqlServerIntegrationCollection
{
    public const string Name = "NEXUS SQL Server integration";
}

/// <summary>
/// SQL integration tests are opt-in. Set NEXUS_RUN_SQL_INTEGRATION_TESTS=1 to enable them.
/// The target guard intentionally fails closed unless it is the authorized isolated database.
/// </summary>
public sealed class SqlIntegrationFactAttribute : FactAttribute
{
    public SqlIntegrationFactAttribute()
    {
        if (!string.Equals(
                Environment.GetEnvironmentVariable("NEXUS_RUN_SQL_INTEGRATION_TESTS"),
                "1",
                StringComparison.Ordinal))
        {
            Skip = "Set NEXUS_RUN_SQL_INTEGRATION_TESTS=1 to enable SQL integration tests.";
        }
    }
}

[Collection(SqlServerIntegrationCollection.Name)]
public sealed class DatabaseServiceSqlIntegrationTests
{
    [SqlIntegrationFact]
    public void SaveSameGuidAndContent_UsesRealDatabaseService_AndDoesNotDuplicateOrIncrementStatsTwice()
    {
        RunInIsolatedDatabase(scope =>
        {
            string cadetName = scope.CreateUniqueCadet();
            int cadetId = scope.CadetId!.Value;
            CadetStats initial = scope.ReadCadetStats(cadetId);
            Assert.Equal(new CadetStats(0, 0), initial);

            MissionResult result = CreateResult(Guid.NewGuid(), score: 74);
            var decisions = new List<MissionDecision>
            {
                new("Exploration", "SEND_PROBE"),
                new("Approach", "FOLLOW_SIGNAL")
            };

            scope.SaveWithRealService(result, cadetName, decisions);
            CadetStats afterFirstSave = scope.ReadCadetStats(cadetId);
            Assert.Equal(new CadetStats(1, 74), afterFirstSave);
            Assert.Equal(1, scope.CountResults(result.Id));
            Assert.Equal(2, scope.CountDecisionsForResult(result.Id));
            Assert.Equal(decisions, scope.ReadDecisionsForResult(result.Id));

            // This deliberately calls DatabaseService.GuardarResultadoMision again with the same payload.
            scope.SaveWithRealService(result, cadetName, decisions);

            Assert.Equal(1, scope.CountResults(result.Id));
            Assert.Equal(2, scope.CountDecisionsForResult(result.Id));
            Assert.Equal(decisions, scope.ReadDecisionsForResult(result.Id));
            Assert.Equal(afterFirstSave, scope.ReadCadetStats(cadetId));
            Assert.Equal(initial.ExpedicionesTotales + 1, scope.ReadCadetStats(cadetId).ExpedicionesTotales);

            // Also verify the SQL unique index directly. The attempted duplicate is rolled back either way.
            scope.AssertDuplicateGuidRejectedByUniqueIndex(result);
            Assert.Equal(1, scope.CountResults(result.Id));
            Assert.Equal(afterFirstSave, scope.ReadCadetStats(cadetId));
        });
    }

    [SqlIntegrationFact]
    public void SaveDifferentGuid_InsertsAnotherResultAndUpdatesStatisticsOncePerGuid()
    {
        RunInIsolatedDatabase(scope =>
        {
            string cadetName = scope.CreateUniqueCadet();
            int cadetId = scope.CadetId!.Value;
            CadetStats initial = scope.ReadCadetStats(cadetId);
            Assert.Equal(new CadetStats(0, 0), initial);

            MissionResult first = CreateResult(Guid.NewGuid(), score: 63);
            MissionResult second = CreateResult(Guid.NewGuid(), score: 91);
            Assert.NotEqual(first.Id, second.Id);

            scope.SaveWithRealService(first, cadetName, decisions: null);
            Assert.Equal(new CadetStats(1, 63), scope.ReadCadetStats(cadetId));

            scope.SaveWithRealService(second, cadetName, decisions: null);

            Assert.Equal(1, scope.CountResults(first.Id));
            Assert.Equal(1, scope.CountResults(second.Id));
            Assert.Equal(new CadetStats(2, 91), scope.ReadCadetStats(cadetId));
        });
    }

    [SqlIntegrationFact]
    public void LegacyRowsWithNullResultGuid_RemainCompatibleWithFilteredUniqueIndex()
    {
        RunInIsolatedDatabase(scope =>
        {
            int firstLegacyId = scope.InsertLegacyNullGuidRow("FIRST");
            int secondLegacyId = scope.InsertLegacyNullGuidRow("SECOND");

            Assert.NotEqual(firstLegacyId, secondLegacyId);
            Assert.True(scope.IsLegacyNullGuidRow(firstLegacyId));
            Assert.True(scope.IsLegacyNullGuidRow(secondLegacyId));
        });
    }

    [SqlIntegrationFact]
    public void SameGuidWithDifferentContent_ReportsConflictAndPreservesOriginalResultAndStats()
    {
        RunInIsolatedDatabase(scope =>
        {
            string cadetName = scope.CreateUniqueCadet();
            int cadetId = scope.CadetId!.Value;
            CadetStats initial = scope.ReadCadetStats(cadetId);
            MissionResult original = CreateResult(Guid.NewGuid(), score: 82);

            scope.SaveWithRealService(original, cadetName, decisions: null);
            CadetStats afterOriginal = scope.ReadCadetStats(cadetId);
            Assert.Equal(new CadetStats(1, 82), afterOriginal);

            MissionResult conflicting = CreateResult(original.Id, score: original.Score);
            conflicting.Summary = "DIFFERENT CONTENT WITH THE SAME TEST GUID";

            Assert.Throws<MissionResultConflictException>(() =>
                scope.SaveWithRealService(conflicting, cadetName, decisions: null));

            Assert.Equal(1, scope.CountResults(original.Id));
            Assert.Equal(original.Summary, scope.ReadResultSummary(original.Id));
            Assert.Equal(afterOriginal, scope.ReadCadetStats(cadetId));
            Assert.Equal(initial.ExpedicionesTotales + 1, afterOriginal.ExpedicionesTotales);
        });
    }

    [SqlIntegrationFact]
    public void SameGuidAndSummaryWithDifferentDecision_ReportsConflictAndPreservesOriginalDecisionAndStats()
    {
        RunInIsolatedDatabase(scope =>
        {
            string cadetName = scope.CreateUniqueCadet();
            int cadetId = scope.CadetId!.Value;
            CadetStats initial = scope.ReadCadetStats(cadetId);
            MissionResult original = CreateResult(Guid.NewGuid(), score: 86);
            var originalDecisions = new List<MissionDecision>
            {
                new("Exploration", "SEND_PROBE"),
                new("Approach", "FOLLOW_SIGNAL")
            };

            scope.SaveWithRealService(original, cadetName, originalDecisions);
            CadetStats afterOriginal = scope.ReadCadetStats(cadetId);
            Assert.Equal(new CadetStats(1, 86), afterOriginal);

            List<MissionDecision> conflictingDecisions = new()
            {
                new("Exploration", "SEND_PROBE"),
                new("Approach", "IGNORE_SIGNAL")
            };

            Assert.Throws<MissionResultConflictException>(() =>
                scope.SaveWithRealService(original, cadetName, conflictingDecisions));

            Assert.Equal(1, scope.CountResults(original.Id));
            Assert.Equal(original.Summary, scope.ReadResultSummary(original.Id));
            Assert.Equal(originalDecisions, scope.ReadDecisionsForResult(original.Id));
            Assert.Equal(afterOriginal, scope.ReadCadetStats(cadetId));
            Assert.Equal(initial.ExpedicionesTotales + 1, afterOriginal.ExpedicionesTotales);
        });
    }

    [SqlIntegrationFact]
    public void TransactionFailure_RollsBackResultDecisionsAndCadetStatistics()
    {
        RunInIsolatedDatabase(scope =>
        {
            string cadetName = scope.CreateUniqueCadet();
            int cadetId = scope.CadetId!.Value;
            CadetStats initial = scope.ReadCadetStats(cadetId);
            Assert.Equal(new CadetStats(0, 0), initial);
            Assert.Equal(0, scope.CountExpeditionsForCadet(cadetId));

            MissionResult result = CreateResult(Guid.NewGuid(), score: 88);
            var decisions = new List<MissionDecision>
            {
                new("Exploration", "SEND_PROBE"),
                new("Approach", "FOLLOW_SIGNAL")
            };
            string triggerName = scope.CreateTemporaryStatsFailureTriggerName();
            Exception? testFailure = null;

            try
            {
                scope.CreateStatsFailureTrigger(triggerName, cadetId);

                SqlException failure = Assert.Throws<SqlException>(() =>
                    scope.SaveWithRealService(result, cadetName, decisions));

                Assert.Equal(51010, failure.Number);
                Assert.Equal(0, scope.CountResults(result.Id));
                Assert.Equal(0, scope.CountDecisionsForResult(result.Id));
                Assert.Equal(0, scope.CountExpeditionsForCadet(cadetId));
                Assert.Equal(initial, scope.ReadCadetStats(cadetId));
            }
            catch (Exception exception)
            {
                testFailure = exception;
                throw;
            }
            finally
            {
                try
                {
                    scope.DropTemporaryTrigger(triggerName);
                }
                catch (Exception cleanupException)
                {
                    if (testFailure is null)
                    {
                        ExceptionDispatchInfo.Capture(cleanupException).Throw();
                    }

                    testFailure.Data["NEXUS.SqlIntegration.TriggerCleanupException"] = cleanupException;
                }
            }
        });
    }

    private static MissionResult CreateResult(Guid id, int score) => new()
    {
        Id = id,
        MissionName = "NEXUS SQL INTEGRATION TEST",
        CompletedAt = new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Unspecified),
        Outcome = "TEST OUTCOME",
        Summary = "NEXUS SQL INTEGRATION TEST RESULT",
        Score = score,
        OxygenRemaining = 87,
        HullIntegrity = 76,
        DataRecovered = 54
    };

    private static void RunInIsolatedDatabase(Action<SqlTestScope> test)
    {
        var scope = new SqlTestScope();
        Exception? testFailure = null;
        try
        {
            scope.AssertTargetDatabase();
            scope.TargetVerified = true;
            test(scope);
        }
        catch (Exception exception)
        {
            testFailure = exception;
            throw;
        }
        finally
        {
            Exception? teardownFailure = null;
            try
            {
                if (scope.TargetVerified)
                {
                    scope.CleanupOwnedRows();
                }
            }
            catch (Exception cleanupException)
            {
                teardownFailure = cleanupException;
            }
            finally
            {
                try
                {
                    scope.Dispose();
                }
                catch (Exception disposeException)
                {
                    teardownFailure = teardownFailure is null
                        ? disposeException
                        : new AggregateException("SQL test cleanup and environment restoration both failed.", teardownFailure, disposeException);
                }
            }

            if (teardownFailure is not null)
            {
                if (testFailure is not null)
                {
                    testFailure.Data["NEXUS.SqlIntegration.TeardownException"] = teardownFailure;
                }
                else
                {
                    ExceptionDispatchInfo.Capture(teardownFailure).Throw();
                }
            }
        }
    }

    private sealed record CadetStats(int ExpedicionesTotales, int MejorPuntuacion);

    private sealed class SqlTestScope : IDisposable
    {
        internal const string EnableTestsEnvironmentVariable = "NEXUS_RUN_SQL_INTEGRATION_TESTS";
        private const string ConnectionStringEnvironmentVariable = "NEXUS_SQL_CONNECTION_STRING";
        private const string AuthorizedDataSource = @"localhost\SQLEXPRESS";
        private const string AuthorizedDatabase = "NexusDB_IdempotencyTest";
        private const int AuthorizedDatabaseId = 7;
        private const string ExpectedServerName = @"DESKTOP-LCFKC8Q\SQLEXPRESS";

        private readonly string? _previousConnectionString;
        private readonly HashSet<Guid> _resultIds = new();
        private readonly HashSet<int> _legacyBitacoraIds = new();
        private bool _disposed;

        public DatabaseService Database { get; }
        public bool TargetVerified { get; set; }
        public int? CadetId { get; private set; }
        public string? CadetName { get; private set; }

        public SqlTestScope()
        {
            _previousConnectionString = Environment.GetEnvironmentVariable(ConnectionStringEnvironmentVariable);
            Environment.SetEnvironmentVariable(
                ConnectionStringEnvironmentVariable,
                $"Server={AuthorizedDataSource};Database={AuthorizedDatabase};Trusted_Connection=True;TrustServerCertificate=True;");
            Database = new DatabaseService();
        }

        public void AssertTargetDatabase()
        {
            using SqlConnection connection = Database.GetConnection();
            Assert.Equal(AuthorizedDataSource, connection.DataSource, ignoreCase: true);
            Assert.Equal(AuthorizedDatabase, connection.Database, ignoreCase: true);
            connection.Open();

            const string identitySql = @"
                SELECT CAST(SERVERPROPERTY('ServerName') AS nvarchar(128)), DB_NAME(), DB_ID();";
            using SqlCommand command = new(identitySql, connection);
            using SqlDataReader reader = command.ExecuteReader();
            Assert.True(reader.Read());
            Assert.Equal(ExpectedServerName, reader.GetString(0), ignoreCase: true);
            Assert.Equal(AuthorizedDatabase, reader.GetString(1), ignoreCase: true);
            Assert.Equal(AuthorizedDatabaseId, Convert.ToInt32(reader.GetValue(2)));
        }

        public string CreateUniqueCadet()
        {
            AssertTargetDatabase();
            CadetName = $"NEXUS_IT_{Guid.NewGuid():N}";

            using SqlConnection connection = Database.GetConnection();
            connection.Open();
            using SqlTransaction transaction = connection.BeginTransaction();
            try
            {
                using SqlCommand check = new(
                    "SELECT COUNT(*) FROM dbo.Cadetes WHERE NombreCadete = @NombreCadete;",
                    connection,
                    transaction);
                check.Parameters.AddWithValue("@NombreCadete", CadetName);
                Assert.Equal(0, Convert.ToInt32(check.ExecuteScalar()));

                AssertTargetDatabase();
                using SqlCommand insert = new(
                    @"INSERT INTO dbo.Cadetes (NombreCadete, Rango)
                      OUTPUT INSERTED.IdCadete
                      VALUES (@NombreCadete, N'Cadete de Exploración');",
                    connection,
                    transaction);
                insert.Parameters.AddWithValue("@NombreCadete", CadetName);
                CadetId = Convert.ToInt32(insert.ExecuteScalar());
                transaction.Commit();
            }
            catch
            {
                try
                {
                    transaction.Rollback();
                }
                catch
                {
                    // Preserve the setup failure; cleanup still uses a captured cadet ID if available.
                }

                throw;
            }
            return CadetName;
        }

        public void SaveWithRealService(
            MissionResult result,
            string cadetName,
            IReadOnlyList<MissionDecision>? decisions)
        {
            _resultIds.Add(result.Id);
            AssertTargetDatabase();
            Database.GuardarResultadoMision(result, idExpedicion: null, nombreCadete: cadetName, decisiones: decisions);
        }

        public CadetStats ReadCadetStats(int cadetId)
        {
            AssertTargetDatabase();
            using SqlConnection connection = Database.GetConnection();
            connection.Open();
            const string sql = @"
                SELECT ExpedicionesTotales, MejorPuntuacion
                FROM dbo.Cadetes
                WHERE IdCadete = @IdCadete;";
            using SqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@IdCadete", cadetId);
            using SqlDataReader reader = command.ExecuteReader();
            Assert.True(reader.Read());
            return new CadetStats(reader.GetInt32(0), reader.GetInt32(1));
        }

        public int CountExpeditionsForCadet(int cadetId)
        {
            AssertTargetDatabase();
            using SqlConnection connection = Database.GetConnection();
            connection.Open();
            using SqlCommand command = new(
                "SELECT COUNT(*) FROM dbo.Expediciones WHERE IdCadete = @IdCadete;",
                connection);
            command.Parameters.AddWithValue("@IdCadete", cadetId);
            return Convert.ToInt32(command.ExecuteScalar());
        }

        public string CreateTemporaryStatsFailureTriggerName()
        {
            return $"TR_NEXUS_IT_StatsFailure_{Guid.NewGuid():N}";
        }

        public void CreateStatsFailureTrigger(string triggerName, int cadetId)
        {
            AssertTargetDatabase();
            ValidateTemporaryTriggerName(triggerName);
            if (cadetId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(cadetId));
            }

            using SqlConnection connection = Database.GetConnection();
            connection.Open();
            string sql = $@"
                CREATE TRIGGER dbo.[{triggerName}]
                ON dbo.Cadetes
                AFTER UPDATE
                AS
                BEGIN
                    SET NOCOUNT ON;

                    IF EXISTS
                    (
                        SELECT 1
                        FROM inserted AS updatedCadet
                        INNER JOIN deleted AS previousCadet
                            ON previousCadet.IdCadete = updatedCadet.IdCadete
                        WHERE updatedCadet.IdCadete = {cadetId}
                          AND updatedCadet.ExpedicionesTotales = previousCadet.ExpedicionesTotales + 1
                    )
                    BEGIN
                        THROW 51010, 'NEXUS_SQL_INTEGRATION_FORCED_STATS_FAILURE', 1;
                    END;
                END;";

            using SqlCommand command = new(sql, connection);
            command.ExecuteNonQuery();
        }

        public void DropTemporaryTrigger(string triggerName)
        {
            AssertTargetDatabase();
            ValidateTemporaryTriggerName(triggerName);

            using SqlConnection connection = Database.GetConnection();
            connection.Open();
            const string sql = @"
                DECLARE @triggerObjectName nvarchar(258) =
                    QUOTENAME(N'dbo') + N'.' + QUOTENAME(@TriggerName);
                IF OBJECT_ID(@triggerObjectName, N'TR') IS NOT NULL
                BEGIN
                    DECLARE @dropSql nvarchar(400) = N'DROP TRIGGER ' + @triggerObjectName + N';';
                    EXEC sys.sp_executesql @dropSql;
                END;
                SELECT OBJECT_ID(@triggerObjectName, N'TR');";

            using SqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@TriggerName", triggerName);
            object? remainingTrigger = command.ExecuteScalar();
            Assert.True(
                remainingTrigger is null || remainingTrigger == DBNull.Value,
                $"The temporary SQL trigger {triggerName} still exists after cleanup.");
        }

        private static void ValidateTemporaryTriggerName(string triggerName)
        {
            const string prefix = "TR_NEXUS_IT_StatsFailure_";
            if (!triggerName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(triggerName[prefix.Length..], "N", out _))
            {
                throw new ArgumentException("Only a generated NEXUS integration-test trigger can be used.", nameof(triggerName));
            }
        }

        public int CountResults(Guid resultId)
        {
            AssertTargetDatabase();
            using SqlConnection connection = Database.GetConnection();
            connection.Open();
            using SqlCommand command = new(
                "SELECT COUNT(*) FROM dbo.BitacoraMisiones WHERE IdResultadoCliente = @IdResultadoCliente;",
                connection);
            command.Parameters.AddWithValue("@IdResultadoCliente", resultId);
            return Convert.ToInt32(command.ExecuteScalar());
        }

        public int CountDecisionsForResult(Guid resultId)
        {
            AssertTargetDatabase();
            using SqlConnection connection = Database.GetConnection();
            connection.Open();
            const string sql = @"
                SELECT COUNT(*)
                FROM dbo.DecisionesExpedicion d
                INNER JOIN dbo.BitacoraMisiones b ON b.IdExpedicion = d.IdExpedicion
                WHERE b.IdResultadoCliente = @IdResultadoCliente;";
            using SqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@IdResultadoCliente", resultId);
            return Convert.ToInt32(command.ExecuteScalar());
        }

        public List<MissionDecision> ReadDecisionsForResult(Guid resultId)
        {
            AssertTargetDatabase();
            using SqlConnection connection = Database.GetConnection();
            connection.Open();
            const string sql = @"
                SELECT d.Etapa, d.OpcionElegida
                FROM dbo.DecisionesExpedicion d
                INNER JOIN dbo.BitacoraMisiones b ON b.IdExpedicion = d.IdExpedicion
                WHERE b.IdResultadoCliente = @IdResultadoCliente
                ORDER BY d.NumeroPaso ASC;";
            using SqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@IdResultadoCliente", resultId);
            using SqlDataReader reader = command.ExecuteReader();
            var decisions = new List<MissionDecision>();
            while (reader.Read())
            {
                decisions.Add(new MissionDecision(reader.GetString(0), reader.GetString(1)));
            }

            return decisions;
        }

        public string ReadResultSummary(Guid resultId)
        {
            AssertTargetDatabase();
            using SqlConnection connection = Database.GetConnection();
            connection.Open();
            using SqlCommand command = new(
                "SELECT Resumen FROM dbo.BitacoraMisiones WHERE IdResultadoCliente = @IdResultadoCliente;",
                connection);
            command.Parameters.AddWithValue("@IdResultadoCliente", resultId);
            return (string?)command.ExecuteScalar() ?? throw new InvalidOperationException(
                $"No result row was found for test GUID {resultId}.");
        }

        public void AssertDuplicateGuidRejectedByUniqueIndex(MissionResult result)
        {
            AssertTargetDatabase();
            using SqlConnection connection = Database.GetConnection();
            connection.Open();
            using SqlTransaction transaction = connection.BeginTransaction();
            SqlException? duplicateError = null;
            Exception? operationError = null;

            try
            {
                const string sql = @"
                    INSERT INTO dbo.BitacoraMisiones
                    (IdResultadoCliente, IdExpedicion, NombreMision, Desenlace, Resumen,
                     PuntuacionTotal, OxigenoFinal, CascoFinal, DatosFinales, FechaFinalizacion)
                    VALUES
                    (@IdResultadoCliente, NULL, @NombreMision, @Desenlace, @Resumen,
                     @Puntuacion, @Oxigeno, @Casco, @Datos, @Fecha);";
                using SqlCommand command = new(sql, connection, transaction);
                AddResultParameters(command, result);
                command.ExecuteNonQuery();
            }
            catch (SqlException exception)
            {
                duplicateError = exception;
                operationError = exception;
            }
            catch (Exception exception)
            {
                operationError = exception;
                throw;
            }
            finally
            {
                try
                {
                    transaction.Rollback();
                }
                catch (Exception rollbackException)
                {
                    if (operationError is not null)
                    {
                        operationError.Data["NEXUS.SqlIntegration.RollbackException"] = rollbackException;
                    }
                    else
                    {
                        throw;
                    }
                }
            }

            Assert.NotNull(duplicateError);
            Assert.Contains(duplicateError!.Number, new[] { 2601, 2627 });
        }

        public int InsertLegacyNullGuidRow(string suffix)
        {
            AssertTargetDatabase();
            Guid marker = Guid.NewGuid();
            const string sql = @"
                INSERT INTO dbo.BitacoraMisiones
                (IdResultadoCliente, IdExpedicion, NombreMision, Desenlace, Resumen,
                 PuntuacionTotal, OxigenoFinal, CascoFinal, DatosFinales, FechaFinalizacion)
                OUTPUT INSERTED.IdBitacora
                VALUES
                (NULL, NULL, @NombreMision, N'LEGACY TEST', @Resumen, 0, 100, 100, 0, @Fecha);";

            using SqlConnection connection = Database.GetConnection();
            connection.Open();
            using SqlTransaction transaction = connection.BeginTransaction();
            try
            {
                using SqlCommand command = new(sql, connection, transaction);
                command.Parameters.AddWithValue("@NombreMision", $"NEXUS_IT_NULL_{marker:N}_{suffix}");
                command.Parameters.AddWithValue("@Resumen", $"Legacy NULL GUID test row {marker:N} {suffix}");
                command.Parameters.Add("@Fecha", System.Data.SqlDbType.DateTime2).Value = DateTime.UtcNow;
                int bitacoraId = Convert.ToInt32(command.ExecuteScalar());
                _legacyBitacoraIds.Add(bitacoraId);
                transaction.Commit();
                return bitacoraId;
            }
            catch
            {
                try
                {
                    transaction.Rollback();
                }
                catch
                {
                    // Preserve the setup failure; a captured bitacora ID remains eligible for cleanup.
                }

                throw;
            }
        }

        public bool IsLegacyNullGuidRow(int bitacoraId)
        {
            AssertTargetDatabase();
            using SqlConnection connection = Database.GetConnection();
            connection.Open();
            using SqlCommand command = new(
                "SELECT COUNT(*) FROM dbo.BitacoraMisiones WHERE IdBitacora = @IdBitacora AND IdResultadoCliente IS NULL;",
                connection);
            command.Parameters.AddWithValue("@IdBitacora", bitacoraId);
            return Convert.ToInt32(command.ExecuteScalar()) == 1;
        }

        public void CleanupOwnedRows()
        {
            if (_resultIds.Count == 0 && _legacyBitacoraIds.Count == 0 && !CadetId.HasValue)
            {
                return;
            }

            AssertTargetDatabase();
            using SqlConnection connection = Database.GetConnection();
            connection.Open();
            using SqlTransaction transaction = connection.BeginTransaction();

            try
            {
                var ownedExpeditionIds = new HashSet<int>();
                foreach (Guid resultId in _resultIds)
                {
                    using SqlCommand findExpedition = new(
                        "SELECT IdExpedicion FROM dbo.BitacoraMisiones WHERE IdResultadoCliente = @IdResultadoCliente AND IdExpedicion IS NOT NULL;",
                        connection,
                        transaction);
                    findExpedition.Parameters.AddWithValue("@IdResultadoCliente", resultId);
                    using SqlDataReader reader = findExpedition.ExecuteReader();
                    while (reader.Read())
                    {
                        ownedExpeditionIds.Add(reader.GetInt32(0));
                    }
                }

                foreach (Guid resultId in _resultIds)
                {
                    using SqlCommand command = new(
                        "DELETE FROM dbo.BitacoraMisiones WHERE IdResultadoCliente = @IdResultadoCliente;",
                        connection,
                        transaction);
                    command.Parameters.AddWithValue("@IdResultadoCliente", resultId);
                    command.ExecuteNonQuery();
                }

                foreach (int bitacoraId in _legacyBitacoraIds)
                {
                    using SqlCommand command = new(
                        "DELETE FROM dbo.BitacoraMisiones WHERE IdBitacora = @IdBitacora;",
                        connection,
                        transaction);
                    command.Parameters.AddWithValue("@IdBitacora", bitacoraId);
                    command.ExecuteNonQuery();
                }

                if (CadetId.HasValue)
                {
                    foreach (int expeditionId in ownedExpeditionIds)
                    {
                        using (SqlCommand deleteDecisions = new(
                                   "DELETE FROM dbo.DecisionesExpedicion WHERE IdExpedicion = @IdExpedicion;",
                                   connection,
                                   transaction))
                        {
                            deleteDecisions.Parameters.AddWithValue("@IdExpedicion", expeditionId);
                            deleteDecisions.ExecuteNonQuery();
                        }

                        using (SqlCommand deleteShipState = new(
                                   "DELETE FROM dbo.EstadoNave WHERE IdExpedicion = @IdExpedicion;",
                                   connection,
                                   transaction))
                        {
                            deleteShipState.Parameters.AddWithValue("@IdExpedicion", expeditionId);
                            deleteShipState.ExecuteNonQuery();
                        }

                        using SqlCommand deleteExpedition = new(
                            "DELETE FROM dbo.Expediciones WHERE IdExpedicion = @IdExpedicion AND IdCadete = @IdCadete;",
                            connection,
                            transaction);
                        deleteExpedition.Parameters.AddWithValue("@IdExpedicion", expeditionId);
                        deleteExpedition.Parameters.AddWithValue("@IdCadete", CadetId.Value);
                        deleteExpedition.ExecuteNonQuery();
                    }

                    using SqlCommand hasOtherExpeditions = new(
                        "SELECT COUNT(*) FROM dbo.Expediciones WHERE IdCadete = @IdCadete;",
                        connection,
                        transaction);
                    hasOtherExpeditions.Parameters.AddWithValue("@IdCadete", CadetId.Value);
                    if (Convert.ToInt32(hasOtherExpeditions.ExecuteScalar()) == 0)
                    {
                        using SqlCommand deleteCadet = new(
                            "DELETE FROM dbo.Cadetes WHERE IdCadete = @IdCadete AND NombreCadete = @NombreCadete;",
                            connection,
                            transaction);
                        deleteCadet.Parameters.AddWithValue("@IdCadete", CadetId.Value);
                        deleteCadet.Parameters.AddWithValue("@NombreCadete", CadetName!);
                        deleteCadet.ExecuteNonQuery();
                    }
                }

                transaction.Commit();
            }
            catch
            {
                try
                {
                    transaction.Rollback();
                }
                catch
                {
                    // Keep the cleanup error while attempting to preserve transaction safety.
                }

                throw;
            }
        }

        private static void AddResultParameters(SqlCommand command, MissionResult result)
        {
            command.Parameters.AddWithValue("@IdResultadoCliente", result.Id);
            command.Parameters.AddWithValue("@NombreMision", result.MissionName);
            command.Parameters.AddWithValue("@Desenlace", result.Outcome);
            command.Parameters.AddWithValue("@Resumen", result.Summary);
            command.Parameters.AddWithValue("@Puntuacion", result.Score);
            command.Parameters.AddWithValue("@Oxigeno", result.OxygenRemaining);
            command.Parameters.AddWithValue("@Casco", result.HullIntegrity);
            command.Parameters.AddWithValue("@Datos", result.DataRecovered);
            command.Parameters.Add("@Fecha", System.Data.SqlDbType.DateTime2).Value = result.CompletedAt;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            Environment.SetEnvironmentVariable(ConnectionStringEnvironmentVariable, _previousConnectionString);
            _disposed = true;
        }
    }
}
