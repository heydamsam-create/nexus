namespace NEXUS_WindowsForms.Models
{
    internal sealed record MissionDecisionHistoryEntry(int NumeroPaso, string Etapa, string OpcionElegida);

    public enum MissionSyncStatus
    {
        LocalOnly = 0,
        Pending = 1,
        Synchronized = 2
    }

    /// <summary>
    /// Mission result and the local outbox metadata used to synchronize it with SQL Server.
    /// </summary>
    public sealed class MissionResult
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public int? IdExpedicion { get; set; }
        public string NombreCadete { get; set; } = "Cadete Vance";
        public MissionSyncStatus EstadoSincronizacion { get; set; } = MissionSyncStatus.LocalOnly;
        public List<MissionDecision> DecisionHistory { get; set; } = new();
        [System.Text.Json.Serialization.JsonIgnore]
        internal List<MissionDecisionHistoryEntry> DecisionHistoryEntries { get; set; } = new();
        [System.Text.Json.Serialization.JsonExtensionData]
        public Dictionary<string, System.Text.Json.JsonElement>? AdditionalData { get; set; } = new();
        public string MissionName { get; set; } = string.Empty;
        public DateTime CompletedAt { get; set; }
        public string Outcome { get; set; } = string.Empty;
        public string Summary { get; set; } = string.Empty;
        public int Score { get; set; }
        public int OxygenRemaining { get; set; }
        public int HullIntegrity { get; set; }
        public int DataRecovered { get; set; }
        public List<string> Decisions { get; set; } = new();

        [System.Text.Json.Serialization.JsonIgnore]
        internal bool ResultadoEnColaLocal { get; set; }

        [System.Text.Json.Serialization.JsonIgnore]
        internal string? ErrorSincronizacion { get; set; }

        [System.Text.Json.Serialization.JsonIgnore]
        internal bool SqlConfirmadoEnEstaEjecucion { get; set; }
    }
}
