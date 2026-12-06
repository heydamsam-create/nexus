namespace NEXUS_WindowsForms.Models;

/// <summary>
/// A player decision together with the mission stage in which it was made.
/// </summary>
public sealed record MissionDecision(string Etapa, string OpcionElegida);
