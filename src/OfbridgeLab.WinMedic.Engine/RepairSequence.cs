using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace OfbridgeLab.WinMedic.Engine
{
    /// <summary>Fin de la séquence telle que le moteur la constate.</summary>
    public sealed class SequenceOutcome
    {
        public readonly Dictionary<string, StepRecord> Results = new Dictionary<string, StepRecord>();
        /// <summary>Séquence arrêtée par le technicien (après l'échec du point de restauration ou une erreur CHKDSK).</summary>
        public bool Declined;
        /// <summary>Ce qui a précédé l'arrêt : « l'échec du point de restauration » ou « l'erreur CHKDSK ».</summary>
        public string DeclinedAfter;
        /// <summary>Arrêt demandé (bouton Arrêter ou fermeture).</summary>
        public bool StopRequested;
        /// <summary>La séquence est allée jusqu'au bout (étape 4 exécutée).</summary>
        public bool Completed;
        /// <summary>Abandon avant CHKDSK : dossier système introuvable.</summary>
        public bool AbortedNoSystem;
    }

    /// <summary>
    /// Réparation automatique : portage fidèle de la séquence 1.3.0 (étapes 0 à 4), précédée depuis la 0.1.1 d'un point de restauration. Commandes, arguments, ordre, conditions de passage
    /// et délais inchangés ; seuls les accents des messages du journal ont été rétablis.
    /// </summary>
    public sealed class RepairSequence
    {
        readonly OperationSink _sink;
        readonly CancellationToken _stop;
        readonly TimeSpan _timeout;
        readonly Encoding _oem;
        readonly SequenceOutcome _o = new SequenceOutcome();

        public RepairSequence(OperationSink sink, CancellationToken stop, TimeSpan? timeout = null)
        {
            _sink = sink; _stop = stop; _timeout = timeout ?? CommandRunner.DefaultTimeout;
            _oem = OutputParsing.OemEncoding();
        }

        void Log(string m, LogKind k = LogKind.Info) { _sink.Log(m, k); }
        bool Stopped { get { if (_stop.IsCancellationRequested) _o.StopRequested = true; return _o.StopRequested; } }

        void Record(string key, bool ok, int code, int? exitCode = null, SfcVerdict? sfc = null)
        {
            var r = new StepRecord(ok, code, exitCode, sfc);
            _o.Results[key] = r;
            _sink.Result(key, r);
        }

        CommandResult Run(string key, string caption, string exe, string args, Encoding enc, bool quiet)
        {
            return CommandRunner.Run(new CommandSpec { Key = key, Caption = caption, Exe = exe, Args = args, Encoding = enc, QuietProgress = quiet }, _sink, _stop, _timeout);
        }

        /// <param name="isoPath">ISO forcée (mode ISO) ; null ou vide : Windows Update (ScanHealth puis RestoreHealth).</param>
        public SequenceOutcome Run(string isoPath)
        {
            var win = WindowsTarget.Current();
            var sysDrive = win.SystemDrive;
            var chkEnc = OutputParsing.ChkdskEncoding(_oem, CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
            PowerState.KeepAwake();
            try
            {
                if (Stopped) return _o;
                Log(""); Log("[ ÉTAPE 0 ] Vérification " + win.System32, LogKind.Title);
                if (!Directory.Exists(win.System32))
                {
                    Log("ERREUR : " + win.System32 + " introuvable. Abandon.", LogKind.Error);
                    _o.AbortedNoSystem = true;
                    return _o;
                }
                Log("OK  " + win.System32 + " trouvé (Windows sur " + sysDrive + ").", LogKind.Ok);

                // ── Étape 1 : point de restauration (0.1.1) ──────────────────────
                if (Stopped) return _o;
                Log(""); Log("[ ÉTAPE 1 ] Point de restauration Windows", LogKind.Title);
                _sink.Stage(0, "Étape 1/5 — Point de restauration");
                if (!RunRestorePoint(sysDrive)) return _o;

                // ── Étape 2 : CHKDSK lecture seule ────────────────────────────────
                if (Stopped) return _o;
                Log(""); Log("[ ÉTAPE 2 ] CHKDSK — Diagnostic " + sysDrive + " (lecture seule)", LogKind.Title);
                _sink.Stage(1, "Étape 2/5 — CHKDSK (diagnostic disque)");
                var chk = Run(StepKeys.Chkdsk, "Vérification du disque", "chkdsk.exe", sysDrive, chkEnc, true);
                var chkX = chk.ExitCode;
                // Codes chkdsk : 0 = OK, 2 = nettoyage mineur, 3 = erreurs détectées (sans /f)
                Record(StepKeys.Chkdsk, chkX == 0 || chkX == 2, chkX);
                if (chkX == 0) Log("OK  CHKDSK terminé, aucune erreur.", LogKind.Ok);
                else if (chkX == 2) Log("OK  CHKDSK terminé (nettoyage mineur possible, pas d'erreur de fichiers).", LogKind.Ok);
                else if (chkX == ExitCodes.Cancelled) Log("CHKDSK interrompu.", LogKind.Warn);
                else
                {
                    string why;
                    if (chkX == 3) why = "Des erreurs du système de fichiers ont été détectées.\nConseil : planifier CHKDSK /f /r (page Outils) et redémarrer AVANT de réparer Windows.";
                    else if (chkX == ExitCodes.Timeout) why = "CHKDSK a dépassé le délai maximum (timeout).";
                    else why = "CHKDSK n'a pas pu vérifier le disque (code " + chkX + ").";
                    Log("ERREUR CHKDSK code " + chkX + ".", LogKind.Error);
                    foreach (var l in why.Split('\n')) Log(l, LogKind.Warn);

                    // Le technicien décide : continuer (DISM/SFC) ou arrêter pour traiter le disque.
                    _sink.Stage(1, "En attente de la décision du technicien (erreur CHKDSK)");
                    var msg = "CHKDSK a signalé un problème sur " + sysDrive + " (code " + chkX + ").\n\n" + why + "\n\n" +
                              "OUI : continuer quand même (DISM, SFC, WinSxS)\n" +
                              "NON : arrêter la séquence et consulter le journal";
                    bool cont = !Stopped && _sink.AskContinue("CHKDSK — erreur détectée", msg);
                    if (!cont)
                    {
                        if (!Stopped) { _o.Declined = true; _o.DeclinedAfter = "l'erreur CHKDSK"; }
                        Log("Séquence arrêtée par le technicien après l'erreur CHKDSK.", LogKind.Warn);
                        return _o;
                    }
                    Log("Le technicien a choisi de continuer malgré l'erreur CHKDSK.", LogKind.Warn);
                    _sink.Stage(1, "Étape 2/5 — CHKDSK terminé avec erreur, poursuite");
                }

                // ── Étape 3 : DISM ────────────────────────────────────────────────
                if (Stopped) return _o;
                Log(""); Log("[ ÉTAPE 3 ] DISM — ScanHealth", LogKind.Title);
                _sink.Stage(2, "Étape 3/5 — DISM (image système)");
                Log("Cette étape peut prendre plusieurs minutes...", LogKind.Warn);

                if (!string.IsNullOrWhiteSpace(isoPath)) RunIso(isoPath);
                else
                {
                    var scan = Run(StepKeys.ScanHealth, "Vérification des composants", "DISM.exe", "/Online /Cleanup-Image /ScanHealth", _oem, true);
                    var scanX = scan.ExitCode;
                    Record(StepKeys.ScanHealth, scanX == 0, scanX);
                    if (scanX == 0)
                    {
                        Log("OK  ScanHealth terminé.", LogKind.Ok);
                        if (!Stopped)
                        {
                            Log(""); Log("[ ÉTAPE 3.1 ] DISM — RestoreHealth", LogKind.Title);
                            var rest = Run(StepKeys.RestoreHealth, "Réparation des composants", "DISM.exe", "/Online /Cleanup-Image /RestoreHealth", _oem, true);
                            var restX = rest.ExitCode;
                            Record(StepKeys.RestoreHealth, restX == 0, restX);
                            if (restX == 0) Log("OK  RestoreHealth terminé.", LogKind.Ok);
                            else if (ExitCodes.IsReboot(restX)) Log("WARN  RestoreHealth : redémarrage requis.", LogKind.Warn);
                            else Log("ERREUR RestoreHealth code " + restX + ".", LogKind.Error);
                        }
                    }
                    else
                    {
                        Log("ERREUR ScanHealth code " + scanX + ".", LogKind.Error);
                        // 1.3.0 : RestoreHealth n'est pas lancé ; le code reporté est celui de ScanHealth.
                        Record(StepKeys.RestoreHealth, false, scanX);
                    }
                }

                // ── Étape 4 : SFC ─────────────────────────────────────────────────
                if (Stopped) return _o;
                Log(""); Log("[ ÉTAPE 4 ] SFC — Vérification des fichiers système", LogKind.Title);
                _sink.Stage(3, "Étape 4/5 — SFC (fichiers système)");
                var sfc = Run(StepKeys.Sfc, "Vérification des fichiers système", "sfc.exe", "/scannow", Encoding.Unicode, true);
                RecordSfc(sfc, win);

                // ── Étape 5 : nettoyage WinSxS ────────────────────────────────────
                if (Stopped) return _o;
                Log(""); Log("[ ÉTAPE 5 ] DISM — Nettoyage WinSxS", LogKind.Title);
                _sink.Stage(4, "Étape 5/5 — Nettoyage WinSxS");
                Log("Opération longue — veuillez patienter...", LogKind.Warn);
                var wx = Run(StepKeys.WinSxS, "Nettoyage des composants", "DISM.exe", "/Online /Cleanup-Image /StartComponentCleanup", _oem, true);
                var wxX = wx.ExitCode;
                Record(StepKeys.WinSxS, wxX == 0 || ExitCodes.IsReboot(wxX), wxX);
                if (wxX == 0) Log("OK  WinSxS terminé.", LogKind.Ok);
                else if (ExitCodes.IsReboot(wxX)) Log("WARN  WinSxS : redémarrage requis avant nettoyage.", LogKind.Warn);
                else Log("ERREUR WinSxS code " + wxX + ".", LogKind.Error);

                _o.Completed = true;
                Log(""); Log("======================================", LogKind.Title);
                Log("  SÉQUENCE TERMINÉE", LogKind.Title);
                Log("  Redémarrage recommandé.", LogKind.Title);
                Log("======================================", LogKind.Title);
                return _o;
            }
            finally
            {
                PowerState.AllowSleep();
                if (_stop.IsCancellationRequested) _o.StopRequested = true;
            }
        }

        /// <summary>
        /// Point de restauration (0.1.1) : active la protection du système si elle est coupée, puis crée un point.
        /// La création est vérifiée par le numéro de séquence (Windows refuse silencieusement un 2e point en moins de 24 h).
        /// Échec : le technicien choisit de continuer ou d'arrêter. Faux = séquence arrêtée.
        /// </summary>
        bool RunRestorePoint(string sysDrive)
        {
            var desc = RestorePoints.Description;
            _sink.Command(StepKeys.RestorePoint, "Création du point de restauration", RestorePoints.CommandLine(desc));
            string failure = null;
            bool enabledNow = false;
            try
            {
                var before = RestorePoints.ReadStatus(sysDrive);
                if (before.PolicyDisabled) failure = "la protection du système est désactivée par une stratégie de l'organisation.";
                else
                {
                    if (!before.Enabled)
                    {
                        Log("Protection du système désactivée sur " + sysDrive + " : activation.", LogKind.Warn);
                        RestorePoints.Enable(sysDrive);
                        enabledNow = true;
                        Log("OK  Protection du système activée sur " + sysDrive + ".", LogKind.Ok);
                    }
                    if (Stopped) return false;
                    Log("Création du point « " + desc + " »...", LogKind.Info);
                    var err = RestorePoints.Create(desc);
                    var after = RestorePoints.ReadStatus(sysDrive);
                    if (after.LastSequence > before.LastSequence)
                    {
                        Record(StepKeys.RestorePoint, true, enabledNow ? ExitCodes.RestoreCreatedAfterEnable : 0, 0);
                        Log("OK  Point de restauration créé.", LogKind.Ok);
                        return true;
                    }
                    if (err != null) failure = err;
                    else if (after.LastCreated.HasValue && DateTime.Now - after.LastCreated.Value < TimeSpan.FromHours(24))
                    {
                        Record(StepKeys.RestorePoint, true, ExitCodes.RestoreRecentExists, 0);
                        Log("WARN  Aucun nouveau point : Windows en refuse un second en moins de 24 h. Dernier point : " +
                            after.LastCreated.Value.ToString("dd/MM/yyyy HH:mm", CultureInfo.GetCultureInfo("fr-FR")) + ".", LogKind.Warn);
                        return true;
                    }
                    else failure = "Windows n'a pas créé de point (aucun message d'erreur).";
                }
            }
            catch (Exception ex) { failure = ex.Message; }

            Record(StepKeys.RestorePoint, false, ExitCodes.RestoreFailed);
            Log("ERREUR point de restauration : " + failure, LogKind.Error);
            _sink.Stage(0, "En attente de la décision du technicien (point de restauration)");
            var msg = "Le point de restauration n'a pas pu être créé.\n\n" + failure + "\n\n" +
                      "OUI : continuer sans point de restauration (CHKDSK, DISM, SFC, WinSxS)\n" +
                      "NON : arrêter la séquence et consulter le journal";
            bool cont = !Stopped && _sink.AskContinue("Point de restauration — échec", msg);
            if (!cont)
            {
                if (!Stopped) { _o.Declined = true; _o.DeclinedAfter = "l'échec du point de restauration"; }
                Log("Séquence arrêtée par le technicien après l'échec du point de restauration.", LogKind.Warn);
                return false;
            }
            Log("Le technicien a choisi de continuer sans point de restauration.", LogKind.Warn);
            return true;
        }

        /// <summary>SFC : code de sortie non nul = échec ; code 0 = verdict lu dans le message final (1.3.0).</summary>
        void RecordSfc(CommandResult sfc, WindowsTarget win)
        {
            var x = sfc.ExitCode;
            var cbs = win.CbsLog;
            if (x != 0)
            {
                Record(StepKeys.Sfc, false, x);
                if (x == ExitCodes.Cancelled) Log("SFC interrompu.", LogKind.Warn);
                else Log("ERREUR SFC code " + x + ".", LogKind.Error);
                return;
            }
            var v = OutputParsing.ReadSfcVerdict(sfc.Output);
            switch (v)
            {
                case SfcVerdict.Clean:
                    Record(StepKeys.Sfc, true, 0, 0, v);
                    Log("OK  SFC terminé : aucune violation d'intégrité.", LogKind.Ok);
                    break;
                case SfcVerdict.Repaired:
                    Record(StepKeys.Sfc, true, ExitCodes.SfcRepaired, 0, v);
                    Log("OK  SFC a réparé des fichiers corrompus. Redémarrage recommandé.", LogKind.Ok);
                    break;
                case SfcVerdict.Unrepaired:
                    Record(StepKeys.Sfc, false, ExitCodes.SfcUnrepaired, 0, v);
                    Log("ERREUR SFC : des fichiers corrompus n'ont PAS pu être réparés.", LogKind.Error);
                    Log("Conseil : redémarrer puis relancer SFC ; détails ([SR]) : " + cbs, LogKind.Warn);
                    break;
                case SfcVerdict.Pending:
                    Record(StepKeys.Sfc, false, ExitCodes.SfcNotRun, 0, v);
                    Log("ERREUR SFC : une réparation est en attente. Redémarrer puis relancer.", LogKind.Error);
                    break;
                case SfcVerdict.Failed:
                    Record(StepKeys.Sfc, false, ExitCodes.SfcNotRun, 0, v);
                    Log("ERREUR SFC : l'opération demandée n'a pas pu être effectuée.", LogKind.Error);
                    Log("Conseil : vérifier DISM RestoreHealth puis relancer ; détails : " + cbs, LogKind.Warn);
                    break;
                default:
                    Record(StepKeys.Sfc, true, 0, 0, v);
                    Log("WARN  SFC terminé (code 0) mais résultat non reconnu : lire le message ci-dessus ou " + cbs, LogKind.Warn);
                    break;
            }
        }

        /// <summary>Mode ISO (1.3.0) : install.wim ou install.esd, index de la même édition que le Windows installé, avertissement de build.</summary>
        void RunIso(string isoPath)
        {
            Log("Mode ISO forcé.", LogKind.Warn);
            bool mounted = false;
            try
            {
                if (!File.Exists(isoPath))
                {
                    Log("ERREUR : fichier ISO introuvable : " + isoPath, LogKind.Error);
                    Record(StepKeys.RestoreHealth, false, -1);
                    return;
                }
                var letter = IsoSource.Mount(isoPath);
                mounted = true;

                // Source : install.wim (ISO Microsoft classique) ou install.esd (Media Creation Tool)
                string srcPath = null, srcType = null, srcFile = null;
                foreach (var cand in new[] { Tuple.Create("install.wim", "wim"), Tuple.Create("install.esd", "esd") })
                {
                    var p = letter + @":\sources\" + cand.Item1;
                    if (File.Exists(p)) { srcPath = p; srcType = cand.Item2; srcFile = cand.Item1; break; }
                }
                if (srcPath == null)
                {
                    Log("ERREUR : ni install.wim ni install.esd dans l'ISO (" + letter + @":\sources).", LogKind.Error);
                    Record(StepKeys.RestoreHealth, false, -1);
                    return;
                }
                Log("Source trouvée : " + srcFile, LogKind.Ok);

                string locEdition; int locBuild;
                WindowsTarget.ReadEdition(out locEdition, out locBuild);
                Log("Windows installé : édition " + locEdition + ", build " + locBuild + ".", LogKind.Info);

                // Choix de l'index : même édition que le Windows installé (Home = Core, Pro = Professional...)
                int idx = 1; ImageInfo chosen = null; var editions = new List<string>();
                try
                {
                    foreach (var im in IsoSource.ReadImages(srcPath))
                    {
                        editions.Add(im.Index + "=" + im.EditionId);
                        if (chosen == null && im.EditionId == locEdition) chosen = im;
                    }
                }
                catch (Exception ex) { Log("WARN  Lecture des éditions de l'ISO impossible : " + ex.Message, LogKind.Warn); }

                if (chosen != null)
                {
                    idx = chosen.Index;
                    Log("OK  Index " + idx + " : " + chosen.Name + " (" + chosen.EditionId + ").", LogKind.Ok);
                    if (chosen.Build > 0 && locBuild > 0 && chosen.Build != locBuild)
                    {
                        Log("WARN  Build de l'ISO (" + chosen.Build + ") différent du Windows installé (" + locBuild + ").", LogKind.Warn);
                        Log("      DISM peut refuser la source : utiliser un ISO de la même version de Windows.", LogKind.Warn);
                    }
                }
                else
                {
                    Log("WARN  Édition '" + locEdition + "' absente de l'ISO (éditions : " + string.Join(", ", editions) + ").", LogKind.Warn);
                    Log("      Index 1 utilisé par défaut : réparation possiblement incomplète ou refusée.", LogKind.Warn);
                }

                Log("Répare le Windows DÉMARRÉ (/Online) ; l'ISO sert uniquement de source de fichiers.", LogKind.Info);
                var r = Run(StepKeys.RestoreHealth, "Réparation des composants (source ISO)", "DISM.exe",
                    "/Online /Cleanup-Image /RestoreHealth /Source:" + srcType + ":\"" + srcPath + "\":" + idx + " /LimitAccess", _oem, true);
                var x = r.ExitCode;
                Record(StepKeys.RestoreHealth, x == 0, x);
                if (x == 0) Log("OK  DISM via ISO réussi.", LogKind.Ok);
                else if (ExitCodes.IsReboot(x)) Log("WARN  DISM ISO : redémarrage requis.", LogKind.Warn);
                else Log("ERREUR DISM ISO code " + x + ".", LogKind.Error);
            }
            catch (Exception ex)
            {
                Log("ERREUR montage/DISM ISO : " + ex.Message, LogKind.Error);
                Record(StepKeys.RestoreHealth, false, -1);
            }
            finally
            {
                if (mounted) IsoSource.Dismount(isoPath);
            }
        }
    }
}
