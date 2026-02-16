using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

using WindowsillNotes.Data;

namespace WindowsillNotes.UI;

internal sealed class NotesSettingsView : UserControl
{
    private readonly NotesSettings _settings;
    private readonly TextBox _pageSizeTextBox;
    private readonly TextBox _autosaveDelayTextBox;
    private readonly TextBlock _statusTextBlock;

    public NotesSettingsView(NotesSettings settings)
    {
        _settings = settings;

        _pageSizeTextBox = new TextBox
        {
            PlaceholderText = "10-200",
            Margin = new Thickness(0, 0, 0, 8),
        };

        _autosaveDelayTextBox = new TextBox
        {
            PlaceholderText = "100-5000",
            Margin = new Thickness(0, 0, 0, 8),
        };

        var saveButton = new Button
        {
            Content = "Save settings",
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 8),
        };
        saveButton.Click += OnSaveClick;

        _statusTextBlock = new TextBlock
        {
            Text = string.Empty,
            TextWrapping = TextWrapping.WrapWholeWords,
            Opacity = 0.85,
        };

        var panel = new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(12),
            Children =
            {
                new TextBlock { Text = "Page size" },
                _pageSizeTextBox,
                new TextBlock { Text = "Autosave delay (ms)" },
                _autosaveDelayTextBox,
                saveButton,
                _statusTextBlock,
            },
        };

        Content = panel;

        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _pageSizeTextBox.Text = _settings.GetPageSize().ToString();
        _autosaveDelayTextBox.Text = _settings.GetAutosaveDelayMilliseconds().ToString();
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(_pageSizeTextBox.Text, out int pageSize))
        {
            _statusTextBlock.Text = "Page size must be a number.";
            return;
        }

        if (!int.TryParse(_autosaveDelayTextBox.Text, out int autosaveDelayMs))
        {
            _statusTextBlock.Text = "Autosave delay must be a number.";
            return;
        }

        _settings.SetPageSize(pageSize);
        _settings.SetAutosaveDelayMilliseconds(autosaveDelayMs);

        _pageSizeTextBox.Text = _settings.GetPageSize().ToString();
        _autosaveDelayTextBox.Text = _settings.GetAutosaveDelayMilliseconds().ToString();
        _statusTextBlock.Text = "Settings saved.";
    }
}