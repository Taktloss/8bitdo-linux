using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using EightBitDo.Devices;
using EightBitDo.Devices.Pro3;
using EightBitDo.Gui.ViewModels;

namespace EightBitDo.Gui.Views;

public partial class MainWindow : Window
{
    private static readonly FilePickerFileType JsonType = new("Profil (JSON)") { Patterns = ["*.json"] };

    public MainWindow()
    {
        InitializeComponent();
        // narrower sidebar, gutters and picker on small windows so the pages keep their room
        SizeChanged += (_, e) => Classes.Set("compact", e.NewSize.Width < 1120);
        Closing += OnClosing;
        Closed += (_, _) => (DataContext as MainWindowViewModel)?.OnExit();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainWindowViewModel vm) vm.Firmware.Confirm = vm.Confirm = Confirm;
        };
    }

    private bool _mayClose, _asking;

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_mayClose || DataContext is not MainWindowViewModel vm) return;
        e.Cancel = true;
        if (_asking) return;
        _asking = true;
        try { _mayClose = await vm.PrepareCloseAsync(ask: e.CloseReason != WindowCloseReason.OSShutdown); }
        catch (Exception ex) { vm.Status = "Beenden fehlgeschlagen: " + ex.Message; }
        finally { _asking = false; }
        if (_mayClose) Close();
    }

    private MainWindowViewModel Vm => (MainWindowViewModel)DataContext!;

    private async void OnReportPad(object? sender, RoutedEventArgs e)
    {
        if (Vm.OtherPad is { } pad) await Launcher.LaunchUriAsync(new Uri(pad.IssueUrl()));
    }

    /// <summary>Collect → save where the user wants → open the GitHub form. The user attaches the file; nothing is uploaded here.</summary>
    internal async void OnDiagnose(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (Vm.Busy || !await Confirm("Diagnose-Datei erstellen",
                    "Damit hilfst du, weitere 8BitDo-Controller zu unterstützen. Das Programm liest nur und schreibt nichts auf den Controller.\n\n" +
                    Diagnostics.Contents + "\n\nDanach öffnet sich ein GitHub-Formular im Browser. Zieh die Datei dort hinein und schick es ab.", "Erstellen")) return;
            if (await Vm.CollectDiagnosticsAsync() is not { } diag) return;
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Diagnose-Datei speichern", SuggestedFileName = Diagnostics.FileName,
                FileTypeChoices = [new FilePickerFileType("Diagnose (JSON)") { Patterns = ["*.json"] }], DefaultExtension = "json",
            });
            if (file == null) return;
            await using (var s = await file.OpenWriteAsync())
            await using (var w = new StreamWriter(s))
                await w.WriteAsync(diag.ToJson());
            Vm.Status = $"Gespeichert: {file.Name} – jetzt im Browser in das Formular ziehen";
            await Launcher.LaunchUriAsync(new Uri(diag.IssueUrl()));
        }
        catch (Exception ex)
        {
            Vm.Status = "Diagnose fehlgeschlagen: " + ex.Message;
        }
    }

    private void OnMenuDiagnose(object? sender, RoutedEventArgs e)
    {
        Vm.MenuOpen = false;
        OnDiagnose(sender, e);
    }

    /// <summary>Menu items carry their profile in Tag; select it so the actions act on that slot.</summary>
    private ProfileEditorViewModel? Target(object? sender)
    {
        if ((sender as MenuItem)?.Tag is ProfileEditorViewModel ed) Vm.SelectedProfile = ed;
        return Vm.SelectedProfile;
    }

    private async void OnExport(object? sender, RoutedEventArgs e)
    {
        var ed = Target(sender);
        try
        {
            if (await ChooseParts($"{ed?.Number} exportieren", "Was soll in die Datei?", Pro3Parts.All, "Exportieren") is not { } parts) return;
            var json = Vm.ExportSelected(parts);
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Profil als JSON speichern",
                SuggestedFileName = (string.IsNullOrWhiteSpace(ed?.Name) ? "profil" : ed!.Name) + ".json",
                FileTypeChoices = [JsonType],
                DefaultExtension = "json",
            });
            if (file == null) return;
            await using var s = await file.OpenWriteAsync();
            await using var w = new StreamWriter(s);
            await w.WriteAsync(json);
            Vm.Status = $"Gespeichert: {file.Name}";
        }
        catch (Exception ex)
        {
            Vm.Status = "Export fehlgeschlagen: " + ex.Message;
        }
    }

    private async void OnImport(object? sender, RoutedEventArgs e)
    {
        Target(sender);
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Profil (JSON) laden", FileTypeFilter = [JsonType], AllowMultiple = false,
            });
            if (files.Count == 0) return;
            await using var s = await files[0].OpenReadAsync();
            using var r = new StreamReader(s);
            var json = await r.ReadToEndAsync();
            var inFile = Pro3ProfileJson.PartsIn(json);
            if (inFile == Pro3Parts.None) { Vm.Status = $"„{files[0].Name}“ enthält nichts, was sich übernehmen lässt"; return; }
            if (await ChooseParts($"„{files[0].Name}“ in {Vm.SelectedProfile?.Number} übernehmen",
                    "Nur die angehakten Teile ersetzen das Profil, der Rest bleibt. Ausgegraut: nicht in der Datei.",
                    inFile, "Übernehmen") is not { } parts) return;
            Vm.ImportIntoSelected(json, files[0].Name, parts);
        }
        catch (Exception ex)
        {
            Vm.Status = "Import fehlgeschlagen: " + ex.Message;
        }
    }

    private async void OnDelete(object? sender, RoutedEventArgs e)
    {
        if (Target(sender) is not { } ed) return;
        var ok = await Confirm($"{ed.Number} („{ed.DisplayName}“) auf dem Controller löschen?",
            "Belegung, Makros und alle Einstellungen dieses Profils werden auf Standard gesetzt. " +
            "Vorher wird automatisch ein Backup angelegt.");
        if (ok && Vm.DeleteProfileCommand.CanExecute(ed)) await Vm.DeleteProfileCommand.ExecuteAsync(ed);
    }

    private static readonly (Pro3Parts Part, string Label)[] PartLabels =
    [
        (Pro3Parts.Mapping, "Tastenbelegung"),
        (Pro3Parts.Macros, "Makros"),
        (Pro3Parts.Sticks, "Sticks (Totzone, Reichweite)"),
        (Pro3Parts.Triggers, "Trigger (Start, Voll ab)"),
        (Pro3Parts.Vibration, "Vibration"),
        (Pro3Parts.Special, "Spezialfunktionen (Tauschen, Invertieren …)"),
        (Pro3Parts.Name, "Profilname"),
    ];

    /// <summary>Checkbox list of profile parts; parts outside <paramref name="available"/> are greyed out.</summary>
    private async Task<Pro3Parts?> ChooseParts(string title, string text, Pro3Parts available, string action)
    {
        Pro3Parts? result = null;
        var dlg = new Window
        {
            Title = title, Width = 420, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var boxes = PartLabels.Select(p => (p.Part, Box: new CheckBox
        {
            Content = p.Label, IsChecked = (available & p.Part) != 0, IsEnabled = (available & p.Part) != 0,
        })).ToList();
        var ok = new Button { Content = action, Classes = { "accent" } };
        var cancel = new Button { Content = "Abbrechen" };
        void Update() => ok.IsEnabled = boxes.Any(b => b.Box.IsChecked == true);
        foreach (var b in boxes) b.Box.IsCheckedChanged += (_, _) => Update();
        var all = new Button { Content = "Alle", Padding = new(8, 2) };
        var none = new Button { Content = "Keine", Padding = new(8, 2) };
        all.Click += (_, _) => { foreach (var b in boxes) if (b.Box.IsEnabled) b.Box.IsChecked = true; };
        none.Click += (_, _) => { foreach (var b in boxes) b.Box.IsChecked = false; };
        ok.Click += (_, _) =>
        {
            result = boxes.Where(b => b.Box.IsChecked == true).Aggregate(Pro3Parts.None, (acc, b) => acc | b.Part);
            dlg.Close();
        };
        cancel.Click += (_, _) => dlg.Close();
        var list = new StackPanel { Spacing = 2 };
        foreach (var b in boxes) list.Children.Add(b.Box);
        dlg.Content = new StackPanel
        {
            Margin = new(20), Spacing = 12,
            Children =
            {
                new TextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Opacity = 0.8 },
                list,
                new DockPanel
                {
                    Children =
                    {
                        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { all, none } },
                        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } },
                    },
                },
            },
        };
        Update();
        await dlg.ShowDialog(this);
        return result;
    }

    private async Task<bool> Confirm(string title, string text) => await Confirm(title, text, "Löschen");

    private async Task<bool> Confirm(string title, string text, string yesText)
    {
        var result = false;
        var dlg = new Window
        {
            Title = "Bestätigen", Width = 440, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var yes = new Button { Content = yesText, Classes = { "accent" } };
        yes.IsVisible = yesText != "";   // a notice has nothing to agree to
        var no = new Button { Content = yesText != "" ? "Abbrechen" : "OK" };
        yes.Click += (_, _) => { result = true; dlg.Close(); };
        no.Click += (_, _) => dlg.Close();
        dlg.Content = new StackPanel
        {
            Margin = new(20), Spacing = 12,
            Children =
            {
                new TextBlock { Text = title, FontWeight = Avalonia.Media.FontWeight.SemiBold, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new TextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Opacity = 0.8 },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { no, yes } },
            },
        };
        await dlg.ShowDialog(this);
        return result;
    }
}
