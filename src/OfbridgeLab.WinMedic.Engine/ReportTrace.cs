using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace OfbridgeLab.WinMedic.Engine
{
    /// <summary>Résultat d'une copie du rapport : chemin écrit, ou raison de l'échec.</summary>
    public sealed class TraceCopy
    {
        /// <summary>Emplacement en clair (« à côté de WinMedic », « sur ce PC »).</summary>
        public string Place;
        public string Path;
        public string Error;
        public bool Saved { get { return Error == null; } }
    }

    /// <summary>
    /// Trace automatique du rapport de fin (0.1.3) : une copie dans reports\ à côté de l'exe (la clé)
    /// et une copie sur le poste réparé (%ProgramData%\OfbridgeLab\WinMedic). Les deux copies sont indépendantes ;
    /// un échec est rapporté, jamais levé : il ne change pas le résultat de l'opération.
    /// </summary>
    public static class ReportTrace
    {
        public static string PcDirectory
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "OfbridgeLab", "WinMedic"); }
        }

        public static List<TraceCopy> Save(string appDirectory, string pcDirectory, string computer, DateTime when, string content)
        {
            var name = "WinMedic_" + when.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + "_" + SafeName(computer);
            return new List<TraceCopy>
            {
                Copy("à côté de WinMedic", Path.Combine(appDirectory, "reports"), 1, name, content),
                Copy("sur ce PC", pcDirectory, 2, name, content),
            };
        }

        /// <param name="ownLevels">Nombre de niveaux de dossier propres à WinMedic, à contrôler contre les redirections.</param>
        static TraceCopy Copy(string place, string folder, int ownLevels, string name, string content)
        {
            var copy = new TraceCopy { Place = place };
            try
            {
                Directory.CreateDirectory(folder);
                var d = new DirectoryInfo(folder);
                for (int i = 0; i < ownLevels && d != null; i++, d = d.Parent)
                    if ((d.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Le dossier " + d.FullName + " est un point de redirection.");
                copy.Path = WriteNew(folder, name, content);
            }
            catch (Exception ex) { copy.Error = ex.Message; }
            return copy;
        }

        /// <summary>N'écrase jamais un fichier : suffixe _2, _3… si le nom existe. Un fichier incomplet est retiré.</summary>
        static string WriteNew(string folder, string name, string content)
        {
            for (int n = 1; ; n++)
            {
                var path = Path.Combine(folder, name + (n == 1 ? "" : "_" + n) + ".txt");
                if (File.Exists(path)) continue;
                var bytes = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(content ?? "")).ToArray();
                using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                {
                    try { fs.Write(bytes, 0, bytes.Length); fs.Flush(true); return path; }   // écrit réellement : la clé peut être retirée
                    catch
                    {
                        try { fs.Dispose(); } catch { }
                        try { File.Delete(path); } catch { }
                        throw;
                    }
                }
            }
        }

        static string SafeName(string computer)
        {
            if (string.IsNullOrWhiteSpace(computer)) return "PC-INCONNU";
            var bad = Path.GetInvalidFileNameChars();
            return new string(computer.Trim().Select(c => bad.Contains(c) ? '-' : c).ToArray());
        }
    }
}
