using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace OfbridgeLab.WinMedic.Engine.Tests
{
    [TestClass]
    public class DiagnosisTests
    {
        const string Chk = "chkdsk.exe C:";
        const string Scan = "DISM.exe /Online /Cleanup-Image /ScanHealth";
        const string Restore = "DISM.exe /Online /Cleanup-Image /RestoreHealth";
        const string Sfc = "sfc.exe /scannow";

        static StepState State(string cmd, StepRecord r, Evidence ev = null, bool planned = false)
        {
            var f = Diagnosis.Interpret(cmd, r, ev, planned);
            return f != null ? f.State : Diagnosis.CodeState(r, planned);
        }

        [TestMethod]
        public void Chkdsk_Codes()
        {
            Assert.AreEqual(StepState.Success, State(Chk, new StepRecord(true, 0)));
            Assert.AreEqual(StepState.Warning, State(Chk, new StepRecord(true, 2)), "code 2 : le code seul ne tranche pas");
            Assert.AreEqual(StepState.Warning, State(Chk, new StepRecord(false, 1)));
            Assert.AreEqual(StepState.Error, State(Chk, new StepRecord(false, 3)), "code 3 sans preuve : échec, cause non confirmée");
            Assert.AreEqual(StepState.Warning, State(Chk, new StepRecord(false, 3), new Evidence(EvidenceKind.DiskReadOnly, "x")), "code 3 + lecture seule : attention");
            Assert.AreEqual(StepState.Unknown, State(Chk, new StepRecord(true, 0), new Evidence(EvidenceKind.DiskReadOnly, "x")), "code 0 contredit par le message");
        }

        [TestMethod]
        public void Codes_Generiques()
        {
            Assert.AreEqual(StepState.Cancelled, State(Chk, new StepRecord(false, ExitCodes.Cancelled)));
            Assert.AreEqual(StepState.Error, State(Chk, new StepRecord(false, ExitCodes.Timeout)));
            Assert.AreEqual(StepState.Warning, State(Restore, new StepRecord(false, ExitCodes.RebootRequired)));
            Assert.AreEqual(StepState.Warning, State(Restore, new StepRecord(false, ExitCodes.RebootRequired3010)));
            Assert.AreEqual(StepState.Unknown, Diagnosis.CodeState(null));
        }

        [TestMethod]
        public void ScanHealth_Code0NeProuvePasUnMagasinSain()
        {
            Assert.AreEqual(StepState.Unknown, State(Scan, new StepRecord(true, 0)));
            Assert.AreEqual(StepState.Success, State(Scan, new StepRecord(true, 0), new Evidence(EvidenceKind.StoreClean, "x")));
            Assert.AreEqual(StepState.Warning, State(Scan, new StepRecord(true, 0), new Evidence(EvidenceKind.StoreRepairable, "x")));
        }

        [TestMethod]
        public void RestoreHealth_ConfirmationTextuelle()
        {
            Assert.AreEqual(StepState.Unknown, State(Restore, new StepRecord(true, 0)));
            Assert.AreEqual(StepState.Success, State(Restore, new StepRecord(true, 0), new Evidence(EvidenceKind.StoreRestored, "x")));
        }

        [TestMethod]
        public void Sfc_Verdicts()
        {
            Assert.AreEqual(StepState.Success, State(Sfc, new StepRecord(true, 0, 0, SfcVerdict.Clean)));
            Assert.AreEqual(StepState.Success, State(Sfc, new StepRecord(true, ExitCodes.SfcRepaired, 0, SfcVerdict.Repaired)));
            Assert.AreEqual(StepState.Error, State(Sfc, new StepRecord(false, ExitCodes.SfcUnrepaired, 0, SfcVerdict.Unrepaired)));
            Assert.AreEqual(StepState.Warning, State(Sfc, new StepRecord(false, ExitCodes.SfcNotRun, 0, SfcVerdict.Pending)));
            Assert.AreEqual(StepState.Error, State(Sfc, new StepRecord(false, ExitCodes.SfcNotRun, 0, SfcVerdict.Failed)));
            Assert.AreEqual(StepState.Unknown, State(Sfc, new StepRecord(true, 0, 0, SfcVerdict.Unknown)));
            Assert.AreEqual(StepState.Error, State(Sfc, new StepRecord(false, 5)), "code de sortie non nul");
        }

        [TestMethod]
        public void Planification_Attention()
        {
            Assert.AreEqual(StepState.Warning, State("chkdsk.exe C: /f /r", new StepRecord(true, 0), null, true));
        }

        [TestMethod]
        public void Agregat()
        {
            var ok = new ReportRow { State = StepState.Success };
            Assert.AreEqual(StepState.Success, Diagnosis.Aggregate(new[] { ok, new ReportRow { State = StepState.Skipped, ExpectedSkip = true } }));
            Assert.AreEqual(StepState.Skipped, Diagnosis.Aggregate(new[] { ok, new ReportRow { State = StepState.Skipped } }));
            Assert.AreEqual(StepState.Warning, Diagnosis.Aggregate(new[] { ok, new ReportRow { State = StepState.Unknown } }));
            Assert.AreEqual(StepState.Error, Diagnosis.Aggregate(new[] { new ReportRow { State = StepState.Cancelled }, new ReportRow { State = StepState.Error } }));
        }

        [TestMethod]
        public void Libelles()
        {
            Assert.AreEqual("Non confirmé", Diagnosis.Label(StepState.Unknown));
            Assert.AreEqual("Non exécuté", Diagnosis.Label(StepState.Skipped));
            Assert.AreEqual("Échec", Diagnosis.Label(StepState.Error));
        }
    }
}
