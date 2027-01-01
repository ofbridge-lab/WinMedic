#if EXE_UNIQUE
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace OfbridgeLab.WinMedic.App
{
    /// <summary>
    /// Exe unique distribué (2.0.0) : le moteur et la bibliothèque OLDS sont incorporés en ressources (Publier.ps1, ExeUnique=true).
    /// TechfiXhub ne remplace que WinMedic.exe : aucun fichier ne doit être nécessaire à côté.
    /// </summary>
    static class SingleFile
    {
        static readonly string[] Names = { "OfbridgeLab.WinMedic.Engine", "OfbridgeLab.Olds.Wpf" };
        static readonly Dictionary<string, Assembly> Loaded = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);

        public static void Install()
        {
            // Restes d'un paquet 0.1.x : .NET chargerait ces anciennes .dll avant celles de l'exe.
            foreach (var n in Names)
            {
                var old = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, n + ".dll");
                try { if (File.Exists(old)) File.Delete(old); } catch { }
            }
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) => Resolve(new AssemblyName(e.Name).Name);
        }

        /// <summary>Toujours la même instance : WPF redemande la bibliothèque pour ses styles, polices et icônes.</summary>
        static Assembly Resolve(string name)
        {
            lock (Loaded)
            {
                Assembly a;
                if (Loaded.TryGetValue(name, out a)) return a;
                if (Array.IndexOf(Names, name) < 0) return null;
                using (var st = typeof(SingleFile).Assembly.GetManifestResourceStream(name + ".dll"))
                {
                    if (st == null) return null;
                    var ms = new MemoryStream();
                    st.CopyTo(ms);
                    return Loaded[name] = Assembly.Load(ms.ToArray());
                }
            }
        }
    }
}
#endif
