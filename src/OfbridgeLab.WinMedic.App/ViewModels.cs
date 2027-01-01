using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using OfbridgeLab.Olds.Wpf.Controls;
using OfbridgeLab.WinMedic.Engine;

namespace OfbridgeLab.WinMedic.App
{
    public abstract class Observable : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected void Raise([CallerMemberName] string name = null) { var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs(name)); }
        protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value; Raise(name); return true;
        }
    }

    /// <summary>Présentation d'un état : gravité (couleur de l'icône), icône Phosphor et mot. Jamais la couleur seule.</summary>
    public static class StatePresentation
    {
        public static Severity Severity(StepState s)
        {
            switch (s)
            {
                case StepState.Success: return Olds.Wpf.Controls.Severity.Success;
                case StepState.Error: return Olds.Wpf.Controls.Severity.Error;
                case StepState.Warning: case StepState.Unknown: case StepState.Cancelled: return Olds.Wpf.Controls.Severity.Warning;
                case StepState.Running: return Olds.Wpf.Controls.Severity.Info;
                default: return Olds.Wpf.Controls.Severity.Neutral;
            }
        }

        /// <summary>Clé d'icône propre à l'état (null : icône de la gravité).</summary>
        public static string IconKey(StepState s)
        {
            switch (s)
            {
                case StepState.Pending: return "icon.ClockCounterClockwise";
                case StepState.Running: return "icon.Play";
                case StepState.Skipped: return "icon.Prohibit";
                case StepState.Unknown: return "icon.Question";
                case StepState.Cancelled: return "icon.Stop";
                default: return null;
            }
        }
    }

    /// <summary>Repère de la réparation automatique (Disque, Composants, Fichiers système, Nettoyage).</summary>
    public sealed class StageTile : Observable
    {
        public string Caption { get; set; }
        public string IconKey { get; set; }
        StepState _state = StepState.Pending;
        public StepState State
        {
            get { return _state; }
            set { if (Set(ref _state, value)) { Raise("StateText"); Raise("Severity"); Raise("StateIconKey"); Raise("Tip"); Raise("ShowState"); } }
        }
        public string StateText { get { return Diagnosis.Label(_state); } }
        public Severity Severity { get { return StatePresentation.Severity(_state); } }
        /// <summary>
        /// Repère allégé : rien tant que l'étape attend, sinon une seule icône d'état
        /// (lecture, coche, croix…) dont la forme porte le sens ; le mot est dans l'infobulle, le nom accessible et la ligne d'avancement.
        /// </summary>
        public bool ShowState { get { return _state != StepState.Pending; } }
        public string StateIconKey { get { return StatePresentation.IconKey(_state) ?? SeverityIcon(Severity); } }
        static string SeverityIcon(Severity s)
        {
            switch (s)
            {
                case Olds.Wpf.Controls.Severity.Success: return "icon.CheckCircle";
                case Olds.Wpf.Controls.Severity.Error: return "icon.XCircle";
                case Olds.Wpf.Controls.Severity.Warning: return "icon.Warning";
                default: return "icon.Info";
            }
        }
        public string Commands { get; set; }
        public string Tip { get { return Caption + " : " + StateText + "\n" + Commands; } }
    }

    public sealed class ToolItem
    {
        public ToolDefinition Definition { get; set; }
        public string Title { get { return Definition.Label; } }
        public string Subtitle { get { return Definition.Subtitle; } }
        public string IconKey { get { return "icon." + Definition.Icon; } }
        public string Detail { get { return Definition.Detail; } }
        public string Tip
        {
            get
            {
                var first = Definition.Detail.Split('\n').Skip(1).FirstOrDefault() ?? "";
                return first + (Definition.ConfirmMessage != null ? " Confirmation demandée avant de lancer." : "");
            }
        }
        public bool Danger { get { return Definition.Danger; } }
    }

    public sealed class ToolGroupVm
    {
        public string Title { get; set; }
        public string IconKey { get; set; }
        public string Note { get; set; }
        public List<ToolItem> Tools { get; set; }
    }

    public sealed class ReportRowVm
    {
        public string Name { get; set; }
        public string StateText { get; set; }
        public Severity Severity { get; set; }
        public string StateIconKey { get; set; }
        public string Detail { get; set; }
        public string CodeText { get; set; }
    }

    /// <summary>Rapport de fin affiché dans la fenêtre centrale.</summary>
    public sealed class ReportVm
    {
        public ReportVm(OperationReport r, bool fixture = false, List<TraceCopy> trace = null)
        {
            Report = r;
            Fixture = fixture;
            Title = r.Title;
            Summary = r.Summary;
            StateText = Diagnosis.Label(r.State);
            Severity = StatePresentation.Severity(r.State);
            StateIconKey = StatePresentation.IconKey(r.State);
            Info = "Durée : " + r.Duration + ". " + r.Note;
            SetTrace(trace);
            Rows = r.Rows.Select(x => new ReportRowVm
            {
                Name = x.Name,
                StateText = Diagnosis.Label(x.State),
                Severity = StatePresentation.Severity(x.State),
                StateIconKey = StatePresentation.IconKey(x.State),
                Detail = x.Detail,
                CodeText = x.Code.HasValue ? "Code moteur : " + x.Code.Value : null,
            }).ToList();
        }
        void SetTrace(List<TraceCopy> trace)
        {
            if (trace == null) { TraceText = Fixture ? "Exemple fictif : aucun rapport enregistré." : null; return; }
            TraceFailed = trace.Any(c => !c.Saved);
            TraceIconKey = StatePresentation.IconKey(StepState.Warning);
            TraceTitle = trace.Any(c => c.Saved) ? "Rapport enregistré en partie" : "Rapport non enregistré";
            TraceText = string.Join("\n", trace.Select(c => c.Saved
                ? "Rapport enregistré " + c.Place + " : " + c.Path
                : "Copie impossible " + c.Place + " : " + c.Error));
        }
        /// <summary>Trace automatique (0.1.3) : où le rapport a été enregistré, ou pourquoi il ne l'a pas été.</summary>
        public string TraceText { get; private set; }
        public bool TraceFailed { get; private set; }
        public string TraceTitle { get; private set; }
        public string TraceIconKey { get; private set; }
        public OperationReport Report { get; private set; }
        public bool Fixture { get; private set; }
        public string Title { get; private set; }
        public string Summary { get; private set; }
        public string StateText { get; private set; }
        public Severity Severity { get; private set; }
        public string StateIconKey { get; private set; }
        public string Info { get; private set; }
        public List<ReportRowVm> Rows { get; private set; }
    }

    public sealed class InfoRow
    {
        public string Label { get; set; }
        public string Value { get; set; }
    }

    /// <summary>Journal d'une page : texte complet (rapport, export) et ajout incrémental pour l'affichage.</summary>
    public sealed class LogBuffer
    {
        readonly StringBuilder _text = new StringBuilder();
        public event Action<string> Appended;
        public int Length { get { return _text.Length; } }
        public string Text { get { return _text.ToString(); } }
        public string From(int offset) { return offset >= _text.Length ? "" : _text.ToString(offset, _text.Length - offset); }

        public void Write(string message)
        {
            var line = "[" + DateTime.Now.ToString("HH:mm:ss") + "]  " + message + "\r\n";
            _text.Append(line);
            var h = Appended; if (h != null) h(line);
        }
    }
}
