using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace OfbridgeLab.WinMedic.Engine
{
    /// <summary>États affichés (OLDS 0.3.5). Toujours icône + mot à l'écran.</summary>
    public enum StepState { Pending, Running, Success, Warning, Error, Cancelled, Skipped, Unknown }

    public sealed class Finding
    {
        public StepState State;
        public string Detail;
    }

    /// <summary>
    /// Interprétation des résultats (portage de Get-WmCodeState / Get-WmDiagnosticFinding / Get-WmAggregate, OLDS 0.3.5),
    /// adaptée aux enregistrements du moteur 1.3.0. Distingue la réussite de la commande de la santé de Windows :
    /// un message non reconnu reste « Non confirmé ». Fonctions pures.
    /// </summary>
    public static class Diagnosis
    {
        public static string Label(StepState s)
        {
            switch (s)
            {
                case StepState.Success: return "Réussi";
                case StepState.Error: return "Échec";
                case StepState.Warning: return "Attention";
                case StepState.Cancelled: return "Annulé";
                case StepState.Running: return "En cours";
                case StepState.Skipped: return "Non exécuté";
                case StepState.Unknown: return "Non confirmé";
                default: return "En attente";
            }
        }

        public static StepState CodeState(StepRecord r, bool planned = false)
        {
            if (r == null) return StepState.Unknown;
            if (r.Code == ExitCodes.Cancelled) return StepState.Cancelled;
            if (ExitCodes.IsReboot(r.Code)) return StepState.Warning;
            if (r.Code == 0 && r.Ok) return planned ? StepState.Warning : StepState.Success;
            return StepState.Error;
        }

        static bool IsChkdsk(string cmd) { return cmd != null && Regex.IsMatch(cmd.Trim(), @"^chkdsk(?:\.exe)?\s", RegexOptions.IgnoreCase); }
        static bool Has(string cmd, string sw) { return cmd != null && Regex.IsMatch(cmd, "/" + sw + @"(?:\s|$)", RegexOptions.IgnoreCase); }
        static bool IsSfc(string cmd) { return cmd != null && Regex.IsMatch(cmd.Trim(), @"^sfc(?:\.exe)?\s", RegexOptions.IgnoreCase); }

        /// <summary>Diagnostic d'une commande terminée. Null : pas d'interprétation au-delà du code (états génériques).</summary>
        public static Finding Interpret(string commandLine, StepRecord r, Evidence evidence, bool planned = false)
        {
            if (r == null || planned) return null;
            if (commandLine != null && commandLine.StartsWith("Checkpoint-Computer", System.StringComparison.OrdinalIgnoreCase)) return InterpretRestore(r);
            // SFC : le moteur 1.3.0 a déjà lu le verdict ; codes synthétiques ≥ 9000.
            if (IsSfc(commandLine) && r.Sfc.HasValue && r.ExitCode == 0) return InterpretSfc(r);
            var code = r.Code;
            if (code < 0) return null;
            var kind = evidence == null ? EvidenceKind.None : evidence.Kind;
            var execution = code == 0 && r.Ok ? "Exécution : code 0, réussite signalée." : "Exécution : code " + code + ", résultat non nul ou échec signalé par le moteur.";
            var state = CodeState(r);
            string finding = null, advice = null;

            if (IsChkdsk(commandLine))
            {
                switch (code)
                {
                    case 0:
                        if (kind == EvidenceKind.DiskReadOnly) { state = StepState.Unknown; finding = "Code 0 et message de diagnostic contradictoires."; advice = "Consulter le journal."; }
                        else finding = "Aucune erreur du système de fichiers signalée par CHKDSK.";
                        break;
                    case 1: state = StepState.Warning; finding = "CHKDSK indique des erreurs trouvées et corrigées."; advice = "Contrôler de nouveau le système de fichiers si nécessaire."; break;
                    case 2: state = StepState.Warning; finding = "Nettoyage mineur possible : le code seul ne permet pas de trancher entre nettoyage effectué et nettoyage non effectué faute de /f."; advice = "Consulter la sortie CHKDSK."; break;
                    case 3:
                        if (kind == EvidenceKind.DiskReadOnly)
                        { state = StepState.Warning; finding = "Anomalies du système de fichiers détectées ; diagnostic interrompu en lecture seule."; }
                        else finding = "Erreurs du système de fichiers détectées ou vérification impossible ; cause précise non confirmée.";
                        advice = "Sauvegarder les données, puis planifier « Réparer le disque » (CHKDSK /f /r) et redémarrer avant de réparer Windows.";
                        break;
                }
            }
            else if (Has(commandLine, "ScanHealth") && code == 0 && r.Ok)
            {
                switch (kind)
                {
                    case EvidenceKind.StoreRepairable: state = StepState.Warning; finding = "Le magasin de composants est signalé réparable."; advice = "Consulter le résultat de RestoreHealth ; vérifier après redémarrage si nécessaire."; break;
                    case EvidenceKind.StoreUnrepairable: state = StepState.Warning; finding = "Le magasin de composants est signalé non réparable."; advice = "Examiner les journaux DISM et les options de récupération (source ISO)."; break;
                    case EvidenceKind.StoreClean: finding = "Aucun endommagement du magasin de composants signalé."; break;
                    default: state = StepState.Unknown; finding = "Analyse exécutée, état du magasin non confirmé par les messages reconnus."; advice = "Consulter le journal."; break;
                }
            }
            else if (Has(commandLine, "RestoreHealth") && code == 0 && r.Ok)
            {
                if (kind == EvidenceKind.StoreRestored) { finding = "Restauration signalée effectuée par DISM."; advice = "Un nouveau contrôle peut confirmer l'état du magasin."; }
                else { state = StepState.Unknown; finding = "Commande exécutée ; confirmation textuelle de la restauration non reconnue."; advice = "Consulter le journal."; }
            }
            else if (Has(commandLine, "AnalyzeComponentStore") && code == 0 && r.Ok)
                finding = "Analyse terminée ; l'espace récupérable est indiqué dans le journal.";
            else if (Has(commandLine, "StartComponentCleanup") && code == 0 && r.Ok)
                finding = "Nettoyage terminé selon le code de retour ; espace récupéré non mesuré.";

            if (finding == null) return null;
            var detail = execution + "\nDiagnostic : " + finding;
            if (kind != EvidenceKind.None && !string.IsNullOrEmpty(evidence.Text)) detail += "\nSortie : " + evidence.Text;
            if (advice != null) detail += "\nConseil : " + advice;
            return new Finding { State = state, Detail = detail };
        }

        /// <summary>Point de restauration (0.1.1) : création vérifiée par le numéro de séquence du dernier point.</summary>
        static Finding InterpretRestore(StepRecord r)
        {
            switch (r.Code)
            {
                case 0: return new Finding { State = StepState.Success, Detail = "Point de restauration créé avant les réparations (nouveau point constaté)." };
                case ExitCodes.RestoreCreatedAfterEnable:
                    return new Finding { State = StepState.Success, Detail = "Protection du système activée sur le lecteur Windows, puis point de restauration créé (nouveau point constaté)." };
                case ExitCodes.RestoreRecentExists:
                    return new Finding { State = StepState.Warning, Detail = "Aucun nouveau point : Windows n'en crée pas un second en moins de 24 h.\nLe dernier point existant reste utilisable ; il précède peut-être d'autres modifications que les réparations." };
                case ExitCodes.Cancelled: return null;
                default:
                    return new Finding { State = StepState.Error, Detail = "Point de restauration non créé.\nConseil : vérifier la protection du système (Propriétés système > Protection du système) et l'espace disque." };
            }
        }

        /// <summary>SFC : verdict lu par le moteur 1.3.0 dans le message final (FR/EN).</summary>
        static Finding InterpretSfc(StepRecord r)
        {
            const string exec = "Exécution : code de sortie 0 (SFC renvoie 0 même en cas d'échec : verdict lu dans son message final).";
            StepState state; string finding, advice = null;
            switch (r.Sfc.Value)
            {
                case SfcVerdict.Clean: state = StepState.Success; finding = "Aucune violation d'intégrité signalée."; break;
                case SfcVerdict.Repaired: state = StepState.Success; finding = "Fichiers endommagés détectés et réparés selon SFC."; advice = "Redémarrage recommandé."; break;
                case SfcVerdict.Unrepaired: state = StepState.Error; finding = "Certains fichiers endommagés n'ont pas pu être réparés."; advice = "DISM RestoreHealth, redémarrer, relancer SFC ; détails [SR] dans CBS.log."; break;
                case SfcVerdict.Pending: state = StepState.Warning; finding = "Une réparation du système est en attente : SFC n'a pas analysé."; advice = "Redémarrer puis relancer SFC."; break;
                case SfcVerdict.Failed: state = StepState.Error; finding = "SFC signale que l'opération demandée n'a pas pu être effectuée."; advice = "Vérifier DISM RestoreHealth puis relancer ; détails dans CBS.log."; break;
                default: state = StepState.Unknown; finding = "Commande exécutée ; intégrité des fichiers non confirmée par les messages reconnus."; advice = "Consulter le journal ou CBS.log."; break;
            }
            var detail = exec + "\nDiagnostic : " + finding;
            if (advice != null) detail += "\nConseil : " + advice;
            return new Finding { State = state, Detail = detail };
        }

        /// <summary>État d'ensemble d'un groupe de lignes (Get-WmAggregate).</summary>
        public static StepState Aggregate(IEnumerable<ReportRow> rows)
        {
            var list = rows.ToList();
            if (list.Any(r => r.State == StepState.Error)) return StepState.Error;
            if (list.Any(r => r.State == StepState.Cancelled)) return StepState.Cancelled;
            if (list.Any(r => r.State == StepState.Warning || r.State == StepState.Unknown)) return StepState.Warning;
            if (list.Any(r => r.State == StepState.Running)) return StepState.Running;
            if (list.Any(r => r.State == StepState.Pending)) return StepState.Pending;
            if (list.Any(r => r.State == StepState.Skipped && !r.ExpectedSkip)) return StepState.Skipped;
            if (list.Any(r => r.State == StepState.Success)) return StepState.Success;
            return StepState.Unknown;
        }
    }
}
