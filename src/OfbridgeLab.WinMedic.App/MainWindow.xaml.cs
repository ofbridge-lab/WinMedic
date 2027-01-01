using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using OfbridgeLab.Olds.Wpf;
using OfbridgeLab.WinMedic.Engine;

namespace OfbridgeLab.WinMedic.App
{
    public partial class MainWindow : Window
    {
        readonly MainViewModel _vm;
        FrameworkElement _popAnchor;
        FrameworkElement _overlayOpener;
        bool? _compact;
        const double MinLogHeight = 64;

        public MainWindow()
        {
            InitializeComponent();
            _vm = new MainViewModel(Dispatcher);
            DataContext = _vm;
            _vm.Page = App.StartPage == MainViewModel.PageTools ? MainViewModel.PageTools : MainViewModel.PageGuided;

            // Journaux : ajout incrémental (le texte complet reste dans le moteur de vue pour le rapport et l'export)
            // Page guidée : plus de journal sur la page (0.1.2) ; il reste dans la fenêtre de progression et dans le rapport.
            _vm.AutoLog.Appended += line => { if (_vm.IsRunning && _vm.ActiveLog == _vm.AutoLog) AppendLog(ProgressLogBox, line); };
            _vm.ToolLog.Appended += line => { AppendLog(ToolLogBox, line); if (_vm.IsRunning && _vm.ActiveLog == _vm.ToolLog) AppendLog(ProgressLogBox, line); };
            _vm.OperationStarted += () => ProgressLogBox.Clear();
            _vm.OperationFinished += OnOperationFinished;
            _vm.PropertyChanged += (s, e) => { if (e.PropertyName == "OverlayOpen") OnOverlayChanged(); };

            // Journal en direct : il occupe la place restante et s'ouvre sur les dernières lignes.
            _vm.PropertyChanged += (s, e) => { if (e.PropertyName == "View" || e.PropertyName == "ShowProgress" || e.PropertyName == "ProgressJournalOpen") FitProgressLog(); };
            DialogScroll.SizeChanged += (s, e) => FitProgressLog();
            ProgressPanel.SizeChanged += (s, e) => FitProgressLog();
            ProgressLogBox.IsVisibleChanged += (s, e) =>
            {
                if (ProgressLogBox.IsVisible) Dispatcher.BeginInvoke(new Action(() => ProgressLogBox.ScrollToEnd()), DispatcherPriority.Loaded);
            };

            App.Theme.Changed += (s, e) => UpdateThemeIcon();
            UpdateThemeIcon();
            Loaded += OnLoaded;
            SizeChanged += (s, e) => KeepOnScreen();
            // Fenêtre centrale ouverte : elle suit la taille de la colonne (DPI, écran), sans jamais l'agrandir.
            Scroll.SizeChanged += (s, e) => { if (_vm.OverlayOpen) { Overlay.Width = Scroll.ActualWidth; Overlay.Height = Scroll.ActualHeight; } };
            LocationChanged += (s, e) => AdaptToScreen();
            DpiChanged += (s, e) => AdaptToScreen();
            SourceInitialized += (s, e) =>
            {
                if (App.DisplayNumber.HasValue) ScreenLayout.MoveToDisplay(this, App.DisplayNumber.Value);
                AdaptToScreen();
            };
            PreviewKeyDown += OnPreviewKeyDown;
            Closing += OnClosing;
            InfoPopup.Closed += (s, e) => { if (_popAnchor != null && _popAnchor.IsVisible) _popAnchor.Focus(); };
        }

        static void AppendLog(TextBox box, string line)
        {
            box.AppendText(line);
            box.ScrollToEnd();
        }

        /// <summary>
        /// Journal déplié : la fenêtre centrale prend toute la hauteur et le journal la place restante (une seule barre de défilement).
        /// Écran trop petit : le journal garde une hauteur minimale et la fenêtre centrale défile.
        /// </summary>
        void FitProgressLog()
        {
            bool open = _vm.ShowProgress && _vm.ProgressJournalOpen;
            Dialog.VerticalAlignment = open ? VerticalAlignment.Stretch : VerticalAlignment.Center;
            if (!open || !ProgressLogBox.IsVisible || ProgressLogBox.ActualHeight <= 0) return;
            double others = ProgressPanel.ActualHeight - ProgressLogBox.ActualHeight;
            double height = Math.Max(MinLogHeight, Math.Floor(DialogScroll.ActualHeight - others));
            if (Math.Abs(height - ProgressLogBox.Height) < 1) return;
            ProgressLogBox.Height = height;
            Dispatcher.BeginInvoke(new Action(() => ProgressLogBox.ScrollToEnd()), DispatcherPriority.Loaded);
        }

        // ── Écran ─────────────────────────────────────────────────────────────────

        /// <summary>Règle OLDS « petits écrans » : zone de travail de l'écran de la fenêtre ; densité compacte sous 900 DIP.</summary>
        void AdaptToScreen()
        {
            var area = ScreenLayout.WorkArea(this);
            bool compact = area.Height < ScreenLayout.CompactBelowHeight;
            if (_compact != compact) { ScreenLayout.ApplyDensity(compact); _compact = compact; }
            if (App.CapturePath == null) MaxHeight = area.Height;
        }

        /// <summary>Quand un accordéon s'ouvre, la fenêtre grandit : elle reste dans la zone de travail de l'écran.</summary>
        void KeepOnScreen()
        {
            if (!IsLoaded || WindowState != WindowState.Normal || App.CapturePath != null) return;
            var area = ScreenLayout.WorkArea(this);
            if (Top + ActualHeight > area.Bottom) Top = Math.Max(area.Top, area.Bottom - ActualHeight);
            if (Left + ActualWidth > area.Right) Left = Math.Max(area.Left, area.Right - ActualWidth);
        }

        async void OnLoaded(object sender, RoutedEventArgs e)
        {
            AdaptToScreen();
            Topmost = true; Activate(); Topmost = false;
            if (App.Preview) Title = "WinMedic — APERÇU SANS ACTION";
            try { await _vm.LoadAsync(); }
            catch (Exception ex) { _vm.AutoLog.Write("Informations système indisponibles : " + ex.Message); }

            if (App.Preview)
            {
                // Après la première mise en page (la fenêtre ajuste sa hauteur à son contenu) : sinon la fenêtre centrale
                // prendrait la hauteur provisoire de la colonne.
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
                if (App.StartView == "journal") _vm.ToolJournalOpen = true;
                if (App.StartView == MainViewModel.ViewReport) { _overlayOpener = StartButton; _vm.OpenReport(_vm.FixtureReport()); }
                if (App.StartView == MainViewModel.ViewAbout) { _overlayOpener = AboutButton; _vm.View = MainViewModel.ViewAbout; }
                if (App.StartView == MainViewModel.ViewProgress) { _overlayOpener = StartButton; _vm.FixtureProgress(); }
                if (App.StartView == "progression-journal") { _overlayOpener = StartButton; _vm.FixtureProgress(); _vm.FixtureProgressLog(); }
            }
            if (App.CapturePath != null) Capture(App.CapturePath);
        }

        /// <summary>Recette : rend la fenêtre telle qu'affichée (DPI réel) dans un PNG, puis ferme.</summary>
        void Capture(string path)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    var root = (FrameworkElement)Content;
                    root.UpdateLayout();
                    var dpi = VisualTreeHelper.GetDpi(this);
                    var rtb = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY),
                        dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                    rtb.Render(root);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(rtb));
                    using (var fs = System.IO.File.Create(path)) enc.Save(fs);
                }
                catch (Exception ex) { Console.Error.WriteLine(ex); }
                finally { Close(); }
            }), DispatcherPriority.ApplicationIdle);
        }

        // ── Clavier et fermeture ──────────────────────────────────────────────────

        void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            if (InfoPopup.IsOpen) { InfoPopup.IsOpen = false; e.Handled = true; return; }
            if (ThemePopup.IsOpen) { ThemePopup.IsOpen = false; e.Handled = true; return; }
            if (_vm.OverlayOpen) { _vm.CloseOverlay(); e.Handled = true; }
        }

        void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_vm.IsRunning)
            {
                var r = MessageBox.Show(this, "Une opération est en cours.\n\nFermer WinMedic arrête la commande en cours (CHKDSK, DISM ou SFC). Forcer la fermeture ?",
                    "WinMedic — opération en cours", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (r != MessageBoxResult.Yes) { e.Cancel = true; return; }
            }
            _vm.Shutdown();
        }

        // ── Opérations ────────────────────────────────────────────────────────────

        bool PreviewBlocked(FrameworkElement anchor)
        {
            if (!App.Preview) return false;
            ShowPopover(anchor, "Mode aperçu\nAucune commande de diagnostic ou de réparation n'est exécutée. Lancez WinMedic en mode réel uniquement sur un poste autorisé.");
            return true;
        }

        void Start_Click(object sender, RoutedEventArgs e)
        {
            if (PreviewBlocked(StartButton)) return;
            var r = MessageBox.Show(this,
                "La séquence exécute de véritables diagnostics et réparations de Windows :\n\n" +
                "1. point de restauration Windows (la protection du système est activée sur " + Environment.GetEnvironmentVariable("SystemDrive") + " si elle est coupée) ;\n" +
                "2. CHKDSK (lecture seule) ;\n3. DISM ScanHealth puis RestoreHealth ;\n4. SFC ;\n5. nettoyage WinSxS.\n\nContinuer ?",
                "Confirmer la réparation complète", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (r != MessageBoxResult.Yes) return;
            _overlayOpener = StartButton;
            _vm.StartSequence();
        }

        void Tool_Click(object sender, RoutedEventArgs e)
        {
            var b = (Button)sender;
            var item = (ToolItem)b.DataContext;
            if (PreviewBlocked(b)) return;
            var def = item.Definition;
            if (def.ConfirmMessage != null)
            {
                var r = MessageBox.Show(this, def.ConfirmMessage, def.ConfirmTitle, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (r != MessageBoxResult.Yes) return;
            }
            _overlayOpener = b;
            _vm.StartTool(def);
        }

        void Stop_Click(object sender, RoutedEventArgs e) { _vm.RequestStop(); }

        void ShowProgress_Click(object sender, RoutedEventArgs e) { _overlayOpener = (FrameworkElement)sender; _vm.OpenProgress(); }

        /// <summary>Rapport de fin ouvert automatiquement dans la fenêtre centrale.</summary>
        void OnOperationFinished(ReportVm report)
        {
            _vm.OpenReport(report);
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }

        void LastAutoReport_Click(object sender, RoutedEventArgs e) { _overlayOpener = (FrameworkElement)sender; _vm.OpenReport(_vm.LastAutoReport); }
        void LastToolReport_Click(object sender, RoutedEventArgs e) { _overlayOpener = (FrameworkElement)sender; _vm.OpenReport(_vm.LastToolReport); }

        void BrowseIso_Click(object sender, RoutedEventArgs e)
        {
            var fd = new OpenFileDialog { Filter = "Image Windows (*.iso)|*.iso", Title = "Sélectionner une image ISO de Windows" };
            if (fd.ShowDialog(this) == true)
            {
                _vm.IsoPath = fd.FileName;
                _vm.UseIso = true;
                _vm.AutoLog.Write("ISO sélectionnée : " + fd.FileName);
            }
        }

        // ── Export portable (dossier reports à côté de l'exe, aucun repli sur le poste) ──

        void Export(FrameworkElement anchor, string prefix, string content, string what)
        {
            if (PreviewBlocked(anchor)) return;
            try
            {
                var path = PortableExport.Write(App.AppDirectory, prefix, content);
                ShowPopover(anchor, what + " exporté\n" + path);
            }
            catch (Exception ex)
            {
                ShowPopover(anchor, "Export impossible\nVérifier que la clé est accessible en écriture.\n\n" + ex.Message);
            }
        }

        void ExportToolLog_Click(object sender, RoutedEventArgs e) { Export((FrameworkElement)sender, "winmedic_journal", _vm.ToolLog.Text, "Journal"); }
        void ExportReport_Click(object sender, RoutedEventArgs e)
        {
            if (_vm.ShownReport == null) return;
            if (_vm.ShownReport.Fixture) { ShowPopover(ExportReport, "Exemple fictif\nCe rapport d'aperçu n'est pas exportable."); return; }
            Export(ExportReport, "winmedic_rapport", _vm.ShownReport.Report.Text, "Rapport");
        }

        // ── Fenêtre centrale ──────────────────────────────────────────────────────

        void About_Click(object sender, RoutedEventArgs e) { _overlayOpener = AboutButton; _vm.View = MainViewModel.ViewAbout; }
        void DialogClose_Click(object sender, RoutedEventArgs e) { _vm.CloseOverlay(); }
        void Backdrop_MouseDown(object sender, MouseButtonEventArgs e) { _vm.CloseOverlay(); e.Handled = true; }

        /// <summary>À l'ouverture, le focus va sur Fermer ; à la fermeture, il revient à ce qui a ouvert la fenêtre.</summary>
        void OnOverlayChanged()
        {
            if (_vm.OverlayOpen)
            {
                // Même taille que la colonne principale, mesurée maintenant : la fenêtre centrale n'agrandit jamais la fenêtre.
                Overlay.Width = Scroll.ActualWidth;
                Overlay.Height = Scroll.ActualHeight;
                Overlay.Visibility = Visibility.Visible;
            }
            else Overlay.Visibility = Visibility.Collapsed;
            if (App.CapturePath != null) return;
            if (_vm.OverlayOpen) Dispatcher.BeginInvoke(new Action(() => DialogClose.Focus()), DispatcherPriority.Input);
            else
            {
                var back = _overlayOpener;
                if (back != null && back.IsVisible && back.IsEnabled) back.Focus();
                _overlayOpener = null;
            }
        }

        void Repo_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo(MainViewModel.RepoUrl) { UseShellExecute = true }); }
            catch (Exception ex) { ShowPopover((FrameworkElement)sender, "Ouverture impossible\n" + ex.Message); }
        }

        // ── Popover d'explication ─────────────────────────────────────────────────

        void Info_Click(object sender, RoutedEventArgs e)
        {
            var el = sender as FrameworkElement;
            var text = el == null ? null : Info.GetText(el);
            if (!string.IsNullOrEmpty(text)) ShowPopover(el, text);
        }

        /// <summary>1re ligne = titre, le reste = texte.</summary>
        void ShowPopover(FrameworkElement anchor, string text)
        {
            var lines = text.Replace("\r", "").Split('\n').ToList();
            PopTitle.Text = lines[0].Trim();
            PopBody.Text = string.Join("\n", lines.Skip(1).SkipWhile(l => l.Trim().Length == 0));
            _popAnchor = anchor;
            InfoPopup.PlacementTarget = anchor;
            InfoPopup.IsOpen = true;
            PopClose.Focus();
        }

        void PopClose_Click(object sender, RoutedEventArgs e) { InfoPopup.IsOpen = false; }

        // ── Apparence ─────────────────────────────────────────────────────────────

        void UpdateThemeIcon()
        {
            // Soleil en sombre (passer au clair), lune en clair (passer au sombre)
            bool dark = App.Theme.Effective == "Dark";
            ThemeIcon.SetResourceReference(System.Windows.Shapes.Path.DataProperty, dark ? "icon.Sun" : "icon.Moon");
            var label = dark ? "Passer au thème clair" : "Passer au thème sombre";
            ThemeToggle.ToolTip = label;
            AutomationPropertiesHelper.SetName(ThemeToggle, label);
            var choice = "Apparence : " + ThemeManager.Label(App.Theme.Choice) + ". Choisir clair, sombre ou système.";
            ThemeOptions.ToolTip = choice;
            AutomationPropertiesHelper.SetName(ThemeOptions, choice);
        }

        void ThemeToggle_Click(object sender, RoutedEventArgs e)
        {
            ApplyTheme(App.Theme.Effective == "Dark" ? ThemeChoice.Light : ThemeChoice.Dark, ThemeToggle);
        }

        void ThemeOptions_Click(object sender, RoutedEventArgs e)
        {
            // Le choix actif est marqué en toutes lettres, pas seulement par la couleur
            while (ThemeChoices.Children.Count > 1) ThemeChoices.Children.RemoveAt(1);
            Button selected = null;
            foreach (var c in new[] { ThemeChoice.Light, ThemeChoice.Dark, ThemeChoice.System })
            {
                bool active = c == App.Theme.Choice;
                var b = new Button
                {
                    Content = ThemeManager.Label(c) + (active ? " (actif)" : ""),
                    Style = (Style)FindResource(active ? "Button.Secondary" : "Button.Tertiary"),
                    Margin = new Thickness(0, 0, 0, 8),
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Tag = c,
                };
                b.Click += (s, a) => { ThemePopup.IsOpen = false; ApplyTheme((ThemeChoice)((Button)s).Tag, ThemeOptions); };
                ThemeChoices.Children.Add(b);
                if (active) selected = b;
            }
            var cancel = new Button { Content = "Annuler", Style = (Style)FindResource("Button.Tertiary"), HorizontalContentAlignment = HorizontalAlignment.Left };
            cancel.Click += (s, a) => ThemePopup.IsOpen = false;
            ThemeChoices.Children.Add(cancel);
            ThemePopup.IsOpen = true;
            if (selected != null) selected.Focus();
        }

        void ApplyTheme(ThemeChoice choice, FrameworkElement anchor)
        {
            // Préférence écrite seulement hors aperçu (l'aperçu ne modifie rien sur la clé)
            var error = App.Theme.Apply(choice, !App.Preview);
            if (error != null) ShowPopover(anchor, error);
        }

        // ── Barre de titre ────────────────────────────────────────────────────────
        void Minimize_Click(object sender, RoutedEventArgs e) { WindowState = WindowState.Minimized; }
        void Close_Click(object sender, RoutedEventArgs e) { Close(); }
    }

    static class AutomationPropertiesHelper
    {
        public static void SetName(DependencyObject o, string name) { System.Windows.Automation.AutomationProperties.SetName(o, name); }
    }
}
