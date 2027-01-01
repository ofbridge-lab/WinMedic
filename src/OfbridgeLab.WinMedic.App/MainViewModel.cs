using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using OfbridgeLab.Olds.Wpf.Controls;
using OfbridgeLab.WinMedic.Engine;

namespace OfbridgeLab.WinMedic.App
{
    /// <summary>
    /// État de l'écran. Les opérations tournent sur un fil dédié (anti-veille propre au fil) ; les signaux du moteur
    /// repassent sur le fil de l'interface. Rien ici ne modifie les commandes ni la séquence.
    /// </summary>
    public sealed class MainViewModel : Observable
    {
        public const string PageGuided = "guidee", PageTools = "outils";
        public const string ViewReport = "rapport", ViewAbout = "apropos";
        /// <summary>Dépôt GitHub de WinMedic.</summary>
        public const string RepoUrl = "https://github.com/ofbridge-lab/WinMedic";

        readonly Dispatcher _ui;
        readonly WindowsTarget _win = WindowsTarget.Current();

        public MainViewModel(Dispatcher ui)
        {
            _ui = ui;
            Stages = new ObservableCollection<StageTile>();
            var icons = new[] { "icon.ClockCounterClockwise", "icon.HardDrive", "icon.Stack", "icon.FileText", "icon.Broom" };
            var cmds = new[] { "Point de restauration Windows (protection du système activée si besoin)", "CHKDSK " + _win.SystemDrive + " (lecture seule)",
                               "DISM /ScanHealth puis /RestoreHealth", "SFC /scannow", "DISM /StartComponentCleanup" };
            for (int i = 0; i < StepKeys.StageCount; i++) Stages.Add(new StageTile { Caption = StepKeys.StageCaptions[i], IconKey = icons[i], Commands = cmds[i] });

            var tools = Tools.All(_win).Select(t => new ToolItem { Definition = t }).ToList();
            ToolGroups = new List<ToolGroupVm>
            {
                new ToolGroupVm { Title = "Disque et stockage", IconKey = "icon.HardDrive", Tools = tools.Where(t => t.Definition.Group == ToolGroup.Disk).ToList() },
                new ToolGroupVm { Title = "Intégrité de Windows", IconKey = "icon.ShieldCheck", Tools = tools.Where(t => t.Definition.Group == ToolGroup.Integrity).ToList() },
                new ToolGroupVm { Title = "Maintenance WinSxS", IconKey = "icon.Stack", Tools = tools.Where(t => t.Definition.Group == ToolGroup.Store).ToList(),
                                  Note = "Le nettoyage avec /ResetBase est irréversible : une sauvegarde est recommandée." },
            };

            AboutRows = new List<InfoRow>
            {
                new InfoRow { Label = "Version", Value = App.Version },
                new InfoRow { Label = "Plateforme", Value = ".NET Framework 4.8 · WPF" },
                new InfoRow { Label = "Éditeur", Value = "Ofbridge Lab" },
                new InfoRow { Label = "Licence", Value = "GPL v3 ou licence commerciale" },
                new InfoRow { Label = "Composants tiers", Value = "Police Lexend (SIL OFL 1.1), icônes Phosphor (MIT)" },
            };
        }

        // ── En-tête ──────────────────────────────────────────────────────────────
        string _systemTitle = "Windows", _systemDetail = "";
        public string SystemTitle { get { return _systemTitle; } set { Set(ref _systemTitle, value); } }
        public string SystemDetail { get { return _systemDetail; } set { Set(ref _systemDetail, value); } }

        // ── Navigation ───────────────────────────────────────────────────────────
        string _page = PageGuided;
        public string Page
        {
            get { return _page; }
            set { if (value != null && Set(ref _page, value)) { Raise("IsGuided"); Raise("IsTools"); } }
        }
        public bool IsGuided { get { return _page == PageGuided; } }
        public bool IsTools { get { return _page == PageTools; } }

        // ── Source des fichiers (Windows Update ou ISO) ──────────────────────────
        bool? _online;
        bool _useIso, _isoOpen;
        string _isoPath = "";
        public bool UseIso { get { return _useIso; } set { if (Set(ref _useIso, value)) { if (value) IsoOpen = true; RaiseSource(); } } }
        public bool IsoOpen { get { return _isoOpen; } set { Set(ref _isoOpen, value); } }
        public string IsoPath { get { return _isoPath; } set { if (Set(ref _isoPath, value ?? "")) { Raise("HasIso"); RaiseSource(); } } }
        public bool HasIso { get { return !string.IsNullOrEmpty(_isoPath); } }
        public bool SourceReady { get { return _online.HasValue; } }

        void RaiseSource() { Raise("SourceText"); Raise("SourceSeverity"); Raise("SourceIconKey"); Raise("SourceTip"); Raise("CanStartSequence"); }

        public string SourceText
        {
            get
            {
                if (App.Preview) return "Aperçu : aucune vérification du poste";
                if (_useIso) return HasIso ? "Source : image ISO (" + Path.GetFileName(_isoPath) + ")" : "Source : image ISO à choisir";
                if (!_online.HasValue) return "Vérification de la connexion…";
                return _online.Value ? "Source : Windows Update (en ligne)" : "Hors ligne : réparation via une image ISO requise";
            }
        }
        /// <summary>La couleur est réservée aux anomalies : en ligne = neutre ; hors ligne ou ISO manquante = attention.</summary>
        public Severity SourceSeverity
        {
            get
            {
                if (App.Preview || !_online.HasValue) return Severity.Neutral;
                if (_useIso) return HasIso ? Severity.Neutral : Severity.Warning;
                return _online.Value ? Severity.Neutral : Severity.Warning;
            }
        }
        public string SourceIconKey { get { return _useIso ? "icon.Disc" : (_online == false ? null : "icon.WifiHigh"); } }
        public string SourceTip
        {
            get
            {
                return _useIso
                    ? "DISM répare le Windows démarré (/Online) ; l'ISO sert uniquement de source de fichiers. ScanHealth n'est pas lancé dans ce mode."
                    : "DISM utilise Windows Update comme source de fichiers : connexion Internet nécessaire.";
            }
        }

        // ── Opération en cours ───────────────────────────────────────────────────
        OperationTracker _op;
        CancellationTokenSource _cts;
        Thread _thread;
        string _mountedIso;
        int _logStart;
        bool _closing;
        /// <summary>Windows et build lus au démarrage, pour l'en-tête du rapport. Null : non lu.</summary>
        string _windowsText;
        bool _isRunning;
        public bool IsRunning
        {
            get { return _isRunning; }
            private set { if (Set(ref _isRunning, value)) { Raise("IsIdle"); Raise("CanStartSequence"); Raise("ShowLastAutoReport"); Raise("ShowLastToolReport"); Raise("AutoRunning"); Raise("ToolRunning"); } }
        }
        public bool IsIdle { get { return !_isRunning; } }
        public bool AutoRunning { get { return _isRunning && _op != null && _op.Kind == OperationKind.Sequence; } }
        public bool ToolRunning { get { return _isRunning && _op != null && _op.Kind == OperationKind.Tool; } }
        public bool CanStartSequence { get { return !_isRunning && (App.Preview || (SourceReady && (!_useIso || HasIso))); } }

        string _progressCaption = "";
        double _progressValue = double.NaN;
        bool _stopEnabled = true;
        public string ProgressCaption { get { return _progressCaption; } private set { Set(ref _progressCaption, value); } }
        public double ProgressValue { get { return _progressValue; } private set { Set(ref _progressValue, value); } }
        public bool StopEnabled { get { return _stopEnabled; } private set { Set(ref _stopEnabled, value); } }

        public ObservableCollection<StageTile> Stages { get; private set; }
        public List<ToolGroupVm> ToolGroups { get; private set; }

        // ── Journaux ─────────────────────────────────────────────────────────────
        public readonly LogBuffer AutoLog = new LogBuffer();
        public readonly LogBuffer ToolLog = new LogBuffer();
        bool _toolJournalOpen;
        public bool ToolJournalOpen { get { return _toolJournalOpen; } set { Set(ref _toolJournalOpen, value); } }

        // ── Rapports et fenêtre centrale ─────────────────────────────────────────
        ReportVm _lastAuto, _lastTool, _shown;
        public ReportVm LastAutoReport { get { return _lastAuto; } private set { if (Set(ref _lastAuto, value)) Raise("ShowLastAutoReport"); } }
        public ReportVm LastToolReport { get { return _lastTool; } private set { if (Set(ref _lastTool, value)) Raise("ShowLastToolReport"); } }
        public bool ShowLastAutoReport { get { return _lastAuto != null && !_isRunning; } }
        public bool ShowLastToolReport { get { return _lastTool != null && !_isRunning; } }
        public ReportVm ShownReport { get { return _shown; } private set { Set(ref _shown, value); } }

        string _view = "";
        public string View
        {
            get { return _view; }
            set { if (Set(ref _view, value ?? "")) { Raise("OverlayOpen"); Raise("ShowReport"); Raise("ShowAbout"); Raise("ShowProgress"); Raise("DialogCloseText"); Raise("DialogCloseTip"); } }
        }
        public bool OverlayOpen { get { return _view.Length > 0; } }
        public bool ShowReport { get { return _view == ViewReport && _shown != null; } }
        public bool ShowAbout { get { return _view == ViewAbout; } }
        /// <summary>Fenêtre de progression (0.1.1) : s'ouvre au lancement ; se masque sans arrêter l'opération.</summary>
        public bool ShowProgress { get { return _view == ViewProgress; } }
        public string DialogCloseText { get { return ShowProgress ? "Masquer" : "Fermer"; } }
        public string DialogCloseTip { get { return ShowProgress ? "Masquer la progression (Échap) : l'opération continue" : "Fermer (Échap)"; } }
        public List<InfoRow> AboutRows { get; private set; }

        public const string ViewProgress = "progression";
        string _progressTitle = "";
        public string ProgressTitle { get { return _progressTitle; } private set { Set(ref _progressTitle, value); } }
        public bool ProgressShowsStages { get { return _op != null && _op.Kind == OperationKind.Sequence; } }
        bool _progressJournalOpen;
        public bool ProgressJournalOpen { get { return _progressJournalOpen; } set { Set(ref _progressJournalOpen, value); } }
        /// <summary>Journal de l'opération en cours (affiché aussi dans la fenêtre de progression).</summary>
        public LogBuffer ActiveLog { get; private set; }
        public event Action OperationStarted;

        public void OpenReport(ReportVm r) { if (r == null) return; ShownReport = r; View = ViewReport; Raise("ShowReport"); }
        public void OpenProgress() { if (_isRunning) View = ViewProgress; }
        public void CloseOverlay() { View = ""; }

        // ── Démarrage ────────────────────────────────────────────────────────────
        public async Task LoadAsync()
        {
            if (App.Preview)
            {
                SystemTitle = "Aperçu de l'interface";
                SystemDetail = "Aucun relevé ni traitement du poste";
                _online = true; RaiseSource();
                AutoLog.Write("APERÇU — aucun diagnostic exécuté.");
                ToolLog.Write("APERÇU — les commandes de maintenance sont désactivées.");
                return;
            }
            var info = await Task.Run(() => SystemSummary.Read());
            SystemTitle = string.IsNullOrEmpty(info.Caption) ? "Informations système indisponibles" : info.Caption.Replace("Microsoft ", "");
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(info.Build)) parts.Add("Build " + info.Build);
            parts.Add("Windows sur " + _win.SystemDrive);
            if (info.Uptime.HasValue) parts.Add("Démarré depuis " + (int)info.Uptime.Value.TotalDays + " j " + info.Uptime.Value.Hours + " h " + info.Uptime.Value.Minutes + " min");
            SystemDetail = string.Join(" · ", parts);
            if (!string.IsNullOrEmpty(info.Caption)) _windowsText = info.Caption + (string.IsNullOrEmpty(info.Build) ? "" : " (build " + info.Build + ")");

            AutoLog.Write("======================================");
            AutoLog.Write("  WINMEDIC  " + App.Version);
            AutoLog.Write("  Assistant de réparation Windows");
            AutoLog.Write("======================================");
            AutoLog.Write("Vérification de la connexion Internet...");
            // Ping en arrière-plan : la fenêtre reste réactive même hors ligne.
            var online = await Task.Run(() => Connectivity.IsOnline());
            _online = online;
            if (online) AutoLog.Write("OK  Connexion Internet — mode en ligne actif.");
            else
            {
                AutoLog.Write("WARN  Pas de connexion — mode ISO requis.");
                UseIso = true;
            }
            RaiseSource();
        }

        // ── Lancement ────────────────────────────────────────────────────────────
        public void StartSequence()
        {
            if (_isRunning) return;
            var iso = _useIso && HasIso ? _isoPath : null;
            _op = new OperationTracker(OperationKind.Sequence, "Réparation automatique", iso: iso != null);
            _mountedIso = iso;
            LastAutoReport = null;
            AutoLog.Write("======================================");
            AutoLog.Write("  DÉMARRAGE DE LA SÉQUENCE AUTOMATIQUE");
            AutoLog.Write("======================================");
            var sink = new UiSink(this, AutoLog);
            Begin(AutoLog);
            Launch(() =>
            {
                var outcome = new RepairSequence(sink, _cts.Token).Run(iso);
                return (Action)(() =>
                {
                    _op.Declined = outcome.Declined;
                    _op.DeclinedAfter = outcome.DeclinedAfter;
                    _op.Completed = outcome.Completed;
                    _op.AbortedNoSystem = outcome.AbortedNoSystem;
                    if (outcome.StopRequested) _op.CancelAsked = true;
                });
            }, AutoLog);
        }

        public void StartTool(ToolDefinition tool)
        {
            if (_isRunning) return;
            _op = new OperationTracker(OperationKind.Tool, tool.Title, tool.Id, tool.Planned);
            LastToolReport = null;
            ToolLog.Write("--------------------------------------");
            ToolLog.Write("-- " + tool.Title);
            var sink = new UiSink(this, ToolLog);
            Begin(ToolLog);
            Launch(() => { tool.Run(sink, _cts.Token); return null; }, ToolLog);
        }

        void Begin(LogBuffer log)
        {
            _cts = new CancellationTokenSource();
            StopEnabled = true;
            foreach (var s in Stages) s.State = StepState.Pending;
            ActiveLog = log;
            ProgressTitle = _op.Title;
            Raise("ProgressShowsStages");
            IsRunning = true;
            Refresh();
            var h = OperationStarted; if (h != null) h();
            View = ViewProgress;   // la progression s'ouvre dans la fenêtre centrale (0.1.1)
        }

        /// <summary>Fil dédié : l'anti-veille (SetThreadExecutionState) est propre au fil qui l'active.</summary>
        void Launch(Func<Action> body, LogBuffer log)
        {
            var op = _op;
            int logStart = log.Length;
            _logStart = logStart;
            _thread = new Thread(() =>
            {
                bool ended = false; Action apply = null;
                try { apply = body(); ended = true; }
                catch (Exception ex) { _ui.BeginInvoke(new Action(() => log.Write("ERREUR : l'opération s'est interrompue de manière inattendue (" + ex.Message + ")."))); }
                _ui.BeginInvoke(new Action(() => { if (apply != null) apply(); Finish(op, ended, log, logStart); }));
            }) { IsBackground = true, Name = "WinMedic — opération" };
            _thread.Start();
        }

        void Finish(OperationTracker op, bool ended, LogBuffer log, int logStart)
        {
            if (op != _op) return;
            _mountedIso = null;
            var vm = CompleteAndSave(op, ended, log, logStart);
            if (op.Kind == OperationKind.Sequence) { ApplyStages(true); LastAutoReport = vm; }
            else LastToolReport = vm;
            IsRunning = false;
            ProgressCaption = "";
            ProgressValue = double.NaN;
            _cts.Dispose(); _cts = null;
            var h = OperationFinished; if (h != null) h(vm);
        }

        /// <summary>Construit le rapport et en garde une trace sur la clé et sur le poste (0.1.3). Un échec d'écriture est affiché, sans effet sur le résultat.</summary>
        ReportVm CompleteAndSave(OperationTracker op, bool ended, LogBuffer log, int logStart)
        {
            var report = op.Complete(ended, log.From(logStart), App.Version, Environment.MachineName, _windowsText);
            var trace = App.Preview ? null : ReportTrace.Save(App.AppDirectory, ReportTrace.PcDirectory, Environment.MachineName, DateTime.Now, report.Text);
            return new ReportVm(report, false, trace);
        }

        public event Action<ReportVm> OperationFinished;

        public void RequestStop()
        {
            if (!_isRunning || _cts == null) return;
            _op.CancelAsked = true;
            StopEnabled = false;
            (_op.Kind == OperationKind.Sequence ? AutoLog : ToolLog).Write("Arrêt demandé par l'utilisateur.");
            _cts.Cancel();
            Refresh();
        }

        /// <summary>Fermeture pendant une opération : arrêt réel des outils (correctif 1.3.0), attente courte, démontage de l'ISO.</summary>
        public void Shutdown()
        {
            _closing = true;
            var running = _isRunning && !App.Preview && _op != null;
            if (running) _op.CancelAsked = true;
            if (_cts != null) { try { _cts.Cancel(); } catch { } }
            if (_thread != null && _thread.IsAlive) _thread.Join(TimeSpan.FromSeconds(5));
            if (!string.IsNullOrEmpty(_mountedIso)) IsoSource.Dismount(_mountedIso);
            if (running)
            {
                // Trace du rapport avant de quitter : traite les derniers signaux du moteur (Finish compris), sans rouvrir la fenêtre de rapport.
                OperationFinished = null;
                _ui.Invoke(new Action(() => { }), DispatcherPriority.Background);
                if (_isRunning) CompleteAndSave(_op, false, ActiveLog, _logStart);
            }
        }

        void Refresh()
        {
            if (_op == null) return;
            ProgressCaption = _op.ProgressCaption;
            ProgressValue = _op.Percent.HasValue ? _op.Percent.Value : double.NaN;
            if (_op.Kind == OperationKind.Sequence) ApplyStages(false);
        }

        void ApplyStages(bool finished)
        {
            var states = _op.StageStates(finished);
            for (int i = 0; i < StepKeys.StageCount; i++) Stages[i].State = states[i];
        }

        // ── Aperçu : rapport fictif pour la recette visuelle ─────────────────────
        public ReportVm FixtureReport()
        {
            var t = new OperationTracker(OperationKind.Sequence, "Réparation automatique — EXEMPLE FICTIF (aperçu)");
            Action<string, string, StepRecord> step = (k, c, r) => { t.OnCommand(k, k, c); t.OnResult(k, r); };
            step(StepKeys.RestorePoint, RestorePoints.CommandLine("WinMedic - exemple"), new StepRecord(true, ExitCodes.RestoreCreatedAfterEnable, 0));
            step(StepKeys.Chkdsk, "chkdsk.exe C:", new StepRecord(true, 2));
            step(StepKeys.ScanHealth, "DISM.exe /Online /Cleanup-Image /ScanHealth", new StepRecord(true, 0));
            t.OnOutput(StepKeys.ScanHealth, "Le magasin de composants est réparable.");
            step(StepKeys.RestoreHealth, "DISM.exe /Online /Cleanup-Image /RestoreHealth", new StepRecord(true, 0));
            t.OnOutput(StepKeys.RestoreHealth, "L’opération de restauration a réussi.");
            step(StepKeys.Sfc, "sfc.exe /scannow", new StepRecord(false, ExitCodes.SfcUnrepaired, 0, SfcVerdict.Unrepaired));
            step(StepKeys.WinSxS, "DISM.exe /Online /Cleanup-Image /StartComponentCleanup", new StepRecord(false, ExitCodes.RebootRequired));
            t.Completed = true;
            var vm = new ReportVm(t.Complete(true, "Journal fictif : aucune commande exécutée.", App.Version), true);
            var states = t.StageStates(true);
            for (int i = 0; i < StepKeys.StageCount; i++) Stages[i].State = states[i];
            LastAutoReport = vm;
            return vm;
        }

        /// <summary>Aperçu : journal en direct déplié, avec assez de lignes fictives pour défiler.</summary>
        public void FixtureProgressLog()
        {
            for (int i = 1; i <= 40; i++) AutoLog.Write("EXEMPLE FICTIF - ligne " + i + " du journal");
            ProgressJournalOpen = true;
        }

        /// <summary>Aperçu : fenêtre de progression fictive (point créé, CHKDSK à 34 %). Aucune commande.</summary>
        public void FixtureProgress()
        {
            _op = new OperationTracker(OperationKind.Sequence, "Réparation automatique — EXEMPLE FICTIF (aperçu)");
            ActiveLog = AutoLog;
            ProgressTitle = _op.Title;
            Raise("ProgressShowsStages");
            _op.OnStage(0, "Étape 1/5 — Point de restauration");
            _op.OnCommand(StepKeys.RestorePoint, "Création du point de restauration", RestorePoints.CommandLine("WinMedic - exemple"));
            _op.OnResult(StepKeys.RestorePoint, new StepRecord(true, 0, 0));
            _op.OnStage(1, "Étape 2/5 — CHKDSK (diagnostic disque)");
            _op.OnCommand(StepKeys.Chkdsk, "Vérification du disque", "chkdsk.exe C:");
            _op.OnProgress("34 %", 34);
            IsRunning = true;
            Refresh();
            View = ViewProgress;
        }

        /// <summary>Signaux du moteur → fil de l'interface.</summary>
        sealed class UiSink : OperationSink
        {
            readonly MainViewModel _vm;
            readonly LogBuffer _log;
            readonly OperationTracker _op;
            public UiSink(MainViewModel vm, LogBuffer log) { _vm = vm; _log = log; _op = vm._op; }

            void Ui(Action a) { _vm._ui.BeginInvoke(new Action(() => { a(); if (_vm._op == _op) _vm.Refresh(); })); }

            public override void Log(string message, LogKind kind) { Ui(() => { _log.Write(message); _op.OnLog(message, kind); }); }
            public override void Stage(int index, string caption) { Ui(() => _op.OnStage(index, caption)); }
            public override void Command(string key, string caption, string commandLine) { Ui(() => _op.OnCommand(key, caption, commandLine)); }
            public override void Progress(string info, double? percent) { Ui(() => _op.OnProgress(info, percent)); }
            public override void Output(string key, string line) { Ui(() => _op.OnOutput(key, line)); }
            public override void Result(string key, StepRecord record) { Ui(() => _op.OnResult(key, record)); }

            /// <summary>Question au technicien : affichée sur le fil de l'interface, le fil de l'opération attend la réponse.</summary>
            public override bool AskContinue(string title, string message)
            {
                return (bool)_vm._ui.Invoke(new Func<bool>(() =>
                {
                    if (_vm._closing) return false;
                    var owner = Application.Current.MainWindow;
                    return MessageBox.Show(owner, message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
                }));
            }
        }
    }
}
