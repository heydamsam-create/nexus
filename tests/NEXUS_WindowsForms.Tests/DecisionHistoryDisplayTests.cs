using NEXUS_WindowsForms.Models;
using Xunit;

namespace NEXUS_WindowsForms.Tests;

public sealed class DecisionHistoryDisplayTests
{
    [Fact]
    public void FormatDecisionHistory_ShowsStoredStepStageAndOptionInOrder()
    {
        var result = new MissionResult();
        result.DecisionHistoryEntries.Add(new MissionDecisionHistoryEntry(2, "Exploration", "SEND_PROBE"));
        result.DecisionHistoryEntries.Add(new MissionDecisionHistoryEntry(5, "Approach", "FOLLOW_SIGNAL"));

        string formatted = FormRegistros.FormatDecisionHistory(result);

        Assert.Equal(
            string.Join(Environment.NewLine,
                "• Paso 2 — Exploration: SEND_PROBE",
                "• Paso 5 — Approach: FOLLOW_SIGNAL"),
            formatted);
    }

    [Fact]
    public void FormatDecisionHistory_LegacyDecisionWithoutStageUsesFallbackLabel()
    {
        var result = new MissionResult();
        result.DecisionHistoryEntries.Add(new MissionDecisionHistoryEntry(1, string.Empty, "LEGACY_OPTION"));

        string formatted = FormRegistros.FormatDecisionHistory(result);

        Assert.Equal("• Paso 1 — Etapa no registrada: LEGACY_OPTION", formatted);
    }

    [Fact]
    public void FormatDecisionHistory_UsesTypedDecisionHistoryWhenStoredRowsAreEmpty()
    {
        var result = new MissionResult();
        result.DecisionHistory.Add(new MissionDecision("Exploration", "SEND_PROBE"));
        result.DecisionHistory.Add(new MissionDecision("Approach", "FOLLOW_SIGNAL"));

        string formatted = FormRegistros.FormatDecisionHistory(result);

        Assert.Equal(
            string.Join(Environment.NewLine,
                "• Paso 1 — Exploration: SEND_PROBE",
                "• Paso 2 — Approach: FOLLOW_SIGNAL"),
            formatted);
    }

    [Fact]
    public void FormatDecisionHistory_LegacyOptionOnlyRemainsVisible()
    {
        var result = new MissionResult();
        result.Decisions.Add("LEGACY_OPTION");

        string formatted = FormRegistros.FormatDecisionHistory(result);

        Assert.Equal("• Paso 1 — Etapa no registrada: LEGACY_OPTION", formatted);
    }
}
