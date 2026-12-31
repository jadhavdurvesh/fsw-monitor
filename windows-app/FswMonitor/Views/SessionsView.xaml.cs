using System.Diagnostics;
using System.Globalization;
using FswMonitor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace FswMonitor.Views;

public sealed class SessionItem
{
    public string Path { get; init; } = "";
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";

    public static SessionItem From(FileInfo f)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(f.Name);
        string title = name;
        if (name.StartsWith("FSW_") && DateTime.TryParseExact(name.Substring(4), "yyyyMMdd_HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            title = dt.ToString("dd MMM yyyy · HH:mm:ss");
        return new SessionItem { Path = f.FullName, Title = title, Subtitle = $"{f.Name}  ·  {f.Length / 1024.0:F0} KB" };
    }
}

public sealed partial class SessionsView : UserControl
{
    readonly AppState S = AppState.I;
    readonly List<SessionItem> _items = new();
    bool _loading;

    public SessionsView()
    {
        InitializeComponent();
        _loading = true;
        AutoSaveSwitch.IsOn = S.Settings.AutoSave;
        _loading = false;
        S.SessionSaved += Reload;
        Reload();
    }

    SessionItem? Selected => FileList.SelectedItem as SessionItem;

    public void Reload()
    {
        var keep = Selected?.Path;
        _items.Clear();
        try { _items.AddRange(SessionStorage.List().Select(SessionItem.From)); } catch { }
        FileList.ItemsSource = null;
        FileList.ItemsSource = _items;
        EmptyText.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (keep != null) FileList.SelectedItem = _items.FirstOrDefault(i => i.Path == keep);
        if (Selected == null) { Detail.Visibility = Visibility.Collapsed; PickText.Visibility = Visibility.Visible; }
    }

    void OnFileSelected(object sender, SelectionChangedEventArgs e)
    {
        var item = Selected;
        if (item == null) return;
        Detail.Visibility = Visibility.Visible;
        PickText.Visibility = Visibility.Collapsed;
        DetailTitle.Text = item.Title;
        DetailFile.Text = item.Path;

        var lines = new List<string>();
        try
        {
            var l = SessionStorage.Load(item.Path);
            if (l.Count == 0) lines.Add("Empty or unreadable file.");
            else
            {
                double dur = l[l.Count - 1].T - l[0].T;
                lines.Add($"Duration: {Ui.Time(dur)}   ·   {l.Count} samples");
                void Peak(string label, string unit, Func<Sample, double> sel, int d)
                {
                    var st = Analysis.Compute(l, 0, sel);
                    if (st.N > 0) lines.Add($"{label}: max {Ui.F(st.Max, d)} {unit} at {Ui.Time(st.PeakAt)}   ·   mean {Ui.F(st.Mean, d)} {unit}");
                }
                Peak("Temperature 1", "°C", s => s.T1, 1);
                Peak("Temperature 2", "°C", s => s.T2, 1);
                Peak("Force", "N", s => s.Force, 1);
                Peak("Vibration", "m/s²", s => s.Vib, 2);
            }
        }
        catch (Exception ex) { lines.Add("Could not read file: " + ex.Message); }
        SummaryList.ItemsSource = lines;
    }

    void OnReview(object sender, RoutedEventArgs e)
    {
        if (Selected == null) return;
        S.LoadReview(Selected.Path);
        MainWindow.Instance.NavigateTo("Analysis");
    }

    async void OnSaveCopy(object sender, RoutedEventArgs e)
    {
        var item = Selected;
        if (item == null) return;
        var picker = new FileSavePicker { SuggestedFileName = System.IO.Path.GetFileNameWithoutExtension(item.Path) };
        picker.FileTypeChoices.Add("CSV file", new List<string> { ".csv" });
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(MainWindow.Instance));
        var file = await picker.PickSaveFileAsync();
        if (file != null) File.Copy(item.Path, file.Path, true);
    }


    async void OnExportReport(object sender, RoutedEventArgs e)
    {
        var item = Selected; if (item == null) return;
        try
        {
            var samples = SessionStorage.Load(item.Path);
            var meta = SessionStorage.LoadMetadata(item.Path);
            var report = SessionExport.BuildReport(item.Path, samples, meta);
            var picker = new FileSavePicker { SuggestedFileName = System.IO.Path.GetFileNameWithoutExtension(item.Path) + "_report" };
            picker.FileTypeChoices.Add("HTML report", new List<string> { ".html" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(MainWindow.Instance));
            var file = await picker.PickSaveFileAsync();
            if (file != null) await File.WriteAllTextAsync(file.Path, report, new System.Text.UTF8Encoding(true));
        }
        catch (Exception ex) { S.Log("Report export failed: " + ex.Message, Ui.Red); }
    }

    async void OnExportGraphs(object sender, RoutedEventArgs e)
    {
        var item = Selected; if (item == null) return;
        try
        {
            var samples = SessionStorage.Load(item.Path);
            var meta = SessionStorage.LoadMetadata(item.Path);
            var temp = System.IO.Path.Combine(Storage.SessionsDir, System.IO.Path.GetFileNameWithoutExtension(item.Path) + "_graphs.zip");
            SessionExport.WriteArtifacts(item.Path, samples, meta);
            var picker = new FileSavePicker { SuggestedFileName = System.IO.Path.GetFileNameWithoutExtension(item.Path) + "_graphs" };
            picker.FileTypeChoices.Add("SVG graph bundle (ZIP)", new List<string> { ".zip" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(MainWindow.Instance));
            var file = await picker.PickSaveFileAsync();
            if (file != null) File.Copy(temp, file.Path, true);
        }
        catch (Exception ex) { S.Log("Graph export failed: " + ex.Message, Ui.Red); }
    }

    async void OnDelete(object sender, RoutedEventArgs e)
    {
        var item = Selected;
        if (item == null) return;
        var dlg = new ContentDialog
        {
            Title = "Delete this session?",
            Content = item.Title + "\nThis cannot be undone.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await dlg.ShowAsync() == ContentDialogResult.Primary)
        {
            try { File.Delete(item.Path); } catch { }
            Reload();
        }
    }

    void OnOpenFolder(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Storage.SessionsDir}\"") { UseShellExecute = true });

    void OnAutoSaveToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        S.Settings.AutoSave = AutoSaveSwitch.IsOn;
        S.SaveSettings();
    }
}
