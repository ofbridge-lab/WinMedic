using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;

namespace OfbridgeLab.WinMedic.Engine
{
    public enum ToolGroup { Disk, Integrity, Store }

    /// <summary>
    /// Outil individuel (page « Outils avancés ») : commandes et messages du journal repris de la 1.3.0,
    /// libellés, sous-titres et explications repris de l'OLDS 0.3.5.
    /// </summary>
    public sealed class ToolDefinition
    {
        public string Id;
        public ToolGroup Group;
        /// <summary>Libellé du bouton.</summary>
        public string Label;
        /// <summary>Sous-titre technique (commande).</summary>
        public string Subtitle;
        /// <summary>Nom de l'icône Phosphor (clé « icon.&lt;nom&gt; »).</summary>
        public string Icon;
        /// <summary>Titre de l'opération (journal, rapport).</summary>
        public string Title;
        /// <summary>Explication détaillée : 1re ligne = titre de la bulle.</summary>
        public string Detail;
        /// <summary>Action qui modifie le système : confirmation obligatoire (titre, message). Null : pas de confirmation.</summary>
        public string ConfirmTitle;
        public string ConfirmMessage;
        /// <summary>Planification (CHKDSK /f /r) : un code 0 signifie « planifié », pas « réparé ».</summary>
        public bool Planned;
        /// <summary>Le bouton est présenté comme une action dangereuse (irréversible).</summary>
        public bool Danger;

        internal Func<OperationSink, CancellationToken, TimeSpan, StepRecord> Body;

        /// <summary>Lance l'outil sur le fil appelant (anti-veille compris). Renvoie le résultat enregistré.</summary>
        public StepRecord Run(OperationSink sink, CancellationToken stop, TimeSpan? timeout = null)
        {
            PowerState.KeepAwake();
            try
            {
                var r = Body(sink, stop, timeout ?? CommandRunner.DefaultTimeout);
                sink.Result(Id, r);
                return r;
            }
            catch (Exception ex)
            {
                sink.Log("ERREUR : " + ex.Message, LogKind.Error);
                throw;
            }
            finally { PowerState.AllowSleep(); }
        }
    }

    public static class Tools
    {
        public const string ChkScan = "chkdsk-scan", ChkRepair = "chkdsk-repair", DismScan = "dism-scan", DismRestore = "dism-restore",
                            Sfc = "sfc", StoreAnalyze = "store-analyze", StoreCleanup = "store-cleanup";

        static CommandResult Exec(string key, string caption, string exe, string args, Encoding enc, OperationSink sink, CancellationToken stop, TimeSpan timeout, string[] stdin = null)
        {
            return CommandRunner.Run(new CommandSpec { Key = key, Caption = caption, Exe = exe, Args = args, Encoding = enc, QuietProgress = true, StdinLines = stdin }, sink, stop, timeout);
        }

        static Encoding Chk { get { return OutputParsing.ChkdskEncoding(OutputParsing.OemEncoding(), CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture); } }

        public static IReadOnlyList<ToolDefinition> All(WindowsTarget win)
        {
            var drive = win.SystemDrive;
            var oem = OutputParsing.OemEncoding();
            return new List<ToolDefinition>
            {
                new ToolDefinition
                {
                    Id = ChkScan, Group = ToolGroup.Disk, Icon = "MagnifyingGlass",
                    Label = "Vérifier le disque", Subtitle = "CHKDSK · lecture seule",
                    Title = "CHKDSK — Diagnostic " + drive + " (lecture seule)",
                    Detail = "CHKDSK — Diagnostic du disque (lecture seule)\nVérifie l'intégrité du système de fichiers de " + drive + ".\nAucune réparation n'est effectuée.",
                    Body = (sink, stop, to) =>
                    {
                        var x = Exec(ChkScan, "Vérification du disque", "chkdsk.exe", drive, Chk, sink, stop, to).ExitCode;
                        if (x == 0) sink.Log("OK  CHKDSK terminé, aucune erreur.", LogKind.Ok);
                        else if (x == 2) sink.Log("OK  CHKDSK terminé (nettoyage mineur possible, pas d'erreur de fichiers).", LogKind.Ok);
                        else if (x == 3)
                        {
                            sink.Log("ERREUR CHKDSK code 3 : erreurs du système de fichiers détectées.", LogKind.Error);
                            sink.Log("Conseil : lancer « Réparer le disque » puis redémarrer.", LogKind.Warn);
                        }
                        else if (x == ExitCodes.Cancelled) sink.Log("CHKDSK interrompu par l'utilisateur.", LogKind.Warn);
                        else sink.Log("ERREUR CHKDSK code " + x + ".", LogKind.Error);
                        return new StepRecord(x == 0 || x == 2, x);
                    },
                },
                new ToolDefinition
                {
                    Id = ChkRepair, Group = ToolGroup.Disk, Icon = "Wrench", Planned = true,
                    Label = "Réparer le disque", Subtitle = "CHKDSK /f /r · redémarrage",
                    Title = "CHKDSK — Planification de la réparation " + drive,
                    Detail = "CHKDSK /f /r — Réparation du disque\nRecherche les secteurs défectueux et corrige les erreurs du système de fichiers.\nLe disque système étant en service, la réparation est planifiée au prochain démarrage.\nAnalyse longue : prévoir le temps du redémarrage.",
                    ConfirmTitle = "Confirmation — Réparation du disque",
                    ConfirmMessage = "La réparation du disque (CHKDSK /f /r) nécessite un redémarrage.\n\nPlanifier la réparation de " + drive + " au prochain démarrage ?",
                    Body = (sink, stop, to) =>
                    {
                        // Le lecteur système ne peut pas être verrouillé : chkdsk demande « planifier au prochain démarrage ? (O/N) »
                        // et ATTEND une saisie. Réponse envoyée sur l'entrée standard (« O » = Oui FR, « Y » = Yes EN).
                        var x = Exec(ChkRepair, "Planification de la réparation du disque", "chkdsk.exe", drive + " /f /r", Chk, sink, stop, to, new[] { "O", "Y" }).ExitCode;
                        if (x == 0) sink.Log("OK  CHKDSK planifié — redémarrez pour lancer la réparation.", LogKind.Ok);
                        else if (x == ExitCodes.Cancelled) sink.Log("CHKDSK interrompu par l'utilisateur.", LogKind.Warn);
                        else sink.Log("CHKDSK terminé (code " + x + ") — un redémarrage peut être requis.", LogKind.Warn);
                        return new StepRecord(x == 0, x);
                    },
                },
                new ToolDefinition
                {
                    Id = DismScan, Group = ToolGroup.Integrity, Icon = "MagnifyingGlass",
                    Label = "Vérifier les composants", Subtitle = "DISM /ScanHealth",
                    Title = "DISM — ScanHealth",
                    Detail = "DISM /ScanHealth — Analyse de l'image système\nDétecte les corruptions du magasin de composants de Windows.\nDiagnostic uniquement : aucune correction n'est effectuée.",
                    Body = (sink, stop, to) =>
                    {
                        var x = Exec(DismScan, "Vérification des composants", "DISM.exe", "/Online /Cleanup-Image /ScanHealth", oem, sink, stop, to).ExitCode;
                        if (x == 0) sink.Log("OK  ScanHealth terminé.", LogKind.Ok);
                        else sink.Log("ERREUR ScanHealth code " + x + ".", LogKind.Error);
                        return new StepRecord(x == 0, x);
                    },
                },
                new ToolDefinition
                {
                    Id = DismRestore, Group = ToolGroup.Integrity, Icon = "Wrench",
                    Label = "Réparer les composants", Subtitle = "DISM /RestoreHealth",
                    Title = "DISM — RestoreHealth",
                    Detail = "DISM /RestoreHealth — Réparation de l'image système\nRépare le magasin de composants de Windows.\nSource : Windows Update (connexion Internet nécessaire).",
                    ConfirmTitle = "Confirmation — Réparation des composants",
                    ConfirmMessage = "DISM /RestoreHealth va réparer le magasin de composants de Windows à partir de Windows Update.\n\nContinuer ?",
                    Body = (sink, stop, to) =>
                    {
                        var x = Exec(DismRestore, "Réparation des composants", "DISM.exe", "/Online /Cleanup-Image /RestoreHealth", oem, sink, stop, to).ExitCode;
                        if (x == 0) sink.Log("OK  RestoreHealth terminé.", LogKind.Ok);
                        else if (ExitCodes.IsReboot(x)) sink.Log("WARN  Redémarrage requis.", LogKind.Warn);
                        else sink.Log("ERREUR RestoreHealth code " + x + ".", LogKind.Error);
                        return new StepRecord(x == 0, x);
                    },
                },
                new ToolDefinition
                {
                    Id = Sfc, Group = ToolGroup.Integrity, Icon = "Wrench",
                    Label = "Réparer les fichiers système", Subtitle = "SFC /scannow",
                    Title = "SFC — Vérification des fichiers système",
                    Detail = "SFC /scannow — Vérification des fichiers système\nVérifie les fichiers système protégés de Windows et remplace ceux qui sont endommagés.\nÀ exécuter après une réparation DISM.",
                    ConfirmTitle = "Confirmation — Réparation des fichiers système",
                    ConfirmMessage = "SFC /scannow va vérifier les fichiers système de Windows et remplacer ceux qui sont endommagés.\n\nContinuer ?",
                    Body = (sink, stop, to) =>
                    {
                        var res = Exec(Sfc, "Vérification des fichiers système", "sfc.exe", "/scannow", Encoding.Unicode, sink, stop, to);
                        var x = res.ExitCode;
                        var cbs = win.CbsLog;
                        if (x == ExitCodes.Cancelled) { sink.Log("SFC interrompu par l'utilisateur.", LogKind.Warn); return new StepRecord(false, x); }
                        if (x != 0) { sink.Log("ERREUR SFC code " + x + ".", LogKind.Error); return new StepRecord(false, x); }
                        var v = OutputParsing.ReadSfcVerdict(res.Output);
                        switch (v)
                        {
                            case SfcVerdict.Clean: sink.Log("OK  SFC terminé : aucune violation d'intégrité.", LogKind.Ok); return new StepRecord(true, 0, 0, v);
                            case SfcVerdict.Repaired: sink.Log("OK  SFC a réparé des fichiers corrompus. Redémarrage recommandé.", LogKind.Ok); return new StepRecord(true, ExitCodes.SfcRepaired, 0, v);
                            case SfcVerdict.Unrepaired:
                                sink.Log("ERREUR SFC : des fichiers corrompus n'ont PAS pu être réparés.", LogKind.Error);
                                sink.Log("Conseil : DISM RestoreHealth, redémarrer, relancer SFC ; détails ([SR]) : " + cbs, LogKind.Warn);
                                return new StepRecord(false, ExitCodes.SfcUnrepaired, 0, v);
                            case SfcVerdict.Pending:
                                sink.Log("ERREUR SFC : une réparation est en attente. Redémarrer puis relancer.", LogKind.Error);
                                return new StepRecord(false, ExitCodes.SfcNotRun, 0, v);
                            case SfcVerdict.Failed:
                                sink.Log("ERREUR SFC : l'opération demandée n'a pas pu être effectuée.", LogKind.Error);
                                sink.Log("Conseil : vérifier DISM RestoreHealth puis relancer ; détails : " + cbs, LogKind.Warn);
                                return new StepRecord(false, ExitCodes.SfcNotRun, 0, v);
                            default:
                                sink.Log("WARN  SFC terminé (code 0) mais résultat non reconnu : lire le message ci-dessus ou " + cbs, LogKind.Warn);
                                return new StepRecord(true, 0, 0, v);
                        }
                    },
                },
                new ToolDefinition
                {
                    Id = StoreAnalyze, Group = ToolGroup.Store, Icon = "MagnifyingGlass",
                    Label = "Analyser le stockage", Subtitle = "DISM /AnalyzeComponentStore",
                    Title = "DISM — Analyse WinSxS",
                    Detail = "DISM /AnalyzeComponentStore — Analyse de WinSxS\nEstime l'espace disque récupérable dans le magasin de composants.\nAucune suppression : analyse uniquement.",
                    Body = (sink, stop, to) =>
                    {
                        var x = Exec(StoreAnalyze, "Analyse du magasin de composants", "DISM.exe", "/Online /Cleanup-Image /AnalyzeComponentStore", oem, sink, stop, to).ExitCode;
                        if (x == 0) sink.Log("OK  Analyse WinSxS terminée.", LogKind.Ok);
                        else sink.Log("ERREUR Analyse WinSxS code " + x + ".", LogKind.Error);
                        return new StepRecord(x == 0, x);
                    },
                },
                new ToolDefinition
                {
                    Id = StoreCleanup, Group = ToolGroup.Store, Icon = "Broom", Danger = true,
                    Label = "Nettoyer les composants", Subtitle = "DISM /ResetBase",
                    Title = "DISM — Nettoyage WinSxS (/StartComponentCleanup /ResetBase)",
                    Detail = "DISM /StartComponentCleanup /ResetBase — Nettoyage de WinSxS\nSupprime les anciennes versions des composants mis à jour.\nLibère de l'espace disque. Action irréversible : les mises à jour installées ne pourront plus être désinstallées.\nSauvegarde recommandée avant utilisation.",
                    ConfirmTitle = "Confirmation — Nettoyage WinSxS",
                    ConfirmMessage = "Le nettoyage WinSxS (/ResetBase) supprime les anciennes versions des composants.\nAction irréversible : les mises à jour installées ne pourront plus être désinstallées.\n\nContinuer ?",
                    Body = (sink, stop, to) =>
                    {
                        var x = Exec(StoreCleanup, "Nettoyage des composants", "DISM.exe", "/Online /Cleanup-Image /StartComponentCleanup /ResetBase", oem, sink, stop, to).ExitCode;
                        if (x == 0) sink.Log("OK  Nettoyage WinSxS terminé.", LogKind.Ok);
                        else if (ExitCodes.IsReboot(x)) sink.Log("WARN  Redémarrage requis avant nettoyage.", LogKind.Warn);
                        else sink.Log("ERREUR Nettoyage code " + x + ".", LogKind.Error);
                        return new StepRecord(x == 0, x);
                    },
                },
            };
        }
    }
}
