using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using WF = System.Windows.Forms;

namespace PerchSetup;

sealed partial class SetupWindow : Window
{
    readonly InstallOptions options = new();
    readonly string? uninstallDir;
    bool busy;

    SetupWindow()
    {
        InitializeComponent();
        var icon = BitmapDecoder.Create(new Uri("pack://application:,,,/PerchSetup;component/perch.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        Logo.Source = icon.Frames.OrderByDescending(f => f.PixelWidth).First();
        SourceInitialized += (_, _) => { int on = 1; DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20 /* dark title bar */, ref on, 4); };
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public SetupWindow(InstallOptions o) : this()
    {
        options = o;
        bool update = Engine.InstalledDir != null;
        WelcomeTitle.Text = update ? $"Update Perch to {Engine.Version}" : "Install Perch";
        WelcomeText.Text = update
            ? "Your widgets, notes and settings stay as they are."
            : $"Live widgets for your desktop: clock, weather, music, system stats and more. Version {Engine.Version}.";
        Browse.Visibility = update ? Visibility.Collapsed : Visibility.Visible;
        DirText.Text = o.Dir;
        DesktopBox.IsChecked = o.Desktop;
        Show(WelcomePage, NextButton);
    }

    public SetupWindow(string uninstallDir) : this()
    {
        this.uninstallDir = uninstallDir;
        Title = "Uninstall Perch";
        Show(RemovePage, null);
    }

    void Show(UIElement page, UIElement? focus)
    {
        foreach (var p in new UIElement[] { WelcomePage, StartupPage, WorkPage, RemovePage, DonePage })
            p.Visibility = p == page ? Visibility.Visible : Visibility.Collapsed;
        if (focus != null) Dispatcher.BeginInvoke(new Action(() => focus.Focus()));
    }

    void OnBrowse(object sender, RoutedEventArgs e)
    {
        using var d = new WF.FolderBrowserDialog { Description = "Choose where to put the Perch folder" };
        if (d.ShowDialog() != WF.DialogResult.OK) return;
        var dir = d.SelectedPath;
        if (!Path.GetFileName(dir.TrimEnd('\\')).Equals("Perch", StringComparison.OrdinalIgnoreCase)) dir = Path.Combine(dir, "Perch");
        if (Engine.FolderProblem(dir) is string problem) { MessageBox.Show(this, problem, Title, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        options.Dir = dir;
        DirText.Text = dir;
    }

    void OnNext(object sender, RoutedEventArgs e) => Show(StartupPage, null);
    void OnBack(object sender, RoutedEventArgs e) => Show(WelcomePage, NextButton);
    void OnStartupYes(object sender, RoutedEventArgs e) => Install(true);
    void OnStartupNo(object sender, RoutedEventArgs e) => Install(false);

    async void Install(bool startup)
    {
        options.Startup = startup;
        options.Desktop = DesktopBox.IsChecked == true;
        var error = await Work("Installing Perch…", report => Engine.Install(options, report));
        if (error != null) { Finish("Perch wasn't installed", error); return; }
        LaunchBox.Visibility = Visibility.Visible;
        Finish("Perch is ready", (startup ? "It will start each time you sign in." : "Open it any time from the Start menu.") +
            " Right-click a widget or the tray icon to change looks and themes, and click the Weather widget to set your city.");
    }

    async void OnUninstall(object sender, RoutedEventArgs e)
    {
        bool deleteData = DeleteDataBox.IsChecked == true;
        var error = await Work("Removing Perch…", _ => Engine.Uninstall(uninstallDir!, deleteData));
        if (error != null) Finish("Perch wasn't fully removed", error);
        else Finish("Perch was removed", deleteData ? "Your widgets, notes and settings were deleted too." : $"Your widgets, notes and settings are still in {Engine.DataDir}.");
    }

    /// <summary>Runs off the UI thread; returns an error message, or null.</summary>
    async Task<string?> Work(string title, Action<Action<double>> job)
    {
        WorkTitle.Text = title;
        Progress.IsIndeterminate = uninstallDir != null;
        Show(WorkPage, null);
        busy = true;
        IProgress<double> progress = new Progress<double>(v => Progress.Value = v);
        try { await Task.Run(() => job(progress.Report)); return null; }
        catch (Exception ex) { return ex.Message; }
        finally { busy = false; }
    }

    void Finish(string title, string text)
    {
        DoneTitle.Text = title;
        DoneText.Text = text;
        Show(DonePage, FinishButton);
    }

    void OnFinish(object sender, RoutedEventArgs e)
    {
        if (LaunchBox.Visibility == Visibility.Visible && LaunchBox.IsChecked == true)
        {
            try { Process.Start(new ProcessStartInfo(Path.Combine(options.Dir, "Perch.exe")) { UseShellExecute = true, WorkingDirectory = options.Dir })?.Dispose(); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning); }
        }
        Close();
    }

    void OnClose(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (busy) e.Cancel = true; // don't leave a half-copied install behind
        base.OnClosing(e);
    }
}
