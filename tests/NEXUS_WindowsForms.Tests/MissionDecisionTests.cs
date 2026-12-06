using NEXUS_WindowsForms.Models;
using NEXUS_WindowsForms.Services;
using Xunit;

namespace NEXUS_WindowsForms.Tests;

public class MissionDecisionTests
{
    [Fact]
    public void SelectOption_CapturesStageBeforeTransition_AndExplorationActionsUseExplorationStage()
    {
        var game = new MissionGame();

        game.SelectOption("START");
        game.RecordExplorationAction("RECUPERAR DATOS", 0, 0, 5);
        game.CompleteExploration();
        game.SelectOption("SCAN_ORBIT");

        Assert.Collection(
            game.DecisionHistory,
            decision => Assert.Equal(new MissionDecision("Briefing", "INICIAR EXPLORACIÓN"), decision),
            decision => Assert.Equal(new MissionDecision("Exploration", "RECUPERAR DATOS"), decision),
            decision => Assert.Equal(new MissionDecision("Approach", "ESCANEAR DESDE ÓRBITA"), decision));
        Assert.Equal("Signal", game.CurrentStageKey);
    }

    [Fact]
    public void RestoreFromSave_PreservesDecisionStagesAndOrder()
    {
        var savedDecisions = new[]
        {
            new MissionDecision("Briefing", "INICIAR EXPLORACIÓN"),
            new MissionDecision("Exploration", "RECUPERAR DATOS"),
            new MissionDecision("Approach", "ESCANEAR DESDE ÓRBITA"),
            new MissionDecision("Signal", "RESPONDER A LA SEÑAL")
        };
        var game = new MissionGame();

        game.RestoreFromSave("Surface", 88, 95, 32, true, false, true, false, savedDecisions);

        Assert.Equal(savedDecisions, game.DecisionHistory);
        Assert.Equal(savedDecisions.Select(decision => decision.OpcionElegida), game.Decisions);
        Assert.Equal("Surface", game.CurrentStageKey);
    }

    [Fact]
    public void CompleteMission_PreservesFinalDecisionInOrderedPersistenceRows()
    {
        var game = new MissionGame();
        game.SelectOption("START");
        game.RecordExplorationAction("RECUPERAR DATOS", 0, 0, 20);
        game.CompleteExploration();
        game.SelectOption("SCAN_ORBIT");
        game.SelectOption("DECODE");
        game.SelectOption("SEND_PROBE");

        MissionResult? result = game.SelectOption("CONTAIN");

        Assert.NotNull(result);
        Assert.Equal("CONTENER EL NÚCLEO", result!.Decisions[^1]);

        var rows = DatabaseService.PrepararFilasDecisiones(game.DecisionHistory);

        Assert.Equal(game.DecisionHistory.Count, rows.Count);
        Assert.Equal(Enumerable.Range(1, rows.Count), rows.Select(row => row.NumeroPaso));
        Assert.Equal("Core", rows[^1].Etapa);
        Assert.Equal("CONTENER EL NÚCLEO", rows[^1].OpcionElegida);
    }
}
