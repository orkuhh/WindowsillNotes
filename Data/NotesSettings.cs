using WindowSill.API;

namespace WindowsillNotes.Data;

internal sealed class NotesSettings
{
    private const int DefaultPageSize = 40;
    private const int DefaultAutosaveDelayMs = 450;
    private const int MinPageSize = 10;
    private const int MaxPageSize = 200;
    private const int MinAutosaveDelayMs = 100;
    private const int MaxAutosaveDelayMs = 5000;

    private static readonly SettingDefinition<int> PageSizeSetting =
        new(DefaultPageSize, typeof(NotesSettings).Assembly, "Notes.PageSize");

    private static readonly SettingDefinition<int> AutosaveDelayMsSetting =
        new(DefaultAutosaveDelayMs, typeof(NotesSettings).Assembly, "Notes.AutosaveDelayMs");

    private readonly ISettingsProvider _settingsProvider;

    public NotesSettings(ISettingsProvider settingsProvider)
    {
        _settingsProvider = settingsProvider;
    }

    public int GetPageSize()
        => Clamp(_settingsProvider.GetSetting(PageSizeSetting), MinPageSize, MaxPageSize);

    public int GetAutosaveDelayMilliseconds()
        => Clamp(_settingsProvider.GetSetting(AutosaveDelayMsSetting), MinAutosaveDelayMs, MaxAutosaveDelayMs);

    public void SetPageSize(int value)
        => _settingsProvider.SetSetting(PageSizeSetting, Clamp(value, MinPageSize, MaxPageSize));

    public void SetAutosaveDelayMilliseconds(int value)
        => _settingsProvider.SetSetting(AutosaveDelayMsSetting, Clamp(value, MinAutosaveDelayMs, MaxAutosaveDelayMs));

    private static int Clamp(int value, int min, int max)
    {
        if (value < min)
        {
            return min;
        }

        if (value > max)
        {
            return max;
        }

        return value;
    }
}