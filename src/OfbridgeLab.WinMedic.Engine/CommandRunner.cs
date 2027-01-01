using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace OfbridgeLab.WinMedic.Engine
{
    /// <summary>Commande à exécuter (exe, arguments, encodage de sortie, mode silencieux, réponses envoyées sur l'entrée standard).</summary>
    public sealed class CommandSpec
    {
        public string Key;
        public string Caption;
        public string Exe;
        public string Args;
        public Encoding Encoding;
        /// <summary>Mode silencieux (SFC, CHKDSK, DISM) : lignes « N % » hors journal, affichées comme avancement.</summary>
        public bool QuietProgress;
        /// <summary>Réponses envoyées à l'invite (CHKDSK /f /r : « O » puis « Y »). Null : pas d'entrée standard.</summary>
        public string[] StdinLines;

        public string CommandLine { get { return Exe + " " + Args; } }
    }

    public sealed class CommandResult
    {
        public int ExitCode;
        /// <summary>Sortie significative (hors lignes « % » et doublons consécutifs) : sert au verdict SFC.</summary>
        public string Output;
    }

    /// <summary>
    /// Exécution d'une commande (portage de RS-RunCmd / IRS-RunCmd 1.3.0) :
    /// lecture asynchrone de la sortie (sinon ARRÊTER et le délai sont sans effet pendant SFC, qui n'écrit rien avant la fin),
    /// arrêt à la demande (code -2), délai maximal (code -1), signe de vie toutes les 15 s tant qu'aucun % n'est reçu.
    /// </summary>
    public static class CommandRunner
    {
        /// <summary>Délai maximal d'une commande (1.3.0 : $script:timeoutMinutes = 60).</summary>
        public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(60);
        static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(15);

        public static CommandResult Run(CommandSpec spec, OperationSink sink, CancellationToken stop, TimeSpan timeout)
        {
            var result = new CommandResult { ExitCode = ExitCodes.Failure, Output = "" };
            var output = new StringBuilder();
            if (!string.IsNullOrEmpty(spec.Key)) sink.Command(spec.Key, spec.Caption, spec.CommandLine);
            Process proc = null;
            var errLines = new List<string>();
            try
            {
                var enc = spec.Encoding ?? OutputParsing.OemEncoding();
                var psi = new ProcessStartInfo
                {
                    FileName = spec.Exe,
                    Arguments = spec.Args,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    RedirectStandardInput = spec.StdinLines != null,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = enc,
                    StandardErrorEncoding = enc,
                };
                proc = new Process { StartInfo = psi };
                // Erreurs lues en parallèle (évite un blocage si l'outil remplit sa sortie d'erreur), journalisées à la fin comme dans la 1.3.0.
                proc.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (errLines) errLines.Add(e.Data); };
                proc.Start();
                proc.BeginErrorReadLine();
                if (spec.StdinLines != null)
                {
                    // Octets OEM sans BOM écrits directement : un BOM devant « O » faisait refuser la réponse par CHKDSK (correctif 1.3.0).
                    var stdin = proc.StandardInput.BaseStream;
                    foreach (var line in spec.StdinLines)
                    {
                        var bytes = enc.GetBytes(line + "\r\n");
                        stdin.Write(bytes, 0, bytes.Length);
                    }
                    stdin.Flush();
                    proc.StandardInput.Close();
                }

                var deadline = DateTime.Now + timeout;
                string prevLine = null, prevPct = null;
                var t0 = DateTime.Now; var lastBeat = t0;
                Task<string> task = null;
                while (true)
                {
                    if (stop.IsCancellationRequested)
                    {
                        sink.Log("Arrêt demandé — arrêt du processus.", LogKind.Warn);
                        TryKill(proc);
                        result.ExitCode = ExitCodes.Cancelled;
                        return Finish(result, output);
                    }
                    if (DateTime.Now > deadline)
                    {
                        sink.Log("TIMEOUT (" + (int)timeout.TotalMinutes + " min).", LogKind.Error);
                        TryKill(proc);
                        result.ExitCode = ExitCodes.Timeout;
                        return Finish(result, output);
                    }
                    if (task == null) task = proc.StandardOutput.ReadLineAsync();
                    if (!task.Wait(500))
                    {
                        // Aucune sortie : signe de vie (durée écoulée) tant qu'aucun % n'a été reçu
                        if (spec.QuietProgress && prevPct == null && DateTime.Now - lastBeat >= Heartbeat)
                        {
                            lastBeat = DateTime.Now;
                            sink.Progress("en cours depuis " + (int)Math.Floor((DateTime.Now - t0).TotalMinutes) + " min", null);
                        }
                        continue;
                    }
                    var raw = task.Result; task = null;
                    if (raw == null) break;   // fin du flux
                    raw = raw.Replace("\0", "");
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    var t = raw.Trim();
                    if (spec.QuietProgress && OutputParsing.IsProgressLine(t))
                    {
                        var pct = OutputParsing.LastPercentText(t);
                        if (pct != prevPct) { sink.Progress(pct + " %", OutputParsing.ParsePercent(pct)); prevPct = pct; }
                        continue;
                    }
                    if (t != prevLine)
                    {
                        sink.Log(t, LogKind.Info);
                        prevLine = t;
                        output.AppendLine(t);
                        if (!string.IsNullOrEmpty(spec.Key)) sink.Output(spec.Key, t);
                    }
                }
                // Sans fin du processus en 60 s, ExitCode lève une exception : code -999, comme dans la 1.3.0.
                if (proc.WaitForExit(60000)) proc.WaitForExit();   // 2e appel : vide les tampons de la lecture asynchrone
                string[] errs;
                lock (errLines) errs = errLines.ToArray();
                foreach (var el in errs)
                    if (!string.IsNullOrWhiteSpace(el)) sink.Log(el.Trim(), LogKind.Warn);
                result.ExitCode = proc.ExitCode;
            }
            catch (Exception ex)
            {
                sink.Log("ERREUR d'exécution : " + ex.Message, LogKind.Error);
                result.ExitCode = ExitCodes.Failure;
            }
            finally
            {
                if (proc != null)
                {
                    try { if (!proc.HasExited) proc.Kill(); } catch { }
                    proc.Dispose();
                }
            }
            return Finish(result, output);
        }

        static CommandResult Finish(CommandResult r, StringBuilder output) { r.Output = output.ToString(); return r; }

        static void TryKill(Process p)
        {
            try { if (!p.HasExited) p.Kill(); } catch { }
        }
    }
}
