using NEXUS_WindowsForms.Models;
using NEXUS_WindowsForms.Services;

namespace NEXUS_WindowsForms
{
    internal sealed class NexusApplicationContext : ApplicationContext
    {
        private readonly MissionHistoryStore _historyStore;
        private readonly DatabaseService _databaseService;
        private readonly MissionResultSyncCoordinator _resultSyncCoordinator;
        private readonly Form1 _menu;
        private readonly FormMision _mission;
        private readonly FormInformacion _information;
        private readonly FormRegistros _records;
        private bool _isShuttingDown;

        internal NexusApplicationContext()
        {
            _historyStore = new MissionHistoryStore();
            _databaseService = new DatabaseService();
            _resultSyncCoordinator = new MissionResultSyncCoordinator(
                _historyStore,
                result => _databaseService.GuardarResultadoMision(
                    result,
                    result.IdExpedicion,
                    result.NombreCadete,
                    result.DecisionHistory));
            _menu = new Form1();
            _mission = new FormMision();
            _information = new FormInformacion();
            _records = new FormRegistros(_historyStore);

            MainForm = _menu;

            _menu.MissionRequested += (_, _) => ShowScreen(_mission);
            _menu.InformationRequested += (_, _) => ShowScreen(_information);
            _menu.RecordsRequested += (_, _) => OpenRecords();
            _menu.ExitRequested += (_, _) => _menu.Close();

            _mission.MissionCompleted += SaveMissionResult;
            _mission.BackRequested += (_, _) => ShowScreen(_menu);
            _information.BackRequested += (_, _) => ShowScreen(_menu);
            _records.BackRequested += (_, _) => ShowScreen(_menu);

            _mission.FormClosing += OnSecondaryFormClosing;
            _information.FormClosing += OnSecondaryFormClosing;
            _records.FormClosing += OnSecondaryFormClosing;
            _menu.FormClosing += OnMenuFormClosing;
            _menu.Shown += Menu_Shown;

            _menu.Show();
        }

        private async void Menu_Shown(object? sender, EventArgs e)
        {
            _menu.Shown -= Menu_Shown;
            await RetryPendingResultsAsync(showSummary: true);
        }

        private async void OpenRecords()
        {
            await RetryPendingResultsAsync(showSummary: true);
            _records.RefreshHistory();
            ShowScreen(_records);
        }

        private void SaveMissionResult(MissionResult result)
        {
            MissionSyncAttempt attempt = _resultSyncCoordinator.SaveAndSynchronize(result);
            if (!attempt.LocalPendingSaved && !attempt.SqlConfirmed)
            {
                MessageBox.Show(
                    _mission,
                    $"No se pudo guardar el resultado en la cola local ni en SQL Server.\r\n\r\n{attempt.ErrorMessage}",
                    "NEXUS | Resultado no persistido",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private async Task RetryPendingResultsAsync(bool showSummary)
        {
            MissionSyncRetryReport report = await Task.Run(_resultSyncCoordinator.RetryPending);
            if (!showSummary || _isShuttingDown)
            {
                return;
            }

            if (report.ErrorMessage is not null)
            {
                MessageBox.Show(
                    _menu,
                    $"No se pudo revisar la cola local de resultados.\r\n\r\n{report.ErrorMessage}",
                    "NEXUS | Sincronización pendiente",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            if (report.PendingAtStart == 0)
            {
                return;
            }

            string message = report.StillPending == 0
                ? $"Se sincronizaron {report.Synchronized} resultado(s) pendiente(s) con SQL Server."
                : $"Se sincronizaron {report.Synchronized} resultado(s). Quedan {report.StillPending} pendiente(s), conservados en el almacenamiento local.\r\n\r\n{report.ErrorMessage}";
            MessageBox.Show(
                _menu,
                message,
                "NEXUS | Estado de resultados",
                MessageBoxButtons.OK,
                report.StillPending == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }

        private void ShowScreen(Form screenToShow)
        {
            if (_isShuttingDown)
            {
                return;
            }

            foreach (Form screen in new Form[] { _menu, _mission, _information, _records })
            {
                if (screen != screenToShow && screen.Visible)
                {
                    screen.Hide();
                }
            }

            if (!screenToShow.Visible)
            {
                screenToShow.Show();
            }

            screenToShow.Activate();
        }

        private void OnSecondaryFormClosing(object? sender, FormClosingEventArgs e)
        {
            if (_isShuttingDown)
            {
                return;
            }

            // The X button on a secondary screen behaves like its Back button.
            e.Cancel = true;
            ShowScreen(_menu);
        }

        private void OnMenuFormClosing(object? sender, FormClosingEventArgs e)
        {
            if (_isShuttingDown)
            {
                return;
            }

            if (_mission.HasUnpersistedFinalResult)
            {
                DialogResult recoveryChoice = MessageBox.Show(
                    _menu,
                    "Hay un resultado final que no se pudo guardar ni en el historial local ni en SQL Server. Solo permanece en memoria junto con el ID de expedición.\r\n\r\nSí: reintentar ahora. Si falla, NEXUS seguirá abierto.\r\nNo: cerrar NEXUS y aceptar que se perderá.\r\nCancelar: volver a NEXUS.",
                    "NEXUS | Resultado sin guardar",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button3);

                if (recoveryChoice == DialogResult.Cancel)
                {
                    e.Cancel = true;
                    return;
                }

                if (recoveryChoice == DialogResult.Yes && !_mission.RetryFinalResultPersistence())
                {
                    MessageBox.Show(
                        _menu,
                        "El resultado sigue únicamente en memoria. NEXUS permanecerá abierto para que puedas volver a intentar.",
                        "NEXUS | Reintento pendiente",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    e.Cancel = true;
                    return;
                }
            }

            DialogResult confirmation = MessageBox.Show(
                _menu,
                "¿Quieres cerrar NEXUS?\r\n\r\nEl progreso de una misión que aún no haya finalizado no se guarda.",
                "NEXUS | Confirmar salida",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);

            if (confirmation != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }

            _isShuttingDown = true;

            // Close hidden screens too, so no forms remain alive after the menu closes.
            _mission.Close();
            _information.Close();
            _records.Close();
        }
    }
}
