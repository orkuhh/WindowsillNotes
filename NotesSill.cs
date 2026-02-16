using System.ComponentModel.Composition;
using System;
using System.Collections.ObjectModel;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

using WindowsillNotes.Data;
using WindowsillNotes.UI;
using WindowSill.API;

namespace WindowsillNotes;

[Export(typeof(ISill))]
[Name("WindowsillNotes")]
[Priority(Priority.High)]
[SupportMultipleMonitors(showOnEveryMonitorsByDefault: true)]
public sealed class NotesSill
    : ISillActivatedByDefault,
    ISillListView
{
    private readonly NotesView _notesView;
    private readonly SillSettingsView[] _settingsViews;
    private readonly ObservableCollection<SillListViewItem> _viewList = [];

    public ObservableCollection<SillListViewItem> ViewList => _viewList;

    public SillView PlaceholderView => null;

    [ImportingConstructor]
    public NotesSill(IPluginInfo pluginInfo, ISettingsProvider settingsProvider)
    {
        string databasePath = System.IO.Path.Combine(pluginInfo.GetPluginDataFolder(), "notes.db");
        var repository = new NotesRepository(databasePath);
        var settings = new NotesSettings(settingsProvider);

        NotesView? notesView = null;
        ThreadHelper.RunOnUIThreadAsync(() =>
        {
            notesView = new NotesView(repository, settings);

            var popupContent = new SillPopupContent
            {
                Content = notesView,
                MinWidth = 960,
                MinHeight = 640,
            };
            var notesItem = new SillListViewPopupItem("Notes", null, popupContent);
            _viewList.Add(notesItem);
        }).CompleteOnCurrentThread();

        _notesView = notesView ?? throw new InvalidOperationException("Unable to initialize notes view.");

        _settingsViews =
        [
            new SillSettingsView(
                "General",
                new Lazy<FrameworkElement>(() => new NotesSettingsView(settings))),
        ];
    }

    public string DisplayName => "Notes";

    public SillSettingsView[]? SettingsViews => _settingsViews;

    public IconElement CreateIcon()
        => new PathIcon();

    public ValueTask OnActivatedAsync()
        => ValueTask.CompletedTask;

    public ValueTask OnDeactivatedAsync()
        => ValueTask.CompletedTask;
}
