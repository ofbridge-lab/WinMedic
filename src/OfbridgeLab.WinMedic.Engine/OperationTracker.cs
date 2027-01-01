using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace OfbridgeLab.WinMedic.Engine
{
    public enum OperationKind { Sequence, Tool }

    public sealed class ReportRow
    {
        public string Key;
        public string Name;
        public StepState State;
        public string Detail;
        /// <summary>Code moteur affiché (code de sortie réel pour SFC). Null : aucun résultat.</summary>
        public int? Code;
        /// <summary>Non exécution prévue par le moteur (ScanHealth en mode ISO) : n'alerte pas.</summary>
        public bool ExpectedSkip;
    }

    public sealed class OperationReport
    {
        public StepState State;
        public string Title;
        public string Summary;
        public string Note;
        public string Duration;
        public List<ReportRow> Rows;
        /// <summary>Texte exportable : rapport + journal de l'opération.</summary>
        public string Text;
    }

    /// <summary>
    /// Suivi d'une opération (portage de l'observateur OLDS 0.3.5 : Start-WmOperationUI, Read-WmOperationEvents,
    /// Get-WmOperationRows, Complete-WmOperationUI). Alimenté par les signaux du moteur ; n'exécute rien.
    /// Aucun pourcentage inventé : seule la valeur communiquée par l'outil est affichée.
    /// </summary>
    public sealed class OperationTracker
    {
        public OperationTracker(OperationKind kind, string title, string toolId = null, bool planned = false, bool iso = false)
        {
            Kind = kind; Title = title; ToolId = toolId; Planned = planned; Iso = iso; Stage = -1; Started = DateTime.Now;
        }

        public OperationKind Kind { get; private set; }
        public string Title { get; private set; }
        public string ToolId { get; private set; }
        public bool Planned { get; private set; }
        public bool Iso { get; private set; }
        public DateTime Started { get; private set; }

        public int Stage { get; private set; }
        public string StageCaption { get; private set; }
        public string CommandCaption { get; private set; }
        public string CurrentKey { get; private set; }
        public double? Percent { get; private set; }
        public string ProgressText { get; private set; }
        public bool ProgressRegressed { get; private set; }
        public bool CancelAsked { get; set; }
        public bool Declined { get; set; }
        /// <summary>Ce qui a précédé l'arrêt par le technicien (« l'erreur CHKDSK », « l'échec du point de restauration »).</summary>
        public string DeclinedAfter { get; set; }
        public bool AbortedNoSystem { get; set; }
        public bool Completed { get; set; }
        /// <summary>Fin signalée par le moteur (null tant que l'opération tourne).</summary>
        public bool? EndSignal { get; private set; }

        readonly HashSet<int> _stageSeen = new HashSet<int>();
        readonly HashSet<string> _startedKeys = new HashSet<string>();
        public readonly Dictionary<string, StepRecord> Results = new Dictionary<string, StepRecord>();
        public readonly Dictionary<string, string> Commands = new Dictionary<string, string>();
        public readonly Dictionary<string, string> Diagnostics = new Dictionary<string, string>();
        public readonly Dictionary<string, Evidence> Evidence = new Dictionary<string, Evidence>();

        // ── Signaux du moteur ────────────────────────────────────────────────────
        public void OnStage(int index, string caption)
        {
            Stage = index; _stageSeen.Add(index); StageCaption = caption;
            CommandCaption = null; CurrentKey = null; Percent = null; ProgressText = null; ProgressRegressed = false;
        }

        public void OnCommand(string key, string caption, string commandLine)
        {
            _startedKeys.Add(key); CurrentKey = key; Commands[key] = commandLine; CommandCaption = caption;
            Percent = null; ProgressText = null; ProgressRegressed = false;
        }

        public void OnLog(string message, LogKind kind)
        {
            if (kind != LogKind.Error || string.IsNullOrEmpty(message)) return;
            var key = CurrentKey;
            if (key == null && Kind == OperationKind.Sequence && Stage == StepKeys.ComponentsStage && Iso) key = StepKeys.RestoreHealth;
            if (key != null) Diagnostics[key] = message;
        }

        public void OnOutput(string key, string line)
        {
            string cmd;
            if (!Commands.TryGetValue(key, out cmd)) return;
            var ev = OutputParsing.ReadEvidence(cmd, line);
            if (ev != null) Evidence[key] = ev;
        }

        public void OnProgress(string info, double? percent)
        {
            ProgressText = info;
            if (percent.HasValue)
            {
                if (Percent.HasValue && percent.Value < Percent.Value) ProgressRegressed = true;
                Percent = percent;
            }
        }

        public void OnResult(string key, StepRecord record)
        {
            Results[key] = record; Percent = null; ProgressText = null;
        }

        // ── Lecture ──────────────────────────────────────────────────────────────

        /// <summary>Ligne d'avancement : étape ou commande en cours, puis la valeur communiquée (jamais estimée).</summary>
        public string ProgressCaption
        {
            get
            {
                var caption = CommandCaption ?? StageCaption ?? (Kind == OperationKind.Sequence && Stage >= 0 ? StepKeys.StageCaptions[Stage] : "Préparation de l'opération");
                if (CancelAsked) caption = "Arrêt demandé · " + caption;
                string suffix;
                if (Percent.HasValue)
                {
                    suffix = " · " + Percent.Value.ToString("0.#", CultureInfo.GetCultureInfo("fr-FR")) + " %";
                    if (Percent.Value >= 100) suffix += " · résultat en attente";
                    else if (ProgressRegressed) suffix += " · pourcentage révisé";
                }
                else suffix = " · " + (ProgressText ?? "progression non communiquée");
                return caption + suffix;
            }
        }

        IEnumerable<string> Keys { get { return Kind == OperationKind.Sequence ? StepKeys.Sequence : new[] { ToolId }; } }

        public List<ReportRow> Rows(bool finished)
        {
            var rows = new List<ReportRow>();
            foreach (var key in Keys)
            {
                StepRecord record; Results.TryGetValue(key, out record);
                bool started = _startedKeys.Contains(key);
                var row = new ReportRow { Key = key, Name = Kind == OperationKind.Tool ? Title : key, State = StepState.Pending, Detail = "En attente du lancement." };
                bool planned = Kind == OperationKind.Tool && Planned;
                StepRecord scan;
                if (key == StepKeys.ScanHealth && Iso)
                {
                    row.State = StepState.Skipped; row.Detail = "Non prévu dans le mode ISO du moteur."; row.ExpectedSkip = true;
                }
                else if (key == StepKeys.RestoreHealth && !started && Results.TryGetValue(StepKeys.ScanHealth, out scan) && scan.Code != 0)
                {
                    row.State = StepState.Skipped; row.Detail = "Non lancé après le résultat de ScanHealth.";
                    if (record != null) row.Detail += " Code reporté par le moteur : " + record.Code + " (pas un code de sortie de RestoreHealth).";
                }
                else if (record != null)
                {
                    // Point de restauration : pas de code de sortie réel (cmdlets), aucun code affiché ; SFC : code de sortie réel.
                    row.Code = key == StepKeys.RestorePoint ? (int?)null : record.Sfc.HasValue ? record.ExitCode : record.Code;
                    row.State = Diagnosis.CodeState(record, planned);
                    switch (row.State)
                    {
                        case StepState.Success: row.Detail = "Code 0 : réussite signalée par le moteur."; break;
                        case StepState.Cancelled: row.Detail = "Interruption signalée par le moteur."; break;
                        case StepState.Warning:
                            row.Detail = planned && record.Code == 0 ? "Planification signalée ; redémarrage nécessaire pour lancer CHKDSK." : "Redémarrage requis selon le moteur.";
                            break;
                        default:
                            if (key == StepKeys.RestoreHealth && !started) row.Detail = "Échec signalé avant le lancement de DISM (source ISO ou montage).";
                            else if (record.Code == ExitCodes.Timeout) row.Detail = "Délai maximal dépassé : commande arrêtée.";
                            else if (record.Code == ExitCodes.Failure) row.Detail = "La commande n'a pas pu être exécutée ou suivie. Consulter le journal.";
                            else row.Detail = "Code non nul ou échec signalé par le moteur. Consulter le journal.";
                            break;
                    }
                    string cmd; Commands.TryGetValue(key, out cmd);
                    Evidence ev; Evidence.TryGetValue(key, out ev);
                    var f = Diagnosis.Interpret(cmd, record, ev, planned);
                    if (f != null) { row.State = f.State; row.Detail = f.Detail; }
                }
                else if (finished)
                {
                    if (EndSignal == false || started || (Kind == OperationKind.Sequence && key == StepKeys.RestoreHealth && _stageSeen.Contains(StepKeys.ComponentsStage) && Iso))
                    { row.State = StepState.Unknown; row.Detail = "Aucun résultat final disponible."; }
                    else
                    {
                        row.State = StepState.Skipped;
                        row.Detail = Declined ? "Non lancé : séquence arrêtée par le technicien après " + (DeclinedAfter ?? "une erreur") + "."
                                   : CancelAsked ? "Non lancé : arrêt demandé."
                                   : AbortedNoSystem ? "Non lancé : dossier système introuvable."
                                   : "Aucun lancement ni résultat observé.";
                    }
                }
                else if (started) { row.State = StepState.Running; row.Detail = "Commande en cours."; }

                string c; if (Commands.TryGetValue(key, out c)) row.Detail += "\nCommande : " + c;
                string d; if (Diagnostics.TryGetValue(key, out d)) row.Detail += "\nMessage du moteur : " + d;
                rows.Add(row);
            }
            return rows;
        }

        /// <summary>États des quatre repères de la réparation automatique.</summary>
        public StepState[] StageStates(bool finished)
        {
            var rows = Rows(finished);
            var states = new StepState[StepKeys.StageCount];
            for (int i = 0; i < StepKeys.StageCount; i++)
            {
                if (!finished && Stage == i) { states[i] = StepState.Running; continue; }
                var keys = StepKeys.StageGroups[i];
                states[i] = Diagnosis.Aggregate(rows.Where(r => keys.Contains(r.Key)));
            }
            return states;
        }

        /// <summary>Clôt l'opération et construit le rapport de fin.</summary>
        /// <param name="endSignal">Le moteur a signalé sa fin (sinon : résultats partiels).</param>
        /// <param name="log">Journal de cette opération (inclus dans le texte exportable).</param>
        /// <param name="computer">Nom du PC réparé (en-tête du rapport).</param>
        /// <param name="windows">Windows et build lus ; null : « indisponible ».</param>
        public OperationReport Complete(bool endSignal, string log, string version, string computer = null, string windows = null)
        {
            EndSignal = endSignal;
            var elapsed = DateTime.Now - Started;
            var duration = (int)Math.Floor(elapsed.TotalMinutes) + " min " + elapsed.Seconds + " s";
            var rows = Rows(true);
            var state = Diagnosis.Aggregate(rows);
            if (state == StepState.Success && (!endSignal || CancelAsked)) state = StepState.Warning;
            if (state == StepState.Skipped || state == StepState.Unknown || state == StepState.Pending || state == StepState.Running) state = StepState.Warning;
            string summary;
            switch (state)
            {
                case StepState.Success: summary = "Opération terminée · réussite signalée"; break;
                case StepState.Error: summary = "Opération terminée avec échec"; break;
                case StepState.Cancelled: summary = "Opération interrompue"; break;
                default: summary = "Opération terminée · attention requise"; break;
            }
            var note = endSignal ? "Codes de retour et messages reconnus du moteur ; aucune garantie de réparation globale du système."
                                 : "Fin non signalée par le moteur : résultats partiels, vérifier le journal.";
            if (CancelAsked) note += " Arrêt demandé par l'utilisateur.";
            if (Declined) note += " Séquence arrêtée par le technicien après " + (DeclinedAfter ?? "une erreur") + ".";
            if (Kind == OperationKind.Sequence && Completed) note += " Redémarrage recommandé par le moteur.";

            var sb = new StringBuilder();
            sb.AppendLine("WinMedic " + version + " — Rapport de fin");
            sb.AppendLine(Title);
            sb.AppendLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(computer))
            {
                sb.AppendLine("PC : " + computer);
                sb.AppendLine("Windows : " + (string.IsNullOrEmpty(windows) ? "indisponible" : windows));
            }
            sb.AppendLine(summary);
            sb.AppendLine("Durée : " + duration);
            sb.AppendLine(note);
            sb.AppendLine();
            foreach (var r in rows)
            {
                sb.AppendLine(r.Name + " : " + Diagnosis.Label(r.State));
                sb.AppendLine(r.Detail.Replace("\n", "\r\n"));
                if (r.Code.HasValue) sb.AppendLine("Code moteur : " + r.Code.Value);
                sb.AppendLine();
            }
            sb.AppendLine("--- Journal de cette opération ---");
            sb.Append((log ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n"));
            return new OperationReport { State = state, Title = Title, Summary = summary, Note = note, Duration = duration, Rows = rows, Text = sb.ToString() };
        }
    }

    /// <summary>
    /// Export à la demande (OLDS 0.3.0) : dossier reports\ à côté de l'exe, sur la clé. Aucun repli sur le poste
    /// (la copie sur le poste est faite par <see cref="ReportTrace"/>, à la fin de chaque opération).
    /// Refus d'un dossier redirigé (jonction ou lien). Noms uniques, UTF-8 avec BOM.
    /// </summary>
    public static class PortableExport
    {
        public static string Write(string appDirectory, string prefix, string content)
        {
            var folder = Path.Combine(appDirectory, "reports");
            Directory.CreateDirectory(folder);
            if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) throw new IOException("Le dossier reports est un point de redirection.");
            var name = prefix + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + "_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".txt";
            var path = Path.Combine(folder, name);
            File.WriteAllText(path, content, new UTF8Encoding(true));
            return path;
        }
    }
}
