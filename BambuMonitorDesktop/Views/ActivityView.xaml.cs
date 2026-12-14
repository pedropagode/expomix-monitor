using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using BambuMonitor.Services;
using Microsoft.Extensions.DependencyInjection;
using Button = System.Windows.Controls.Button;
using MessageBox = System.Windows.MessageBox;
using TextChangedEventArgs = System.Windows.Controls.TextChangedEventArgs;
using UserControl = System.Windows.Controls.UserControl;

namespace BambuMonitor.Views;

public sealed class LogEntry
{
    public string Timestamp { get; init; } = "";
    public string Level { get; init; } = "INFO";
    public string Category { get; init; } = "App";
    public string Message { get; init; } = "";
}

public partial class ActivityView : UserControl
{
    private static readonly Regex Format = new(
        @"^\[(?<at>[^\]]+)\] \[(?<level>[^\]]+)\] \[(?<category>[^\]]+)\](?: \[PID:[^\]]+\])?(?: \[TID:[^\]]+\])? (?<message>.*)$",
        RegexOptions.Compiled);
    private readonly IServiceProvider _services;
    private readonly ChangeJournal _journal;
    private List<RecordedChange> _changes = [];
    private List<LogEntry> _events = [];
    public IReadOnlyList<RecordedChange> Changes { get; private set; } = [];
    public IReadOnlyList<LogEntry> Events { get; private set; } = [];

    public ActivityView(IServiceProvider services)
    {
        _services = services;
        _journal = services.GetRequiredService<ChangeJournal>();
        InitializeComponent();
        Loaded += (_, _) => Refresh();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => Refresh();

    private void Refresh()
    {
        _changes = _journal.Recent();
        var dir = _services.GetRequiredService<LoggingService>().LogDirectory;
        _events = Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, "*.log").OrderByDescending(File.GetLastWriteTimeUtc)
                .SelectMany(ReadRecentLines).Take(2500).Select(Parse).ToList()
            : [];
        Filter();
        Feedback.Text = $"{_changes.Count} alterações reversíveis ou desfeitas";
    }

    private static IEnumerable<string> ReadRecentLines(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(file);
            var lines = new Queue<string>(2500);
            while (reader.ReadLine() is { } line)
            {
                if (lines.Count == 2500) lines.Dequeue();
                lines.Enqueue(line);
            }
            return lines.Reverse();
        }
        catch (IOException) { return []; }
    }

    private static LogEntry Parse(string line)
    {
        var match = Format.Match(line);
        if (!match.Success) return new LogEntry { Timestamp = "", Category = "Registro", Message = line };
        return new LogEntry
        {
            Timestamp = match.Groups["at"].Value, Level = match.Groups["level"].Value,
            Category = match.Groups["category"].Value, Message = match.Groups["message"].Value
        };
    }

    private void Search_Changed(object sender, TextChangedEventArgs e) { if (IsLoaded) Filter(); }

    private void Filter()
    {
        var query = Search.Text.Trim();
        bool Match(string value) => value.Contains(query, StringComparison.CurrentCultureIgnoreCase);
        Changes = _changes.Where(x => Match($"{x.At} {x.Actor} {x.Action}")).ToList();
        Events = _events.Where(x => Match($"{x.Timestamp} {x.Level} {x.Category} {x.Message}")).ToList();
        DataContext = null;
        DataContext = this;
    }

    private async void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: RecordedChange entry } ||
            App.Accounts?.AllowAdmin("desfazer alterações no registro") != true) return;
        if (MessageBox.Show($"Desfazer “{entry.Action}” de {entry.Actor}?",
                "Desfazer alteração", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            var targets = _journal.Undo(entry.Id);
            var store = _services.GetRequiredService<AppWorkspaceStore>();
            if (targets.Contains("main")) store.ReloadSettingsFromDatabase();
            if (targets.Contains("store:projects")) _services.GetRequiredService<ProjectTrackingService>().ReloadFromDatabase();
            if (targets.Contains("store:component-health")) _services.GetRequiredService<ComponentHealthService>().ReloadFromDatabase();
            if (targets.Contains("store:printer-filaments-v1")) _services.GetRequiredService<PrinterFilamentAssignments>().ReloadFromDatabase();
            if (targets.Contains("store:local-accounts-v1")) App.Accounts.ReloadFromDatabase();
            foreach (var target in targets.Where(t => t.StartsWith("Printers:", StringComparison.Ordinal)))
                await store.ReloadPrinterAsync(target["Printers:".Length..]);
            store.ReloadAllCollections(preservePrinters: true);
            Refresh();
            Feedback.Text = "Alteração desfeita.";
        }
        catch (InvalidOperationException ex) { Feedback.Text = ex.Message; }
    }
}