using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace OfbridgeLab.WinMedic.Engine.Tests
{
    /// <summary>Exécution réelle avec cmd.exe et ping : jamais CHKDSK, DISM ni SFC.</summary>
    [TestClass]
    public class RunnerTests
    {
        sealed class Sink : OperationSink
        {
            public readonly List<Tuple<string, LogKind>> Logs = new List<Tuple<string, LogKind>>();
            public readonly List<Tuple<string, double?>> Steps = new List<Tuple<string, double?>>();
            public readonly List<string> Commands = new List<string>();
            public override void Log(string message, LogKind kind) { lock (Logs) Logs.Add(Tuple.Create(message, kind)); }
            public override void Progress(string info, double? percent) { lock (Steps) Steps.Add(Tuple.Create(info, percent)); }
            public override void Command(string key, string caption, string commandLine) { Commands.Add(commandLine); }
        }

        static CommandSpec Cmd(string args, bool quiet = true, string[] stdin = null)
        {
            return new CommandSpec { Key = "test", Caption = "Test", Exe = "cmd.exe", Args = "/d /c " + args, Encoding = OutputParsing.OemEncoding(), QuietProgress = quiet, StdinLines = stdin };
        }

        [TestMethod]
        public void ModeSilencieux_PourcentHorsJournal()
        {
            var s = new Sink();
            var r = CommandRunner.Run(Cmd("echo Debut& echo 10 %& echo 10 %& echo 55 %& echo Fin& exit /b 3"), s, CancellationToken.None, TimeSpan.FromMinutes(1));
            Assert.AreEqual(3, r.ExitCode);
            var lines = s.Logs.Select(l => l.Item1).ToList();
            CollectionAssert.AreEqual(new[] { "Debut", "Fin" }, lines);
            CollectionAssert.AreEqual(new[] { "10 %", "55 %" }, s.Steps.Select(p => p.Item1).ToList(), "doublon de pourcentage non répété");
            Assert.AreEqual(55.0, s.Steps.Last().Item2);
            StringAssert.Contains(r.Output, "Debut");
            Assert.IsFalse(r.Output.Contains("%"));
            Assert.AreEqual("cmd.exe /d /c echo Debut& echo 10 %& echo 10 %& echo 55 %& echo Fin& exit /b 3", s.Commands.Single());
        }

        [TestMethod]
        public void DoublonsConsecutifsFiltres()
        {
            var s = new Sink();
            CommandRunner.Run(Cmd("echo A& echo A& echo B& echo A", quiet: false), s, CancellationToken.None, TimeSpan.FromMinutes(1));
            CollectionAssert.AreEqual(new[] { "A", "B", "A" }, s.Logs.Select(l => l.Item1).ToList());
        }

        [TestMethod]
        public void EntreeStandard_SansBom()
        {
            // findstr recopie l'entrée standard : la 1re réponse doit arriver sans BOM (correctif CHKDSK 1.3.0).
            var s = new Sink();
            var r = CommandRunner.Run(Cmd("findstr /r \"^\"", quiet: false, stdin: new[] { "O", "Y" }), s, CancellationToken.None, TimeSpan.FromMinutes(1));
            Assert.AreEqual(0, r.ExitCode);
            CollectionAssert.AreEqual(new[] { "O", "Y" }, s.Logs.Select(l => l.Item1).ToList());
        }

        [TestMethod]
        public void SortieErreur_JournaliseeEnAttention()
        {
            var s = new Sink();
            CommandRunner.Run(Cmd("echo probleme 1>&2", quiet: false), s, CancellationToken.None, TimeSpan.FromMinutes(1));
            Assert.IsTrue(s.Logs.Any(l => l.Item1 == "probleme" && l.Item2 == LogKind.Warn));
        }

        [TestMethod]
        public void Arret_CodeMoins2()
        {
            var s = new Sink();
            using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1)))
            {
                var sw = Stopwatch.StartNew();
                var r = CommandRunner.Run(new CommandSpec { Key = "t", Exe = "ping.exe", Args = "-n 30 127.0.0.1", QuietProgress = true }, s, cts.Token, TimeSpan.FromMinutes(1));
                Assert.AreEqual(ExitCodes.Cancelled, r.ExitCode);
                Assert.IsTrue(sw.Elapsed < TimeSpan.FromSeconds(10), "l'arrêt est pris en compte même sans sortie");
                Assert.IsTrue(s.Logs.Any(l => l.Item1.StartsWith("Arrêt demandé") && l.Item2 == LogKind.Warn));
            }
        }

        [TestMethod]
        public void Delai_CodeMoins1()
        {
            var s = new Sink();
            var r = CommandRunner.Run(Cmd("ping -n 30 127.0.0.1 >nul"), s, CancellationToken.None, TimeSpan.FromSeconds(1));
            Assert.AreEqual(ExitCodes.Timeout, r.ExitCode);
            Assert.IsTrue(s.Logs.Any(l => l.Item1.StartsWith("TIMEOUT") && l.Item2 == LogKind.Error));
        }

        [TestMethod]
        public void ExecutableAbsent_CodeMoins999()
        {
            var s = new Sink();
            var r = CommandRunner.Run(new CommandSpec { Key = "t", Exe = "introuvable-winmedic.exe", Args = "" }, s, CancellationToken.None, TimeSpan.FromMinutes(1));
            Assert.AreEqual(ExitCodes.Failure, r.ExitCode);
            Assert.IsTrue(s.Logs.Any(l => l.Item2 == LogKind.Error));
        }

        [TestMethod]
        public void Sfc_SortieUtf16()
        {
            // SFC écrit en UTF-16 : lu avec Encoding.Unicode, octets nuls retirés (1.2.0 / 1.2.1).
            var s = new Sink();
            var r = CommandRunner.Run(new CommandSpec { Key = "t", Exe = "cmd.exe", Args = "/u /d /c echo n’a trouvé aucune violation", Encoding = Encoding.Unicode, QuietProgress = true }, s, CancellationToken.None, TimeSpan.FromMinutes(1));
            Assert.AreEqual(0, r.ExitCode);
            Assert.AreEqual(SfcVerdict.Clean, OutputParsing.ReadSfcVerdict(r.Output), r.Output);
        }
    }
}
