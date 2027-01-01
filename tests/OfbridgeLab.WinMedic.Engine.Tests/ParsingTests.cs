using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace OfbridgeLab.WinMedic.Engine.Tests
{
    [TestClass]
    public class ParsingTests
    {
        // ── Verdict SFC (1.3.0) : messages réels FR et EN ─────────────────────────
        [DataTestMethod]
        [DataRow("Windows Resource Protection did not find any integrity violations.", SfcVerdict.Clean)]
        [DataRow("Le programme de protection des ressources Windows n’a trouvé aucune violation d’intégrité.", SfcVerdict.Clean)]
        [DataRow("Windows Resource Protection found corrupt files and successfully repaired them.", SfcVerdict.Repaired)]
        [DataRow("Le programme de protection des ressources Windows a trouvé des fichiers endommagés et les a réparés.", SfcVerdict.Repaired)]
        [DataRow("Windows Resource Protection found corrupt files but was unable to fix some of them.", SfcVerdict.Unrepaired)]
        [DataRow("Le programme de protection des ressources Windows a trouvé des fichiers endommagés mais n’a pas pu en réparer certains.", SfcVerdict.Unrepaired)]
        [DataRow("There is a system repair pending which requires reboot to complete.", SfcVerdict.Pending)]
        [DataRow("Une réparation du système est en attente et nécessite un redémarrage.", SfcVerdict.Pending)]
        [DataRow("Windows Resource Protection could not perform the requested operation.", SfcVerdict.Failed)]
        [DataRow("Le programme de protection des ressources Windows n’a pas pu effectuer l’opération demandée.", SfcVerdict.Failed)]
        [DataRow("Vérification 100 % terminée.", SfcVerdict.Unknown)]
        [DataRow("", SfcVerdict.Unknown)]
        public void SfcVerdict_FrEn(string text, SfcVerdict expected)
        {
            Assert.AreEqual(expected, OutputParsing.ReadSfcVerdict(text));
        }

        [TestMethod]
        public void SfcVerdict_NonReparePrimeSurRepare()
        {
            // Ordre de la 1.3.0 : « pas pu en réparer » l'emporte sur « réparés » dans la même sortie.
            var text = "Fichiers endommagés trouvés et les a réparés.\nCertains n’ont pas pu en réparer.";
            Assert.AreEqual(SfcVerdict.Unrepaired, OutputParsing.ReadSfcVerdict(text));
        }

        // ── Avancement communiqué ──────────────────────────────────────────────────
        [TestMethod]
        public void Avancement_ChkdskPrendLeTotal()
        {
            var line = "Étape : 12 % ; Total : 34 % ; ETA : 0:01:10";
            Assert.IsTrue(OutputParsing.IsProgressLine(line));
            Assert.AreEqual("34", OutputParsing.LastPercentText(line));
        }

        [TestMethod]
        public void Avancement_DismDecimal()
        {
            var line = "[==========================45.6%                          ]";
            Assert.AreEqual("45.6", OutputParsing.LastPercentText(line));
            Assert.AreEqual(45.6, OutputParsing.ParsePercent("45.6").Value, 1e-9);
            Assert.AreEqual(45.6, OutputParsing.ParsePercent("45,6").Value, 1e-9);
        }

        [TestMethod]
        public void Avancement_HorsBornesIgnore()
        {
            Assert.IsNull(OutputParsing.ParsePercent("150"));
            Assert.IsNull(OutputParsing.ParsePercent(""));
            Assert.IsFalse(OutputParsing.IsProgressLine("Analyse du volume terminée."));
        }

        // ── Messages de diagnostic (0.3.5), limités à la commande lancée ───────────
        [TestMethod]
        public void Preuve_ChkdskLectureSeule_FrEn()
        {
            Assert.AreEqual(EvidenceKind.DiskReadOnly, OutputParsing.ReadEvidence("chkdsk.exe C:", "Erreurs trouvées. CHKDSK ne peut pas continuer en mode lecture seule.").Kind);
            Assert.AreEqual(EvidenceKind.DiskReadOnly, OutputParsing.ReadEvidence("chkdsk.exe C:", "Errors found.  CHKDSK cannot continue in read-only mode.").Kind);
        }

        [TestMethod]
        public void Preuve_ScanHealth()
        {
            const string cmd = "DISM.exe /Online /Cleanup-Image /ScanHealth";
            Assert.AreEqual(EvidenceKind.StoreRepairable, OutputParsing.ReadEvidence(cmd, "Le magasin de composants est réparable.").Kind);
            Assert.AreEqual(EvidenceKind.StoreUnrepairable, OutputParsing.ReadEvidence(cmd, "The component store cannot be repaired.").Kind);
            Assert.AreEqual(EvidenceKind.StoreClean, OutputParsing.ReadEvidence(cmd, "Aucun endommagement du magasin de composants n’a été détecté.").Kind);
            Assert.AreEqual(EvidenceKind.StoreClean, OutputParsing.ReadEvidence(cmd, "No component store corruption detected.").Kind);
        }

        [TestMethod]
        public void Preuve_RestoreHealth()
        {
            const string cmd = "DISM.exe /Online /Cleanup-Image /RestoreHealth";
            Assert.AreEqual(EvidenceKind.StoreRestored, OutputParsing.ReadEvidence(cmd, "L’opération de restauration a réussi.").Kind);
            Assert.AreEqual(EvidenceKind.StoreRestored, OutputParsing.ReadEvidence(cmd, "The restore operation completed successfully.").Kind);
        }

        [TestMethod]
        public void Preuve_HorsCommandeIgnoree()
        {
            // Un message ScanHealth vu pendant RestoreHealth n'est pas une preuve de ScanHealth.
            Assert.IsNull(OutputParsing.ReadEvidence("DISM.exe /Online /Cleanup-Image /RestoreHealth", "Le magasin de composants est réparable."));
            Assert.IsNull(OutputParsing.ReadEvidence("sfc.exe /scannow", "Erreurs trouvées. CHKDSK ne peut pas continuer en mode lecture seule."));
            Assert.IsNull(OutputParsing.ReadEvidence(null, "texte"));
        }
    }
}
