using System;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace OfbridgeLab.WinMedic.Engine.Tests
{
    /// <summary>Trace automatique du rapport : écrit uniquement dans un dossier temporaire du test.</summary>
    [TestClass]
    public class ReportTraceTests
    {
        static readonly DateTime When = new DateTime(2027, 1, 1, 10, 30, 5);
        string _root, _app, _pc;

        [TestInitialize]
        public void Init()
        {
            _root = Path.Combine(Path.GetTempPath(), "WinMedicTests_" + Guid.NewGuid().ToString("N"));
            _app = Path.Combine(_root, "cle");
            _pc = Path.Combine(_root, "ProgramData", "OfbridgeLab", "WinMedic");
            Directory.CreateDirectory(_app);
        }

        [TestCleanup]
        public void Cleanup() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

        [TestMethod]
        public void DeuxCopies_MemeNom_MemeContenu()
        {
            var copies = ReportTrace.Save(_app, _pc, "PC-ÉTÉ", When, "Réparation terminée");
            Assert.AreEqual(2, copies.Count);
            Assert.IsTrue(copies.All(c => c.Saved), string.Join("\n", copies.Select(c => c.Error)));
            Assert.AreEqual(Path.Combine(_app, "reports", "WinMedic_20270101_103005_PC-ÉTÉ.txt"), copies[0].Path);
            Assert.AreEqual(Path.Combine(_pc, "WinMedic_20270101_103005_PC-ÉTÉ.txt"), copies[1].Path);
            foreach (var c in copies)
            {
                Assert.AreEqual("Réparation terminée", File.ReadAllText(c.Path, Encoding.UTF8));
                CollectionAssert.AreEqual(new byte[] { 0xEF, 0xBB, 0xBF }, File.ReadAllBytes(c.Path).Take(3).ToArray());
            }
        }

        [TestMethod]
        public void CleInaccessible_CopiePcGardee()
        {
            File.WriteAllText(Path.Combine(_app, "reports"), "un fichier bloque la création du dossier");
            var copies = ReportTrace.Save(_app, _pc, "PC", When, "x");
            Assert.IsFalse(copies[0].Saved);
            Assert.IsNull(copies[0].Path);
            Assert.IsTrue(copies[1].Saved);
        }

        [TestMethod]
        public void PcInaccessible_CopieCleGardee()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_pc));
            File.WriteAllText(_pc, "bloque");
            var copies = ReportTrace.Save(_app, _pc, "PC", When, "x");
            Assert.IsTrue(copies[0].Saved);
            Assert.IsFalse(copies[1].Saved);
        }

        [TestMethod]
        public void MemeSeconde_NEcraseJamais()
        {
            var a = ReportTrace.Save(_app, _pc, "PC", When, "premier");
            var b = ReportTrace.Save(_app, _pc, "PC", When, "second");
            StringAssert.EndsWith(b[0].Path, "_PC_2.txt");
            Assert.AreEqual("premier", File.ReadAllText(a[0].Path));
            Assert.AreEqual("second", File.ReadAllText(b[0].Path));
        }

        [TestMethod]
        public void Entete_NomDuPcEtWindows()
        {
            var t = new OperationTracker(OperationKind.Sequence, "Réparation automatique");
            StringAssert.Contains(t.Complete(true, "", "0.1.3", "PC-CLIENT", "Windows 11 (build 26200)").Text, "PC : PC-CLIENT\r\nWindows : Windows 11 (build 26200)\r\n");
            StringAssert.Contains(t.Complete(true, "", "0.1.3", "PC-CLIENT").Text, "Windows : indisponible");
        }
    }
}
