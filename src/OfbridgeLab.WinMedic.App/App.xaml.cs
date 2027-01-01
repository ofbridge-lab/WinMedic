using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Security.Principal;
using System.Windows;
using OfbridgeLab.Olds.Wpf;

namespace OfbridgeLab.WinMedic.App
{
    /// <summary>
    /// Options :
    ///   --theme Light|Dark|System   thème pour cette session, sans écrire la préférence
    ///   --apercu                    interface seule : aucune commande de diagnostic ni de réparation, pas d'élévation
    ///   --capture fichier.png       recette : rend la fenêtre dans une image puis ferme (implique --apercu)
    ///   --page guidee|outils        page affichée au démarrage
    ///   --vue rapport|apropos|journal   contenu ouvert au démarrage (rapport fictif en aperçu)
    ///   --display n                 place la fenêtre sur l'écran \\.\DISPLAYn
    /// </summary>
    public partial class App : Application
    {
#if EXE_UNIQUE
        static App() { SingleFile.Install(); }   // avant tout type du moteur ou de la bibliothèque OLDS
#endif
        public static string AppDirectory { get { return AppDomain.CurrentDomain.BaseDirectory; } }
        public static string Version { get { return typeof(App).Assembly.GetName().Version.ToString(3); } }
        public static ThemeManager Theme { get; private set; }
        public static bool Preview { get; private set; }
        public static string CapturePath { get; private set; }
        public static string StartPage { get; private set; }
        public static string StartView { get; private set; }
        public static int? DisplayNumber { get; private set; }

        static string Arg(System.Collections.Generic.List<string> args, string name)
        {
            int i = args.FindIndex(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
            return i >= 0 && i + 1 < args.Count ? args[i + 1] : null;
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            var args = e.Args.Select(a => a.Trim()).ToList();
            CapturePath = Arg(args, "--capture");
            Preview = CapturePath != null || args.Any(a => string.Equals(a, "--apercu", StringComparison.OrdinalIgnoreCase));
            StartPage = (Arg(args, "--page") ?? "guidee").ToLowerInvariant();
            StartView = (Arg(args, "--vue") ?? "").ToLowerInvariant();
            int dn; if (int.TryParse(Arg(args, "--display"), out dn)) DisplayNumber = dn;

            // Relance automatique en administrateur (comme le script PowerShell), sauf en aperçu.
            if (!Preview && !IsAdministrator())
            {
                try
                {
                    var psi = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName)
                    {
                        UseShellExecute = true,
                        Verb = "runas",
                        Arguments = string.Join(" ", e.Args.Select(a => "\"" + a.Replace("\"", "") + "\"")),
                    };
                    Process.Start(psi);
                }
                catch (Win32Exception)
                {
                    MessageBox.Show("WinMedic a besoin des droits d'administrateur pour vérifier et réparer Windows.\n\nL'élévation a été refusée : aucune commande n'a été lancée.",
                        "WinMedic", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                Shutdown();
                return;
            }

            OldsResources.Install(this);
            Theme = new ThemeManager(AppDirectory, ThemeChoice.Dark);
            ThemeChoice forced;
            var t = Arg(args, "--theme");
            Theme.Apply(t != null && Enum.TryParse(t, true, out forced) ? forced : Theme.ReadPreference(), false);

            var w = new MainWindow();
            MainWindow = w;
            w.Show();
        }

        static bool IsAdministrator()
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
            catch { return false; }
        }
    }
}
