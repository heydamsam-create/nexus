using System;
using System.Collections.Generic;
using System.Data;
using Microsoft.Data.SqlClient;
using NEXUS_WindowsForms.Models;

namespace NEXUS_WindowsForms.Services
{
    internal sealed record PersistedMissionResultSnapshot(
        int? IdExpedicion,
        int? IdCadete,
        string NombreMision,
        string Desenlace,
        string Resumen,
        int Puntuacion,
        int Oxigeno,
        int Casco,
        int Datos,
        DateTime FechaFinalizacion,
        IReadOnlyList<MissionDecision> Decisiones);

    internal sealed class MissionResultConflictException : InvalidOperationException
    {
        public MissionResultConflictException(Guid resultId)
            : base($"Conflicto de resultado: el GUID {resultId} ya existe en SQL Server con contenido distinto. El registro existente no se modificó.")
        {
        }
    }

    internal sealed class SavedExpeditionInfo
    {
        public int IdExpedicion { get; set; }
        public string NombreCadete { get; set; } = string.Empty;
        public string NombreRanura { get; set; } = string.Empty;
        public string EtapaActual { get; set; } = string.Empty;
        public string? EstadoExploracionJson { get; set; }
        public int Oxigeno { get; set; }
        public int IntegridadCasco { get; set; }
        public int DatosRecuperados { get; set; }
        public bool EscaneoOrbital { get; set; }
        public bool DescensoDirecto { get; set; }
        public bool SenalConfiable { get; set; }
        public bool SondaEnviada { get; set; }
        public DateTime FechaUltimoGuardado { get; set; }
        public List<MissionDecision> Decisiones { get; set; } = new();
    }

    internal sealed class DatabaseService
    {
        // Cadena de conexión hacia tu servidor local SQL Server
        private readonly string _connectionString =
            Environment.GetEnvironmentVariable("NEXUS_SQL_CONNECTION_STRING")
            ?? @"Server=localhost\SQLEXPRESS;Database=NexusDB;Trusted_Connection=True;TrustServerCertificate=True;";

        public SqlConnection GetConnection()
        {
            return new SqlConnection(_connectionString);
        }

        private static void EnsureExplorationStateColumn(SqlConnection connection)
        {
            const string migrationSql = @"
                IF COL_LENGTH('dbo.EstadoNave', 'EstadoExploracionJson') IS NULL
                BEGIN
                    ALTER TABLE dbo.EstadoNave
                        ADD EstadoExploracionJson NVARCHAR(MAX) NULL;
                END;";

            using SqlCommand command = new(migrationSql, connection);
            command.ExecuteNonQuery();
        }

        public bool ProbarConexion(out string mensaje)
        {
            try
            {
                using SqlConnection conn = GetConnection();
                conn.Open();
                mensaje = "Conexión exitosa con NexusDB.";
                return true;
            }
            catch (Exception ex)
            {
                mensaje = $"Error de conexión SQL: {ex.Message}";
                return false;
            }
        }

        /// <summary>
        /// Obtiene o crea el perfil de un cadete por su nombre.
        /// </summary>
        public int ObtenerOCrearCadete(string nombreCadete)
        {
            string nombreLimpio = CadetNameValidator.Normalize(nombreCadete);

            using SqlConnection conn = GetConnection();
            conn.Open();

            const string selectSql = "SELECT IdCadete FROM dbo.Cadetes WHERE NombreCadete = @Nombre;";
            using (SqlCommand selectCmd = new(selectSql, conn))
            {
                selectCmd.Parameters.AddWithValue("@Nombre", nombreLimpio);
                object? existingId = selectCmd.ExecuteScalar();
                if (existingId != null && existingId != DBNull.Value)
                {
                    return Convert.ToInt32(existingId);
                }
            }

            const string insertSql = @"
                INSERT INTO dbo.Cadetes (NombreCadete, Rango)
                OUTPUT INSERTED.IdCadete
                VALUES (@Nombre, 'Cadete de Exploración');";

            using SqlCommand insertCmd = new(insertSql, conn);
            insertCmd.Parameters.AddWithValue("@Nombre", nombreLimpio);
            return Convert.ToInt32(insertCmd.ExecuteScalar());
        }

        /// <summary>
        /// Guarda o actualiza una expedición en curso (partidas guardadas) usando una transacción SQL.
        /// </summary>
        public int GuardarExpedicionEnCurso(
            int? idExpedicionExistente,
            string nombreCadete,
            string nombreRanura,
            string etapaActual,
            int oxigeno,
            int integridadCasco,
            int datosRecuperados,
            bool escaneoOrbital,
            bool descensoDirecto,
            bool senalConfiable,
            bool sondaEnviada,
            IReadOnlyList<MissionDecision> decisiones,
            string? estadoExploracionJson = null)
        {
            int idCadete = ObtenerOCrearCadete(nombreCadete);

            using SqlConnection conn = GetConnection();
            conn.Open();
            EnsureExplorationStateColumn(conn);
            using SqlTransaction tx = conn.BeginTransaction();

            try
            {
                int idExpedicion;

                if (idExpedicionExistente.HasValue && idExpedicionExistente.Value > 0)
                {
                    idExpedicion = idExpedicionExistente.Value;
                    const string updateExpSql = @"
                        UPDATE dbo.Expediciones
                        SET NombreRanura = @Ranura,
                            EtapaActual = @Etapa,
                            EstadoExpedicion = 'EnCurso',
                            FechaUltimoGuardado = SYSDATETIME()
                        WHERE IdExpedicion = @IdExpedicion;";

                    using SqlCommand cmdExp = new(updateExpSql, conn, tx);
                    cmdExp.Parameters.AddWithValue("@Ranura", nombreRanura);
                    cmdExp.Parameters.AddWithValue("@Etapa", etapaActual);
                    cmdExp.Parameters.AddWithValue("@IdExpedicion", idExpedicion);
                    cmdExp.ExecuteNonQuery();

                    const string updateEstadoSql = @"
                        UPDATE dbo.EstadoNave
                        SET Oxigeno = @Oxigeno,
                            IntegridadCasco = @Casco,
                            DatosRecuperados = @Datos,
                            EscaneoOrbital = @Escaneo,
                            DescensoDirecto = @Descenso,
                            SenalConfiable = @Senal,
                            SondaEnviada = @Sonda,
                            EstadoExploracionJson = @EstadoExploracionJson
                        WHERE IdExpedicion = @IdExpedicion;";

                    using SqlCommand cmdEstado = new(updateEstadoSql, conn, tx);
                    cmdEstado.Parameters.AddWithValue("@Oxigeno", oxigeno);
                    cmdEstado.Parameters.AddWithValue("@Casco", integridadCasco);
                    cmdEstado.Parameters.AddWithValue("@Datos", datosRecuperados);
                    cmdEstado.Parameters.AddWithValue("@Escaneo", escaneoOrbital);
                    cmdEstado.Parameters.AddWithValue("@Descenso", descensoDirecto);
                    cmdEstado.Parameters.AddWithValue("@Senal", senalConfiable);
                    cmdEstado.Parameters.AddWithValue("@Sonda", sondaEnviada);
                    cmdEstado.Parameters.AddWithValue("@EstadoExploracionJson", (object?)estadoExploracionJson ?? DBNull.Value);
                    cmdEstado.Parameters.AddWithValue("@IdExpedicion", idExpedicion);
                    cmdEstado.ExecuteNonQuery();
                }
                else
                {
                    const string insertExpSql = @"
                        INSERT INTO dbo.Expediciones (IdCadete, NombreRanura, EtapaActual, EstadoExpedicion)
                        OUTPUT INSERTED.IdExpedicion
                        VALUES (@IdCadete, @Ranura, @Etapa, 'EnCurso');";

                    using SqlCommand cmdExp = new(insertExpSql, conn, tx);
                    cmdExp.Parameters.AddWithValue("@IdCadete", idCadete);
                    cmdExp.Parameters.AddWithValue("@Ranura", nombreRanura);
                    cmdExp.Parameters.AddWithValue("@Etapa", etapaActual);
                    idExpedicion = Convert.ToInt32(cmdExp.ExecuteScalar());

                    const string insertEstadoSql = @"
                        INSERT INTO dbo.EstadoNave
                        (IdExpedicion, Oxigeno, IntegridadCasco, DatosRecuperados, EscaneoOrbital, DescensoDirecto, SenalConfiable, SondaEnviada, EstadoExploracionJson)
                        VALUES
                        (@IdExpedicion, @Oxigeno, @Casco, @Datos, @Escaneo, @Descenso, @Senal, @Sonda, @EstadoExploracionJson);";

                    using SqlCommand cmdEstado = new(insertEstadoSql, conn, tx);
                    cmdEstado.Parameters.AddWithValue("@IdExpedicion", idExpedicion);
                    cmdEstado.Parameters.AddWithValue("@Oxigeno", oxigeno);
                    cmdEstado.Parameters.AddWithValue("@Casco", integridadCasco);
                    cmdEstado.Parameters.AddWithValue("@Datos", datosRecuperados);
                    cmdEstado.Parameters.AddWithValue("@Escaneo", escaneoOrbital);
                    cmdEstado.Parameters.AddWithValue("@Descenso", descensoDirecto);
                    cmdEstado.Parameters.AddWithValue("@Senal", senalConfiable);
                    cmdEstado.Parameters.AddWithValue("@Sonda", sondaEnviada);
                    cmdEstado.Parameters.AddWithValue("@EstadoExploracionJson", (object?)estadoExploracionJson ?? DBNull.Value);
                    cmdEstado.ExecuteNonQuery();
                }

                SincronizarDecisiones(idExpedicion, decisiones, conn, tx);

                tx.Commit();
                return idExpedicion;
            }
            catch
            {
                tx.Rollback();
                throw;
            }
        }

        /// <summary>
        /// Lista las partidas guardadas en curso para poder cargarlas al reiniciar el juego.
        /// </summary>
        public List<SavedExpeditionInfo> ObtenerExpedicionesEnCurso()
        {
            var lista = new List<SavedExpeditionInfo>();
            using SqlConnection conn = GetConnection();
            conn.Open();
            EnsureExplorationStateColumn(conn);

            const string sql = @"
                SELECT e.IdExpedicion, c.NombreCadete, e.NombreRanura, e.EtapaActual, e.FechaUltimoGuardado,
                       n.Oxigeno, n.IntegridadCasco, n.DatosRecuperados,
                       n.EscaneoOrbital, n.DescensoDirecto, n.SenalConfiable, n.SondaEnviada,
                       n.EstadoExploracionJson
                FROM dbo.Expediciones e
                INNER JOIN dbo.Cadetes c ON e.IdCadete = c.IdCadete
                INNER JOIN dbo.EstadoNave n ON e.IdExpedicion = n.IdExpedicion
                WHERE e.EstadoExpedicion = 'EnCurso'
                ORDER BY e.FechaUltimoGuardado DESC;";

            using (SqlCommand cmd = new(sql, conn))
            using (SqlDataReader reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    lista.Add(new SavedExpeditionInfo
                    {
                        IdExpedicion = reader.GetInt32(0),
                        NombreCadete = reader.GetString(1),
                        NombreRanura = reader.GetString(2),
                        EtapaActual = reader.GetString(3),
                        FechaUltimoGuardado = reader.GetDateTime(4),
                        Oxigeno = reader.GetInt32(5),
                        IntegridadCasco = reader.GetInt32(6),
                        DatosRecuperados = reader.GetInt32(7),
                        EscaneoOrbital = reader.GetBoolean(8),
                        DescensoDirecto = reader.GetBoolean(9),
                        SenalConfiable = reader.GetBoolean(10),
                        SondaEnviada = reader.GetBoolean(11),
                        EstadoExploracionJson = reader.IsDBNull(12) ? null : reader.GetString(12)
                    });
                }
            }

            foreach (SavedExpeditionInfo exp in lista)
            {
                const string decSql = @"
                    SELECT Etapa, OpcionElegida
                    FROM dbo.DecisionesExpedicion
                    WHERE IdExpedicion = @IdExpedicion
                    ORDER BY NumeroPaso ASC;";

                using SqlCommand decCmd = new(decSql, conn);
                decCmd.Parameters.AddWithValue("@IdExpedicion", exp.IdExpedicion);
                using SqlDataReader decReader = decCmd.ExecuteReader();
                while (decReader.Read())
                {
                    exp.Decisiones.Add(new MissionDecision(decReader.GetString(0), decReader.GetString(1)));
                }
            }

            return lista;
        }

        /// <summary>
        /// Guarda una misión finalizada en BitacoraMisiones (reemplaza al JSON).
        /// </summary>
        public void GuardarResultadoMision(
            MissionResult result,
            int? idExpedicion = null,
            string nombreCadete = "Cadete Vance",
            IReadOnlyList<MissionDecision>? decisiones = null)
        {
            if (result.Id == Guid.Empty)
            {
                throw new ArgumentException("El resultado debe tener un identificador GUID válido.", nameof(result));
            }

            int? idCadeteExistente = ObtenerIdCadeteExistente(nombreCadete);

            using SqlConnection conn = GetConnection();
            conn.Open();
            using SqlTransaction tx = conn.BeginTransaction();

            try
            {
                const string findResultSql = @"
                    SELECT IdBitacora
                    FROM dbo.BitacoraMisiones WITH (UPDLOCK, HOLDLOCK)
                    WHERE IdResultadoCliente = @IdResultadoCliente;";

                using (SqlCommand findCmd = new(findResultSql, conn, tx))
                {
                    findCmd.Parameters.AddWithValue("@IdResultadoCliente", result.Id);
                    object? existingResultId = findCmd.ExecuteScalar();
                    if (existingResultId != null && existingResultId != DBNull.Value)
                    {
                        PersistedMissionResultSnapshot persisted = ObtenerResultadoPersistido(
                            result.Id,
                            conn,
                            tx) ?? throw new InvalidOperationException(
                                $"No se pudo volver a leer el resultado SQL {result.Id}.");
                        ValidarResultadoPersistido(
                            result,
                            idExpedicion,
                            idCadeteExistente,
                            decisiones,
                            persisted);

                        tx.Commit();
                        return;
                    }
                }

                int idCadete = idCadeteExistente ?? ObtenerOCrearCadete(nombreCadete);

                int? idExpedicionFinal = idExpedicion;
                if ((!idExpedicionFinal.HasValue || idExpedicionFinal.Value <= 0) && decisiones is { Count: > 0 })
                {
                    const string insertCompletedExpeditionSql = @"
                        INSERT INTO dbo.Expediciones (IdCadete, NombreRanura, EtapaActual, EstadoExpedicion)
                        OUTPUT INSERTED.IdExpedicion
                        VALUES (@IdCadete, @Ranura, 'Completed', 'Completada');";

                    using SqlCommand expeditionCmd = new(insertCompletedExpeditionSql, conn, tx);
                    expeditionCmd.Parameters.AddWithValue("@IdCadete", idCadete);
                    expeditionCmd.Parameters.AddWithValue("@Ranura", result.MissionName);
                    idExpedicionFinal = Convert.ToInt32(expeditionCmd.ExecuteScalar());
                }

                const string insertBitacoraSql = @"
                    INSERT INTO dbo.BitacoraMisiones
                    (IdResultadoCliente, IdExpedicion, NombreMision, Desenlace, Resumen, PuntuacionTotal, OxigenoFinal, CascoFinal, DatosFinales, FechaFinalizacion)
                    VALUES
                    (@IdResultadoCliente, @IdExpedicion, @NombreMision, @Desenlace, @Resumen, @Puntuacion, @Oxigeno, @Casco, @Datos, @Fecha);";

                using (SqlCommand cmd = new(insertBitacoraSql, conn, tx))
                {
                    cmd.Parameters.AddWithValue("@IdResultadoCliente", result.Id);
                    cmd.Parameters.AddWithValue("@IdExpedicion", (object?)idExpedicionFinal ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@NombreMision", result.MissionName);
                    cmd.Parameters.AddWithValue("@Desenlace", result.Outcome);
                    cmd.Parameters.AddWithValue("@Resumen", result.Summary);
                    cmd.Parameters.AddWithValue("@Puntuacion", result.Score);
                    cmd.Parameters.AddWithValue("@Oxigeno", result.OxygenRemaining);
                    cmd.Parameters.AddWithValue("@Casco", result.HullIntegrity);
                    cmd.Parameters.AddWithValue("@Datos", result.DataRecovered);
                    cmd.Parameters.Add("@Fecha", SqlDbType.DateTime2).Value = result.CompletedAt;
                    cmd.ExecuteNonQuery();
                }

                if (idExpedicionFinal.HasValue && idExpedicionFinal.Value > 0)
                {
                    if (decisiones is not null)
                    {
                        SincronizarDecisiones(idExpedicionFinal.Value, decisiones, conn, tx);
                    }

                    const string closeExpSql = @"
                        UPDATE dbo.Expediciones
                        SET EstadoExpedicion = 'Completada',
                            EtapaActual = 'Completed',
                            FechaUltimoGuardado = SYSDATETIME()
                        WHERE IdExpedicion = @IdExpedicion;";

                    using SqlCommand closeCmd = new(closeExpSql, conn, tx);
                    closeCmd.Parameters.AddWithValue("@IdExpedicion", idExpedicionFinal.Value);
                    closeCmd.ExecuteNonQuery();
                }

                const string updateCadeteSql = @"
                    UPDATE dbo.Cadetes
                    SET ExpedicionesTotales = ExpedicionesTotales + 1,
                        MejorPuntuacion = CASE WHEN @Score > MejorPuntuacion THEN @Score ELSE MejorPuntuacion END
                    WHERE IdCadete = @IdCadete;";

                using (SqlCommand cadCmd = new(updateCadeteSql, conn, tx))
                {
                    cadCmd.Parameters.AddWithValue("@Score", result.Score);
                    cadCmd.Parameters.AddWithValue("@IdCadete", idCadete);
                    cadCmd.ExecuteNonQuery();
                }

                tx.Commit();
            }
            catch (SqlException)
            {
                try
                {
                    tx.Rollback();
                }
                catch
                {
                    // A failed commit can make the transaction outcome ambiguous; verify by result ID below.
                }

                PersistedMissionResultSnapshot? persistedAfterError = null;
                int? cadetIdAfterError = null;
                bool verificationCompleted = false;
                try
                {
                    using SqlConnection verificationConnection = GetConnection();
                    verificationConnection.Open();
                    persistedAfterError = ObtenerResultadoPersistido(
                        result.Id,
                        verificationConnection,
                        transaction: null);
                    cadetIdAfterError = ObtenerIdCadeteExistente(nombreCadete);
                    verificationCompleted = true;
                }
                catch
                {
                    // Preserve and rethrow the original database exception if verification is also unavailable.
                }

                if (verificationCompleted && persistedAfterError is not null)
                {
                    ValidarResultadoPersistido(
                        result,
                        idExpedicion,
                        cadetIdAfterError,
                        decisiones,
                        persistedAfterError);
                    return;
                }

                throw;
            }
            catch
            {
                try
                {
                    tx.Rollback();
                }
                catch
                {
                    // Preserve the original operation error.
                }
                throw;
            }
        }

        private int? ObtenerIdCadeteExistente(string nombreCadete)
        {
            string nombreLimpio = CadetNameValidator.Normalize(nombreCadete);
            using SqlConnection connection = GetConnection();
            connection.Open();
            const string sql = "SELECT IdCadete FROM dbo.Cadetes WHERE NombreCadete = @Nombre;";
            using SqlCommand command = new(sql, connection);
            command.Parameters.AddWithValue("@Nombre", nombreLimpio);
            object? existingId = command.ExecuteScalar();
            return existingId is null || existingId == DBNull.Value
                ? null
                : Convert.ToInt32(existingId);
        }

        private static PersistedMissionResultSnapshot? ObtenerResultadoPersistido(
            Guid idResultado,
            SqlConnection connection,
            SqlTransaction? transaction)
        {
            const string sql = @"
                SELECT b.IdExpedicion, e.IdCadete, b.NombreMision, b.Desenlace, b.Resumen,
                       b.PuntuacionTotal, b.OxigenoFinal, b.CascoFinal, b.DatosFinales,
                       b.FechaFinalizacion
                FROM dbo.BitacoraMisiones b WITH (UPDLOCK, HOLDLOCK)
                LEFT JOIN dbo.Expediciones e ON e.IdExpedicion = b.IdExpedicion
                WHERE b.IdResultadoCliente = @IdResultadoCliente;";

            int? idExpedicion;
            int? idCadete;
            string nombreMision;
            string desenlace;
            string resumen;
            int puntuacion;
            int oxigeno;
            int casco;
            int datos;
            DateTime fechaFinalizacion;

            using (SqlCommand command = new(sql, connection, transaction))
            {
                command.Parameters.AddWithValue("@IdResultadoCliente", idResultado);
                using SqlDataReader reader = command.ExecuteReader();
                if (!reader.Read())
                {
                    return null;
                }

                idExpedicion = reader.IsDBNull(0) ? null : reader.GetInt32(0);
                idCadete = reader.IsDBNull(1) ? null : reader.GetInt32(1);
                nombreMision = reader.GetString(2);
                desenlace = reader.GetString(3);
                resumen = reader.GetString(4);
                puntuacion = reader.GetInt32(5);
                oxigeno = reader.GetInt32(6);
                casco = reader.GetInt32(7);
                datos = reader.GetInt32(8);
                fechaFinalizacion = reader.GetDateTime(9);
            }

            var decisionesPersistidas = new List<MissionDecision>();
            if (idExpedicion.HasValue)
            {
                const string decisionsSql = @"
                    SELECT Etapa, OpcionElegida
                    FROM dbo.DecisionesExpedicion
                    WHERE IdExpedicion = @IdExpedicion
                    ORDER BY NumeroPaso ASC;";

                using SqlCommand decisionCommand = new(decisionsSql, connection, transaction);
                decisionCommand.Parameters.AddWithValue("@IdExpedicion", idExpedicion.Value);
                using SqlDataReader decisionReader = decisionCommand.ExecuteReader();
                while (decisionReader.Read())
                {
                    decisionesPersistidas.Add(new MissionDecision(
                        decisionReader.GetString(0),
                        decisionReader.GetString(1)));
                }
            }

            return new PersistedMissionResultSnapshot(
                idExpedicion,
                idCadete,
                nombreMision,
                desenlace,
                resumen,
                puntuacion,
                oxigeno,
                casco,
                datos,
                fechaFinalizacion,
                decisionesPersistidas);
        }

        internal static void ValidarResultadoPersistido(
            MissionResult incoming,
            int? idExpedicion,
            int? idCadete,
            IReadOnlyList<MissionDecision>? decisiones,
            PersistedMissionResultSnapshot persisted)
        {
            if (!CoincideResultadoPersistido(incoming, idExpedicion, idCadete, decisiones, persisted))
            {
                throw new MissionResultConflictException(incoming.Id);
            }
        }

        internal static bool CoincideResultadoPersistido(
            MissionResult incoming,
            int? idExpedicion,
            int? idCadete,
            IReadOnlyList<MissionDecision>? decisiones,
            PersistedMissionResultSnapshot persisted)
        {
            IReadOnlyList<MissionDecision> incomingDecisions = decisiones ?? Array.Empty<MissionDecision>();
            bool expeditionMatches = idExpedicion is > 0
                ? persisted.IdExpedicion == idExpedicion
                : incomingDecisions.Count > 0 || persisted.IdExpedicion is null;

            return expeditionMatches &&
                (!persisted.IdCadete.HasValue || persisted.IdCadete == idCadete) &&
                string.Equals(persisted.NombreMision, incoming.MissionName, StringComparison.Ordinal) &&
                string.Equals(persisted.Desenlace, incoming.Outcome, StringComparison.Ordinal) &&
                string.Equals(persisted.Resumen, incoming.Summary, StringComparison.Ordinal) &&
                persisted.Puntuacion == incoming.Score &&
                persisted.Oxigeno == incoming.OxygenRemaining &&
                persisted.Casco == incoming.HullIntegrity &&
                persisted.Datos == incoming.DataRecovered &&
                persisted.FechaFinalizacion == incoming.CompletedAt &&
                persisted.Decisiones.SequenceEqual(incomingDecisions);
        }

        /// <summary>
        /// Carga el historial de misiones completadas desde SQL Server.
        /// </summary>
        public List<MissionResult> ObtenerHistorialMisiones()
        {
            var resultados = new List<MissionResult>();
            using SqlConnection conn = GetConnection();
            conn.Open();

            const string sql = @"
                SELECT b.IdBitacora, b.NombreMision, b.FechaFinalizacion, b.Desenlace,
                       b.Resumen, b.PuntuacionTotal, b.OxigenoFinal, b.CascoFinal, b.DatosFinales,
                       b.IdExpedicion
                FROM dbo.BitacoraMisiones b
                ORDER BY b.FechaFinalizacion DESC;";

            var mapaExpediciones = new Dictionary<MissionResult, int?>();

            using (SqlCommand cmd = new(sql, conn))
            using (SqlDataReader reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    var item = new MissionResult
                    {
                        MissionName = reader.GetString(1),
                        CompletedAt = reader.GetDateTime(2),
                        Outcome = reader.GetString(3),
                        Summary = reader.GetString(4),
                        Score = reader.GetInt32(5),
                        OxygenRemaining = reader.GetInt32(6),
                        HullIntegrity = reader.GetInt32(7),
                        DataRecovered = reader.GetInt32(8)
                    };
                    int? idExp = reader.IsDBNull(9) ? null : reader.GetInt32(9);
                    resultados.Add(item);
                    mapaExpediciones[item] = idExp;
                }
            }

            foreach (var par in mapaExpediciones)
            {
                if (!par.Value.HasValue) continue;

                const string decSql = @"
                    SELECT NumeroPaso, Etapa, OpcionElegida
                    FROM dbo.DecisionesExpedicion
                    WHERE IdExpedicion = @IdExpedicion
                    ORDER BY NumeroPaso ASC;";

                using SqlCommand decCmd = new(decSql, conn);
                decCmd.Parameters.AddWithValue("@IdExpedicion", par.Value.Value);
                using SqlDataReader decReader = decCmd.ExecuteReader();
                while (decReader.Read())
                {
                    int numeroPaso = decReader.GetInt32(0);
                    string etapa = decReader.IsDBNull(1) ? string.Empty : decReader.GetString(1);
                    string opcionElegida = decReader.GetString(2);
                    par.Key.DecisionHistoryEntries.Add(new MissionDecisionHistoryEntry(numeroPaso, etapa, opcionElegida));
                    par.Key.DecisionHistory.Add(new MissionDecision(etapa, opcionElegida));
                    par.Key.Decisions.Add(opcionElegida);
                }
            }

            return resultados;
        }

        internal static List<(int NumeroPaso, string Etapa, string OpcionElegida)> PrepararFilasDecisiones(
            IReadOnlyList<MissionDecision> decisiones)
        {
            return decisiones
                .Select((decision, index) => (index + 1, decision.Etapa, decision.OpcionElegida))
                .ToList();
        }

        private static void SincronizarDecisiones(
            int idExpedicion,
            IReadOnlyList<MissionDecision> decisiones,
            SqlConnection connection,
            SqlTransaction transaction)
        {
            const string deleteDecSql = "DELETE FROM dbo.DecisionesExpedicion WHERE IdExpedicion = @IdExpedicion;";
            using (SqlCommand delCmd = new(deleteDecSql, connection, transaction))
            {
                delCmd.Parameters.AddWithValue("@IdExpedicion", idExpedicion);
                delCmd.ExecuteNonQuery();
            }

            const string insertDecSql = @"
                INSERT INTO dbo.DecisionesExpedicion (IdExpedicion, NumeroPaso, Etapa, OpcionElegida)
                VALUES (@IdExpedicion, @Paso, @Etapa, @Opcion);";

            foreach (var row in PrepararFilasDecisiones(decisiones))
            {
                using SqlCommand decCmd = new(insertDecSql, connection, transaction);
                decCmd.Parameters.AddWithValue("@IdExpedicion", idExpedicion);
                decCmd.Parameters.AddWithValue("@Paso", row.NumeroPaso);
                decCmd.Parameters.AddWithValue("@Etapa", row.Etapa);
                decCmd.Parameters.AddWithValue("@Opcion", row.OpcionElegida);
                decCmd.ExecuteNonQuery();
            }
        }
    }
}
