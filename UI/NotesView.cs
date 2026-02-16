using System.Collections.ObjectModel;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

using WindowsillNotes.Data;
using Windows.System;

namespace WindowsillNotes.UI;

internal sealed class NotesView : UserControl
{
    private readonly NotesRepository _repository;
    private readonly NotesSettings _settings;
    private readonly ObservableCollection<ListViewItem> _noteItems = [];
    private readonly Dictionary<long, ListViewItem> _noteItemById = [];

    private readonly TextBox _searchTextBox;
    private readonly Button _newNoteButton;
    private readonly Button _deleteNoteButton;
    private readonly ListView _notesListView;
    private readonly TextBlock _statusTextBlock;
    private readonly TextBox _titleTextBox;
    private readonly TextBox _markdownTextBox;

    private ScrollViewer? _notesScrollViewer;
    private CancellationTokenSource? _searchDebounceCancellation;
    private CancellationTokenSource? _saveDebounceCancellation;
    private CancellationTokenSource? _selectionCancellation;
    private CancellationTokenSource? _reloadCancellation;

    private long? _cursorId;
    private DateTimeOffset? _cursorUpdatedUtc;
    private bool _hasMoreItems = true;
    private bool _isLoadingPage;
    private int _isInitialized;
    private bool _isApplyingEditorState;
    private string _activeSearch = string.Empty;

    public NotesView(NotesRepository repository, NotesSettings settings)
    {
        _repository = repository;
        _settings = settings;

        _searchTextBox = new TextBox
        {
            PlaceholderText = "Search notes",
            Margin = new Thickness(0, 0, 0, 8),
        };
        _searchTextBox.TextChanged += OnSearchTextChanged;

        _newNoteButton = new Button
        {
            Content = "New note",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 0, 4, 8),
        };
        _newNoteButton.Click += OnNewNoteButtonClick;

        _deleteNoteButton = new Button
        {
            Content = "Delete",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(4, 0, 0, 8),
        };
        _deleteNoteButton.Click += OnDeleteNoteButtonClick;

        _notesListView = new ListView
        {
            ItemsSource = _noteItems,
            SelectionMode = ListViewSelectionMode.Single,
            IsItemClickEnabled = false,
        };
        _notesListView.SelectionChanged += OnNotesSelectionChanged;
        _notesListView.Loaded += OnNotesListLoaded;
        _notesListView.KeyDown += OnNotesListKeyDown;

        _statusTextBlock = new TextBlock
        {
            Text = "Loading notes...",
            Margin = new Thickness(0, 8, 0, 0),
            Opacity = 0.8,
            TextWrapping = TextWrapping.WrapWholeWords,
        };

        _titleTextBox = new TextBox
        {
            PlaceholderText = "Title",
            Margin = new Thickness(0, 0, 0, 8),
        };
        _titleTextBox.TextChanged += OnEditorTextChanged;

        _markdownTextBox = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            PlaceholderText = "Write markdown notes here...",
            MinHeight = 200,
        };
        ScrollViewer.SetVerticalScrollBarVisibility(_markdownTextBox, ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(_markdownTextBox, ScrollBarVisibility.Auto);
        _markdownTextBox.TextChanged += OnEditorTextChanged;

        RegisterKeyboardShortcuts();

        SetEditorEnabled(false);

        var commandPanel = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            },
        };

        Grid.SetColumn(_newNoteButton, 0);
        Grid.SetColumn(_deleteNoteButton, 1);
        commandPanel.Children.Add(_newNoteButton);
        commandPanel.Children.Add(_deleteNoteButton);

        var leftPanel = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) },
                new RowDefinition { Height = GridLength.Auto },
            },
        };

        Grid.SetRow(_searchTextBox, 0);
        Grid.SetRow(commandPanel, 1);
        Grid.SetRow(_notesListView, 2);
        Grid.SetRow(_statusTextBlock, 3);

        leftPanel.Children.Add(_searchTextBox);
        leftPanel.Children.Add(commandPanel);
        leftPanel.Children.Add(_notesListView);
        leftPanel.Children.Add(_statusTextBlock);

        var editorPanel = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) },
            },
        };

        Grid.SetRow(_titleTextBox, 0);
        Grid.SetRow(_markdownTextBox, 1);

        editorPanel.Children.Add(_titleTextBox);
        editorPanel.Children.Add(_markdownTextBox);

        var separator = new Border
        {
            Width = 1,
            Margin = new Thickness(12, 0, 12, 0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Gray) { Opacity = 0.25 },
        };

        var rootGrid = new Grid
        {
            Margin = new Thickness(12),
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(300) },
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            },
        };

        Grid.SetColumn(leftPanel, 0);
        Grid.SetColumn(separator, 1);
        Grid.SetColumn(editorPanel, 2);

        rootGrid.Children.Add(leftPanel);
        rootGrid.Children.Add(separator);
        rootGrid.Children.Add(editorPanel);

        Content = rootGrid;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public ValueTask OnActivatedAsync()
        => ValueTask.CompletedTask;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (Interlocked.Exchange(ref _isInitialized, 1) == 1)
        {
            return;
        }

        await ReloadFromStartAsync(CancellationToken.None);

        if (_noteItems.Count == 0)
        {
            await CreateNewNoteAsync();
            return;
        }

        if (_notesListView.SelectedItem is null)
        {
            _notesListView.SelectedIndex = 0;
        }
    }

    private async void OnNewNoteButtonClick(object sender, RoutedEventArgs e)
    {
        await CreateNewNoteAsync();
    }

    private async void OnDeleteNoteButtonClick(object sender, RoutedEventArgs e)
    {
        await DeleteSelectedNoteAsync();
    }

    private void OnNotesListLoaded(object sender, RoutedEventArgs e)
    {
        if (_notesScrollViewer is not null)
        {
            return;
        }

        _notesScrollViewer = FindDescendant<ScrollViewer>(_notesListView);
        if (_notesScrollViewer is not null)
        {
            _notesScrollViewer.ViewChanged += OnNotesViewChanged;
        }
    }

    private async void OnNotesListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Delete)
        {
            return;
        }

        e.Handled = true;
        await DeleteSelectedNoteAsync();
    }

    private void RegisterKeyboardShortcuts()
    {
        var newNoteAccelerator = new KeyboardAccelerator
        {
            Key = VirtualKey.N,
            Modifiers = VirtualKeyModifiers.Control,
        };
        newNoteAccelerator.Invoked += OnNewNoteShortcutInvoked;
        KeyboardAccelerators.Add(newNoteAccelerator);

        var focusSearchAccelerator = new KeyboardAccelerator
        {
            Key = VirtualKey.F,
            Modifiers = VirtualKeyModifiers.Control,
        };
        focusSearchAccelerator.Invoked += OnFocusSearchShortcutInvoked;
        KeyboardAccelerators.Add(focusSearchAccelerator);

        var saveAccelerator = new KeyboardAccelerator
        {
            Key = VirtualKey.S,
            Modifiers = VirtualKeyModifiers.Control,
        };
        saveAccelerator.Invoked += OnSaveShortcutInvoked;
        KeyboardAccelerators.Add(saveAccelerator);
    }

    private void OnNewNoteShortcutInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        _ = CreateNewNoteAsync();
    }

    private void OnFocusSearchShortcutInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        _searchTextBox.Focus(FocusState.Keyboard);
        _searchTextBox.SelectAll();
    }

    private void OnSaveShortcutInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;

        _saveDebounceCancellation?.Cancel();
        _ = SaveSelectedNoteAsync(CancellationToken.None);
    }

    private async void OnNotesViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (sender is not ScrollViewer scrollViewer)
        {
            return;
        }

        if (_isLoadingPage || !_hasMoreItems || scrollViewer.ScrollableHeight <= 0)
        {
            return;
        }

        if (scrollViewer.VerticalOffset < scrollViewer.ScrollableHeight - 120)
        {
            return;
        }

        await LoadNextPageAsync(CancellationToken.None);
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        _searchDebounceCancellation?.Cancel();
        _searchDebounceCancellation = new CancellationTokenSource();

        _ = ApplySearchAfterDelayAsync(_searchDebounceCancellation.Token);
    }

    private async Task ApplySearchAfterDelayAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(250, cancellationToken);
            _activeSearch = _searchTextBox.Text.Trim();
            await ReloadFromStartAsync(cancellationToken);

            if (_noteItems.Count > 0)
            {
                _notesListView.SelectedIndex = 0;
            }
            else
            {
                SetEditorEnabled(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async void OnNotesSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectionCancellation?.Cancel();
        _selectionCancellation = new CancellationTokenSource();

        if (_notesListView.SelectedItem is not ListViewItem selectedItem
            || selectedItem.Tag is not NoteSummary summary)
        {
            SetEditorEnabled(false);
            return;
        }

        try
        {
            NoteDetail? detail = await _repository.GetNoteAsync(summary.Id, _selectionCancellation.Token);
            if (detail is null)
            {
                SetStatus("This note no longer exists.");
                SetEditorEnabled(false);
                return;
            }

            _isApplyingEditorState = true;
            _titleTextBox.Text = detail.Title;
            _markdownTextBox.Text = detail.Markdown;
            _isApplyingEditorState = false;

            SetEditorEnabled(true);
            SetStatus($"Updated {detail.UpdatedUtc.LocalDateTime:g}");
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            SetStatus("Unable to load the selected note.");
        }
    }

    private void OnEditorTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isApplyingEditorState)
        {
            return;
        }

        if (_notesListView.SelectedItem is not ListViewItem selectedItem
            || selectedItem.Tag is not NoteSummary)
        {
            return;
        }

        _saveDebounceCancellation?.Cancel();
        _saveDebounceCancellation = new CancellationTokenSource();
        _ = SaveAfterDelayAsync(_saveDebounceCancellation.Token);
    }

    private async Task SaveAfterDelayAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(_settings.GetAutosaveDelayMilliseconds(), cancellationToken);
            await SaveSelectedNoteAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task SaveSelectedNoteAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (_notesListView.SelectedItem is not ListViewItem selectedItem
                || selectedItem.Tag is not NoteSummary summary)
            {
                return;
            }

            string markdown = _markdownTextBox.Text;
            string title = _titleTextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(title))
            {
                title = DeriveTitle(markdown);
            }

            await _repository.UpdateNoteAsync(summary.Id, title, markdown, cancellationToken);

            DateTimeOffset now = DateTimeOffset.UtcNow;
            var updatedSummary = summary with { Title = title, UpdatedUtc = now };
            selectedItem.Tag = updatedSummary;
            selectedItem.Content = title;

            if (_titleTextBox.Text != title)
            {
                _isApplyingEditorState = true;
                _titleTextBox.Text = title;
                _isApplyingEditorState = false;
            }

            SetStatus($"Saved {now.LocalDateTime:t}");
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            SetStatus("Unable to save note.");
        }
    }

    private async Task CreateNewNoteAsync()
    {
        try
        {
            _searchTextBox.Text = string.Empty;
            _activeSearch = string.Empty;

            long createdId = await _repository.CreateNoteAsync("Untitled", string.Empty, CancellationToken.None);
            await ReloadFromStartAsync(CancellationToken.None);
            SelectNoteById(createdId);
            SetStatus("Created a new note.");
        }
        catch
        {
            SetStatus("Unable to create note.");
        }
    }

    private async Task DeleteSelectedNoteAsync()
    {
        if (_notesListView.SelectedItem is not ListViewItem selectedItem
            || selectedItem.Tag is not NoteSummary summary)
        {
            return;
        }

        long? nextSelectionId = GetSelectionAfterDelete();

        try
        {
            await _repository.DeleteNoteAsync(summary.Id, CancellationToken.None);
            await ReloadFromStartAsync(CancellationToken.None);

            if (nextSelectionId.HasValue)
            {
                SelectNoteById(nextSelectionId.Value);
            }

            if (_notesListView.SelectedItem is null && _noteItems.Count > 0)
            {
                _notesListView.SelectedIndex = 0;
            }

            if (_noteItems.Count == 0)
            {
                SetEditorEnabled(false);
            }

            SetStatus("Deleted note.");
        }
        catch
        {
            SetStatus("Unable to delete note.");
        }
    }

    private long? GetSelectionAfterDelete()
    {
        int selectedIndex = _notesListView.SelectedIndex;
        if (selectedIndex < 0 || selectedIndex >= _noteItems.Count)
        {
            return null;
        }

        if (selectedIndex + 1 < _noteItems.Count
            && _noteItems[selectedIndex + 1].Tag is NoteSummary nextSummary)
        {
            return nextSummary.Id;
        }

        if (selectedIndex - 1 >= 0
            && _noteItems[selectedIndex - 1].Tag is NoteSummary previousSummary)
        {
            return previousSummary.Id;
        }

        return null;
    }

    private async Task ReloadFromStartAsync(CancellationToken cancellationToken)
    {
        _reloadCancellation?.Cancel();
        _reloadCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        long? selectedId = GetSelectedNoteId();

        _cursorId = null;
        _cursorUpdatedUtc = null;
        _hasMoreItems = true;
        _noteItems.Clear();
        _noteItemById.Clear();

        await LoadNextPageAsync(_reloadCancellation.Token);

        if (selectedId.HasValue)
        {
            SelectNoteById(selectedId.Value);
        }
    }

    private async Task LoadNextPageAsync(CancellationToken cancellationToken)
    {
        if (_isLoadingPage || !_hasMoreItems)
        {
            return;
        }

        _isLoadingPage = true;
        SetStatus("Loading notes...");

        try
        {
            NotesPage page = await _repository.GetNotesPageAsync(
                _activeSearch,
                _cursorUpdatedUtc,
                _cursorId,
                _settings.GetPageSize(),
                cancellationToken);

            foreach (NoteSummary item in page.Items)
            {
                if (_noteItemById.ContainsKey(item.Id))
                {
                    continue;
                }

                var listViewItem = new ListViewItem
                {
                    Content = item.Title,
                    Tag = item,
                };

                _noteItems.Add(listViewItem);
                _noteItemById[item.Id] = listViewItem;
            }

            _cursorId = page.NextCursorId;
            _cursorUpdatedUtc = page.NextCursorUpdatedUtc;
            _hasMoreItems = page.HasMore;

            if (_noteItems.Count == 0)
            {
                SetStatus(string.IsNullOrWhiteSpace(_activeSearch) ? "No notes yet." : "No notes found.");
            }
            else if (_notesListView.SelectedItem is null)
            {
                SetStatus("Select a note.");
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            SetStatus("Unable to load notes.");
        }
        finally
        {
            _isLoadingPage = false;
        }
    }

    private void SelectNoteById(long noteId)
    {
        if (_noteItemById.TryGetValue(noteId, out ListViewItem? item))
        {
            _notesListView.SelectedItem = item;
            _notesListView.ScrollIntoView(item);
        }
    }

    private long? GetSelectedNoteId()
        => _notesListView.SelectedItem is ListViewItem selectedItem
           && selectedItem.Tag is NoteSummary summary
               ? summary.Id
               : null;

    private void SetEditorEnabled(bool enabled)
    {
        _titleTextBox.IsEnabled = enabled;
        _markdownTextBox.IsEnabled = enabled;
        _deleteNoteButton.IsEnabled = enabled;

        if (!enabled)
        {
            _isApplyingEditorState = true;
            _titleTextBox.Text = string.Empty;
            _markdownTextBox.Text = string.Empty;
            _isApplyingEditorState = false;
        }
    }

    private void SetStatus(string message)
    {
        _statusTextBlock.Text = message;
    }

    private static string DeriveTitle(string markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return "Untitled";
        }

        string[] lines = markdown.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string line in lines)
        {
            string trimmed = line.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed))
            {
                return trimmed.Length > 80 ? trimmed[..80] : trimmed;
            }
        }

        return "Untitled";
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _searchDebounceCancellation?.Cancel();
        _saveDebounceCancellation?.Cancel();
        _selectionCancellation?.Cancel();
        _reloadCancellation?.Cancel();
    }

    private static T? FindDescendant<T>(DependencyObject root)
        where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int index = 0; index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);

            if (child is T target)
            {
                return target;
            }

            T? nested = FindDescendant<T>(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }
}