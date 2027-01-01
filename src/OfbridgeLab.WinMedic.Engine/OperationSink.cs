namespace OfbridgeLab.WinMedic.Engine
{
    /// <summary>
    /// Ce que le moteur signale pendant une opération. Appelé depuis le fil de l'opération : l'interface se charge de repasser
    /// sur son propre fil. Ces signaux sont des observations : ils ne modifient ni les commandes ni la séquence.
    /// </summary>
    public abstract class OperationSink
    {
        /// <summary>Ligne du journal (horodatée par l'interface).</summary>
        public abstract void Log(string message, LogKind kind);

        /// <summary>Repère de la séquence (0 à 3) et libellé de l'étape (« Étape 1/4 — CHKDSK (diagnostic disque) »).</summary>
        public virtual void Stage(int index, string caption) { }

        /// <summary>Une commande démarre : clé de l'étape, libellé lisible et ligne de commande exacte.</summary>
        public virtual void Command(string key, string caption, string commandLine) { }

        /// <summary>
        /// Avancement communiqué par l'outil : texte (« 64 % », « en cours depuis 3 min ») et pourcentage lu, s'il existe.
        /// Jamais de pourcentage calculé ni de progression temporelle inventée.
        /// </summary>
        public virtual void Progress(string info, double? percent) { }

        /// <summary>Ligne significative de la sortie standard (sert à reconnaître les messages de diagnostic).</summary>
        public virtual void Output(string key, string line) { }

        /// <summary>Résultat enregistré par le moteur pour une étape.</summary>
        public virtual void Result(string key, StepRecord record) { }

        /// <summary>
        /// Question au technicien (séquence : erreur CHKDSK). Bloque le fil de l'opération jusqu'à la réponse.
        /// Vrai = continuer. Par défaut : non (prudence).
        /// </summary>
        public virtual bool AskContinue(string title, string message) { return false; }
    }
}
