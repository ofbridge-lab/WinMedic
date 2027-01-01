using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OfbridgeLab.WinMedic.Engine
{
    public enum SfcVerdict { Clean, Repaired, Unrepaired, Pending, Failed, Unknown }

    /// <summary>Message de diagnostic reconnu dans la sortie d'une commande (0.3.5, Get-WmDiagnosisEvidence).</summary>
    public enum EvidenceKind { None, DiskReadOnly, StoreUnrepairable, StoreRepairable, StoreClean, StoreRestored }

    public sealed class Evidence
    {
        public Evidence(EvidenceKind kind, string text) { Kind = kind; Text = text; }
        public EvidenceKind Kind { get; private set; }
        public string Text { get; private set; }
    }

    /// <summary>Lecture des sorties des outils Windows. Fonctions pures.</summary>
    public static class OutputParsing
    {
        // ── SFC (1.3.0, RS-SfcVerdict) ────────────────────────────────────────────
        // SFC renvoie 0 même s'il n'a pas pu tout réparer : le verdict est lu dans son message final
        // (FR/EN ; « . » = lettre accentuée ou apostrophe typographique). L'ordre des tests compte.
        static readonly Regex SfcUnrepaired = new Regex("unable to fix|pas pu en r.parer|pas pu r.parer", RegexOptions.IgnoreCase);
        static readonly Regex SfcPending = new Regex("repair pending|r.paration du syst.me est en attente", RegexOptions.IgnoreCase);
        static readonly Regex SfcFailed = new Regex("could not perform|could not start|pas pu effectuer|pas pu d.marrer", RegexOptions.IgnoreCase);
        static readonly Regex SfcRepaired = new Regex("successfully repaired|les a r.par.s", RegexOptions.IgnoreCase);
        static readonly Regex SfcClean = new Regex("did not find any integrity|aucune violation", RegexOptions.IgnoreCase);

        public static SfcVerdict ReadSfcVerdict(string output)
        {
            var t = output ?? "";
            if (SfcUnrepaired.IsMatch(t)) return SfcVerdict.Unrepaired;
            if (SfcPending.IsMatch(t)) return SfcVerdict.Pending;
            if (SfcFailed.IsMatch(t)) return SfcVerdict.Failed;
            if (SfcRepaired.IsMatch(t)) return SfcVerdict.Repaired;
            if (SfcClean.IsMatch(t)) return SfcVerdict.Clean;
            return SfcVerdict.Unknown;
        }

        // ── Avancement (1.3.0, mode silencieux) ──────────────────────────────────
        static readonly Regex HasPercent = new Regex(@"\d+\s*%");
        static readonly Regex Percent = new Regex(@"(\d+(?:[.,]\d+)?)\s*%");

        /// <summary>Ligne d'avancement (« N % ») : filtrée du journal en mode silencieux.</summary>
        public static bool IsProgressLine(string line) { return line != null && HasPercent.IsMatch(line); }

        /// <summary>
        /// Dernier pourcentage de la ligne, tel qu'écrit (pour CHKDSK « Étape : x % ; Total : y % », c'est le total).
        /// Null si absent.
        /// </summary>
        public static string LastPercentText(string line)
        {
            if (line == null) return null;
            var ms = Percent.Matches(line);
            return ms.Count == 0 ? null : ms[ms.Count - 1].Groups[1].Value;
        }

        /// <summary>Valeur numérique d'un pourcentage communiqué, si elle est comprise entre 0 et 100 (sinon ignorée).</summary>
        public static double? ParsePercent(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            double v;
            if (double.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out v) && v >= 0 && v <= 100) return v;
            return null;
        }

        // ── Messages de diagnostic reconnus (0.3.5) ──────────────────────────────
        // Apostrophe droite, typographique (U+2019) ou espace : n[a’' ]+ dans la 0.3.5
        const string Apo = "'’ ";
        static readonly Regex ChkReadOnly = new Regex(@"^Erreurs trouvées\. CHKDSK ne peut pas continuer en mode lecture seule\.?$|^Errors found\.\s+CHKDSK cannot continue in read.only mode\.?$", RegexOptions.IgnoreCase);
        static readonly Regex StoreUnrepairable = new Regex(@"^(?:Le magasin de composants (?:ne peut pas être réparé|est irréparable)|The component store cannot be repaired)\.?$", RegexOptions.IgnoreCase);
        static readonly Regex StoreRepairable = new Regex(@"^(?:Le magasin de composants est réparable|The component store is repairable)\.?$", RegexOptions.IgnoreCase);
        static readonly Regex StoreClean = new Regex(@"^(?:Aucun endommagement du magasin de composants (?:n[a" + Apo + @"]+ été détecté|détecté)|Aucune corruption du magasin de composants (?:n[a" + Apo + @"]+ été détectée|détectée)|No component store corruption detected)\.?$", RegexOptions.IgnoreCase);
        static readonly Regex StoreRestored = new Regex(@"^(?:La restauration a été effectuée(?: avec succès)?|L[a" + Apo + @"]+opération de restauration a réussi|The restore operation completed successfully)\.?$", RegexOptions.IgnoreCase);

        /// <summary>Message de diagnostic reconnu, limité à la commande réellement lancée. Null si la ligne n'est pas reconnue.</summary>
        public static Evidence ReadEvidence(string commandLine, string line)
        {
            if (string.IsNullOrEmpty(commandLine) || string.IsNullOrEmpty(line)) return null;
            var text = line.Trim();
            var cmd = commandLine.Trim();
            if (Regex.IsMatch(cmd, @"^chkdsk(?:\.exe)?\s", RegexOptions.IgnoreCase))
                return ChkReadOnly.IsMatch(text) ? new Evidence(EvidenceKind.DiskReadOnly, text) : null;
            if (Regex.IsMatch(cmd, @"/ScanHealth(?:\s|$)", RegexOptions.IgnoreCase))
            {
                if (StoreUnrepairable.IsMatch(text)) return new Evidence(EvidenceKind.StoreUnrepairable, text);
                if (StoreRepairable.IsMatch(text)) return new Evidence(EvidenceKind.StoreRepairable, text);
                if (StoreClean.IsMatch(text)) return new Evidence(EvidenceKind.StoreClean, text);
            }
            if (Regex.IsMatch(cmd, @"/RestoreHealth(?:\s|$)", RegexOptions.IgnoreCase) && StoreRestored.IsMatch(text))
                return new Evidence(EvidenceKind.StoreRestored, text);
            return null;
        }

        // ── Encodage de la sortie des outils ─────────────────────────────────────

        /// <summary>Page de code OEM de la culture courante (comme $oemCP dans la 1.3.0).</summary>
        public static Encoding OemEncoding()
        {
            return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }

        /// <summary>
        /// CHKDSK sur le profil Windows français observé (ANSI 1252 / OEM 850) : lu en Windows-1252 (correctif OLDS 0.3.5,
        /// rapport du 30/11/2026). Hypothèse « à confirmer » sur d'autres postes. Les autres outils et profils ne changent pas.
        /// </summary>
        public static Encoding ChkdskEncoding(Encoding oem, CultureInfo culture, CultureInfo uiCulture)
        {
            if (oem.CodePage == 850 && culture.TextInfo.ANSICodePage == 1252 && uiCulture.TwoLetterISOLanguageName == "fr")
                return Encoding.GetEncoding(1252);
            return oem;
        }
    }
}
