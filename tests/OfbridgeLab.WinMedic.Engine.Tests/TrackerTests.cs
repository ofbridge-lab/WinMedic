using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace OfbridgeLab.WinMedic.Engine.Tests
{
    [TestClass]
    public class TrackerTests
    {
        static OperationTracker Seq(bool iso = false) { return new OperationTracker(OperationKind.Sequence, "Réparation automatique", iso: iso); }

        static void Step(OperationTracker t, string key, string cmd, StepRecord r)
        {
            t.OnCommand(key, key, cmd);
            t.OnResult(key, r);
        }

        [TestMethod]
        public void SequenceComplete_Reussie()
        {
            var t = Seq();
            Step(t, StepKeys.RestorePoint, RestorePoints.CommandLine("WinMedic"), new StepRecord(true, 0, 0));
            Step(t, StepKeys.Chkdsk, "chkdsk.exe C:", new StepRecord(true, 0));
            Step(t, StepKeys.ScanHealth, "DISM.exe /Online /Cleanup-Image /ScanHealth", new StepRecord(true, 0));
            t.OnOutput(StepKeys.ScanHealth, "No component store corruption detected.");
            Step(t, StepKeys.RestoreHealth, "DISM.exe /Online /Cleanup-Image /RestoreHealth", new StepRecord(true, 0));
            t.OnOutput(StepKeys.RestoreHealth, "The restore operation completed successfully.");
            Step(t, StepKeys.Sfc, "sfc.exe /scannow", new StepRecord(true, 0, 0, SfcVerdict.Clean));
            Step(t, StepKeys.WinSxS, "DISM.exe /Online /Cleanup-Image /StartComponentCleanup", new StepRecord(true, 0));
            t.Completed = true;
            var rep = t.Complete(true, "journal", "0.1.0");
            Assert.AreEqual(StepState.Success, rep.State, string.Join("\n", rep.Rows.Select(r => r.Name + " " + r.State)));
            StringAssert.Contains(rep.Note, "Redémarrage recommandé");
            StringAssert.Contains(rep.Text, "--- Journal de cette opération ---");
            CollectionAssert.AreEqual(new[] { StepState.Success, StepState.Success, StepState.Success, StepState.Success, StepState.Success }, t.StageStates(true));
        }

        [TestMethod]
        public void PointDeRestauration_Etats()
        {
            var cmd = RestorePoints.CommandLine("WinMedic");
            Assert.AreEqual(StepState.Success, Diagnosis.Interpret(cmd, new StepRecord(true, 0, 0), null).State);
            Assert.AreEqual(StepState.Success, Diagnosis.Interpret(cmd, new StepRecord(true, ExitCodes.RestoreCreatedAfterEnable, 0), null).State);
            StringAssert.Contains(Diagnosis.Interpret(cmd, new StepRecord(true, ExitCodes.RestoreCreatedAfterEnable, 0), null).Detail, "Protection du système activée");
            Assert.AreEqual(StepState.Warning, Diagnosis.Interpret(cmd, new StepRecord(true, ExitCodes.RestoreRecentExists, 0), null).State, "point de moins de 24 h : attention, pas réussite");
            Assert.AreEqual(StepState.Error, Diagnosis.Interpret(cmd, new StepRecord(false, ExitCodes.RestoreFailed), null).State);
        }

        [TestMethod]
        public void PointDeRestauration_RefusDuTechnicien()
        {
            var t = Seq();
            Step(t, StepKeys.RestorePoint, RestorePoints.CommandLine("WinMedic"), new StepRecord(false, ExitCodes.RestoreFailed));
            t.Declined = true; t.DeclinedAfter = "l'échec du point de restauration";
            var rep = t.Complete(true, "", "0.1.1");
            Assert.AreEqual(StepState.Error, rep.State);
            StringAssert.Contains(rep.Rows.Single(r => r.Key == StepKeys.Chkdsk).Detail, "après l'échec du point de restauration");
            Assert.IsNull(rep.Rows.Single(r => r.Key == StepKeys.RestorePoint).Code, "pas de code synthétique affiché");
        }

        [TestMethod]
        public void Reperes_CinqEtapes()
        {
            var t = Seq();
            t.OnStage(0, "Étape 1/5 — Point de restauration");
            var s = t.StageStates(false);
            Assert.AreEqual(5, s.Length);
            Assert.AreEqual(StepState.Running, s[0]);
            Assert.AreEqual(StepState.Pending, s[1]);
        }

        [TestMethod]
        public void ModeIso_ScanHealthNonPrevu()
        {
            var t = Seq(iso: true);
            Step(t, StepKeys.Chkdsk, "chkdsk.exe C:", new StepRecord(true, 0));
            Step(t, StepKeys.RestoreHealth, "DISM.exe /Online /Cleanup-Image /RestoreHealth /Source:wim:\"E:\\sources\\install.wim\":6 /LimitAccess", new StepRecord(true, 0));
            t.OnOutput(StepKeys.RestoreHealth, "L’opération de restauration a réussi.");
            var rows = t.Rows(true);
            var scan = rows.Single(r => r.Key == StepKeys.ScanHealth);
            Assert.AreEqual(StepState.Skipped, scan.State);
            Assert.IsTrue(scan.ExpectedSkip);
            Assert.AreEqual(StepState.Success, t.StageStates(true)[1], "non exécution prévue : pas d'alerte sur le repère Composants");
        }

        [TestMethod]
        public void IsoIntrouvable_EchecAvantDism()
        {
            var t = Seq(iso: true);
            t.OnStage(StepKeys.ComponentsStage, "Étape 3/5");
            t.OnLog("ERREUR : fichier ISO introuvable : X:\\absent.iso", LogKind.Error);
            t.OnResult(StepKeys.RestoreHealth, new StepRecord(false, -1));
            var row = t.Rows(true).Single(r => r.Key == StepKeys.RestoreHealth);
            Assert.AreEqual(StepState.Error, row.State);
            StringAssert.Contains(row.Detail, "avant le lancement de DISM");
            StringAssert.Contains(row.Detail, "absent.iso");
        }

        [TestMethod]
        public void ScanHealthEnEchec_RestoreHealthNonLance()
        {
            var t = Seq();
            Step(t, StepKeys.ScanHealth, "DISM.exe /Online /Cleanup-Image /ScanHealth", new StepRecord(false, 87));
            t.OnResult(StepKeys.RestoreHealth, new StepRecord(false, 87));
            var row = t.Rows(true).Single(r => r.Key == StepKeys.RestoreHealth);
            Assert.AreEqual(StepState.Skipped, row.State);
            StringAssert.Contains(row.Detail, "pas un code de sortie de RestoreHealth");
        }

        [TestMethod]
        public void RefusApresErreurChkdsk()
        {
            var t = Seq();
            Step(t, StepKeys.Chkdsk, "chkdsk.exe C:", new StepRecord(false, 3));
            t.Declined = true;
            var rep = t.Complete(true, "", "0.1.0");
            Assert.AreEqual(StepState.Error, rep.State);
            var sfc = rep.Rows.Single(r => r.Key == StepKeys.Sfc);
            Assert.AreEqual(StepState.Skipped, sfc.State);
            StringAssert.Contains(sfc.Detail, "arrêtée par le technicien");
            Assert.IsFalse(rep.Note.Contains("Redémarrage recommandé"), "séquence arrêtée : pas de « terminée — redémarrage recommandé » (1.3.0)");
        }

        [TestMethod]
        public void FinNonSignalee_ResultatsPartiels()
        {
            var t = Seq();
            t.OnCommand(StepKeys.Chkdsk, "Vérification du disque", "chkdsk.exe C:");
            var rep = t.Complete(false, "", "0.1.0");
            Assert.AreEqual(StepState.Warning, rep.State);
            Assert.AreEqual(StepState.Unknown, rep.Rows.Single(r => r.Key == StepKeys.Chkdsk).State);
            StringAssert.Contains(rep.Note, "Fin non signalée");
        }

        [TestMethod]
        public void Avancement_ValeurCommuniqueeSeulement()
        {
            var t = new OperationTracker(OperationKind.Tool, "SFC", Tools.Sfc);
            t.OnCommand(Tools.Sfc, "Vérification des fichiers système", "sfc.exe /scannow");
            StringAssert.EndsWith(t.ProgressCaption, "progression non communiquée");
            t.OnProgress("en cours depuis 2 min", null);
            StringAssert.EndsWith(t.ProgressCaption, "en cours depuis 2 min");
            t.OnProgress("70 %", 70);
            StringAssert.EndsWith(t.ProgressCaption, "70 %");
            t.OnProgress("100 %", 100);
            StringAssert.EndsWith(t.ProgressCaption, "résultat en attente");
            t.OnProgress("40 %", 40);
            StringAssert.EndsWith(t.ProgressCaption, "pourcentage révisé");
            t.CancelAsked = true;
            StringAssert.StartsWith(t.ProgressCaption, "Arrêt demandé");
        }

        [TestMethod]
        public void OutilPlanifie_Attention()
        {
            var t = new OperationTracker(OperationKind.Tool, "CHKDSK — Planification", Tools.ChkRepair, planned: true);
            Step(t, Tools.ChkRepair, "chkdsk.exe C: /f /r", new StepRecord(true, 0));
            var rep = t.Complete(true, "", "0.1.0");
            Assert.AreEqual(StepState.Warning, rep.State);
            StringAssert.Contains(rep.Rows[0].Detail, "Planification signalée");
        }

        [TestMethod]
        public void Sfc_CodeAfficheEstLeCodeDeSortieReel()
        {
            var t = new OperationTracker(OperationKind.Tool, "SFC", Tools.Sfc);
            Step(t, Tools.Sfc, "sfc.exe /scannow", new StepRecord(true, ExitCodes.SfcRepaired, 0, SfcVerdict.Repaired));
            Assert.AreEqual(0, t.Rows(true)[0].Code);
        }

        [TestMethod]
        public void Outils_SeptDefinitions()
        {
            var tools = Tools.All(new WindowsTarget { SystemDrive = "D:", SystemRoot = "D:\\Windows" });
            Assert.AreEqual(7, tools.Count);
            Assert.IsTrue(tools.Single(x => x.Id == Tools.StoreCleanup).Danger);
            Assert.IsNotNull(tools.Single(x => x.Id == Tools.StoreCleanup).ConfirmMessage, "action irréversible : confirmation");
            Assert.IsNotNull(tools.Single(x => x.Id == Tools.ChkRepair).ConfirmMessage);
            Assert.IsNull(tools.Single(x => x.Id == Tools.ChkScan).ConfirmMessage, "lecture seule : pas de confirmation");
            StringAssert.Contains(tools.Single(x => x.Id == Tools.ChkScan).Title, "D:", "lecteur système détecté, pas C: en dur");
        }
    }
}
