namespace OfbridgeLab.WinMedic.Engine
{
    /// <summary>Codes de retour utilisés par le moteur (repris de la 1.3.0).</summary>
    public static class ExitCodes
    {
        /// <summary>Valeur initiale : la commande n'a pas pu être lancée ou suivie (exception).</summary>
        public const int Failure = -999;
        /// <summary>Arrêt demandé par l'utilisateur : processus tué.</summary>
        public const int Cancelled = -2;
        /// <summary>Délai maximal dépassé : processus tué.</summary>
        public const int Timeout = -1;
        /// <summary>DISM 0x800F0806 : redémarrage requis.</summary>
        public const int RebootRequired = -2146498554;
        /// <summary>DISM 3010 : redémarrage requis.</summary>
        public const int RebootRequired3010 = 3010;

        /// <summary>Codes synthétiques de la 1.3.0 pour SFC (son code de sortie vaut 0 même en cas d'échec) : jamais des codes de sortie réels.</summary>
        public const int SfcRepaired = 9000;
        public const int SfcUnrepaired = 9001;
        public const int SfcNotRun = 9002;

        /// <summary>Codes synthétiques du point de restauration (0.1.1) : jamais des codes de sortie réels.</summary>
        public const int RestoreCreatedAfterEnable = 9100;
        /// <summary>Aucun nouveau point : Windows en refuse un second en moins de 24 h (SystemRestorePointCreationFrequency).</summary>
        public const int RestoreRecentExists = 9101;
        public const int RestoreFailed = 9102;

        public static bool IsReboot(int code) { return code == RebootRequired || code == RebootRequired3010; }
    }

    /// <summary>Clés des étapes de la séquence (mêmes noms que la 1.3.0 : journal, rapport, sentinelle).</summary>
    public static class StepKeys
    {
        public const string RestorePoint = "Point de restauration";
        public const string Chkdsk = "CHKDSK";
        public const string ScanHealth = "DISM ScanHealth";
        public const string RestoreHealth = "DISM RestoreHealth";
        public const string Sfc = "SFC";
        public const string WinSxS = "WinSxS Nettoyage";

        public static readonly string[] Sequence = { RestorePoint, Chkdsk, ScanHealth, RestoreHealth, Sfc, WinSxS };

        /// <summary>Repères de la réparation automatique : Restauration, Disque, Composants, Fichiers système, Nettoyage.</summary>
        public static readonly string[][] StageGroups =
        {
            new[] { RestorePoint },
            new[] { Chkdsk },
            new[] { ScanHealth, RestoreHealth },
            new[] { Sfc },
            new[] { WinSxS },
        };

        public const int StageCount = 5;
        /// <summary>Index du repère « Composants » (DISM).</summary>
        public const int ComponentsStage = 2;

        public static readonly string[] StageCaptions = { "Restauration", "Disque", "Composants", "Fichiers système", "Nettoyage" };
    }

    public enum LogKind { Info, Ok, Warn, Error, Title, Separator }

    /// <summary>Résultat brut d'une étape, tel que le moteur 1.3.0 l'enregistre (RS-Record), plus le code de sortie réel.</summary>
    public sealed class StepRecord
    {
        public StepRecord(bool ok, int code, int? exitCode = null, SfcVerdict? sfc = null)
        {
            Ok = ok; Code = code; ExitCode = exitCode ?? code; Sfc = sfc;
        }
        /// <summary>Réussite signalée par le moteur.</summary>
        public bool Ok { get; private set; }
        /// <summary>Code moteur (peut être synthétique : 9000-9002 pour SFC, -1 pour une source ISO absente).</summary>
        public int Code { get; private set; }
        /// <summary>Code de sortie réel de la commande, quand il existe.</summary>
        public int ExitCode { get; private set; }
        /// <summary>Verdict lu dans le message final de SFC.</summary>
        public SfcVerdict? Sfc { get; private set; }
    }
}
