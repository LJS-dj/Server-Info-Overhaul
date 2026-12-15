using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml;
using System.Xml.Serialization;
using ClientPlugin.Settings;
using ClientPlugin.Settings.Elements;
using ClientPlugin.Settings.Tools;
using Sandbox.Graphics.GUI;
using VRage.Input;
using VRage.Utils;
using VRageMath;

namespace ClientPlugin;

public enum PinnedCorner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}

public class Config : INotifyPropertyChanged
{
    #region Options

    private bool toggleWithBrackets = true;
    private Binding extraToggleKey = new Binding(MyKeys.None);
    private int historyMinutes = 60;
    private float scale = 1f;
    private bool showPinned = true;
    private PinnedCorner pinnedCorner = PinnedCorner.TopRight;
    private bool hideWithHud = true;
    private bool countWorld = true;
    private bool writeLog;
    private int keepLogDays = 7;

    // Not on the settings screen: picked in the monitor, kept in the config file.
    private string loggedStats = "fps,frame_ms,client_sim,server_sim,ping";
    private string pinnedStats = "fps,client_sim,server_sim";
    private string selectedStat = "fps";
    private int rangeMinutes = 5;

    #endregion

    #region User interface

    public readonly string Title = "Server Info Overhaul";

    [Separator("Opening the monitor")]
    [Checkbox(label: "[ and ] together", description: "Press [ and ] at the same time (no Ctrl, Alt or Shift) to open or close the monitor, in a world or on the menus")]
    public bool ToggleWithBrackets
    {
        get => toggleWithBrackets;
        set => SetField(ref toggleWithBrackets, value);
    }

    [Keybind(label: "Other key", description: "An extra key to open or close the monitor, if you want one. Right click to unbind.")]
    public Binding ExtraToggleKey
    {
        get => extraToggleKey;
        set => SetField(ref extraToggleKey, value);
    }

    // The settings screen calls button methods without a Config instance (the template binds
    // them to null), so they must only use static members and Config.Current.
    [Button(label: "Open the monitor now", description: "Same as pressing [ and ] together")]
    public void OpenMonitor()
    {
        MonitorScreen.Toggle();
    }

    [Separator("Monitor")]
    [Slider(1f, 120f, 1f, SliderAttribute.SliderType.Integer, label: "History", description: "How far back the charts go. Each stat keeps 4 values a second, so 120 minutes uses a few MB.", unit: "min")]
    public int HistoryMinutes
    {
        get => historyMinutes;
        set => SetField(ref historyMinutes, value);
    }

    // Written into the .cfg file just above <Scale>, for anyone editing the file by hand.
    [XmlAnyElement("ScaleNote")]
    public XmlComment ScaleNote
    {
        get => new XmlDocument().CreateComment(
            " Scale is the text size, 0.5 to 2 in the settings. Above 2 the text can get too big to fit: " +
            "labels overlap, the list gets cut off and the charts get squeezed. ");
        set { }
    }

    [Slider(0.5f, 2f, 0.1f, SliderAttribute.SliderType.Float, label: "Size", description: "Text size in the monitor and the pinned box")]
    public float Scale
    {
        get => scale;
        set => SetField(ref scale, value);
    }

    [Checkbox(label: "Count world objects", description: "Counts grids, blocks, characters and floating objects every 5 seconds. Turn off on very big worlds if you don't need them.")]
    public bool CountWorld
    {
        get => countWorld;
        set => SetField(ref countWorld, value);
    }

    [Separator("Pinned stats")]
    [Checkbox(label: "Show pinned stats", description: "A small box in a corner of the screen with the stats you pinned in the monitor")]
    public bool ShowPinned
    {
        get => showPinned;
        set => SetField(ref showPinned, value);
    }

    [Dropdown(label: "Corner", description: "Which corner of the screen the pinned box goes in")]
    public PinnedCorner PinnedCorner
    {
        get => pinnedCorner;
        set => SetField(ref pinnedCorner, value);
    }

    [Checkbox(label: "Hide with the HUD", description: "Hide the pinned box while the HUD is hidden in a world (Tab)")]
    public bool HideWithHud
    {
        get => hideWithHud;
        set => SetField(ref hideWithHud, value);
    }

    [Separator("Log file")]
    [Checkbox(label: "Save a log", description: "Writes the stats ticked 'Log' in the monitor once a second to a CSV file, with the same timestamps as the game's log")]
    public bool WriteLog
    {
        get => writeLog;
        set => SetField(ref writeLog, value);
    }

    [Slider(1f, 30f, 1f, SliderAttribute.SliderType.Integer, label: "Keep logs for", description: "Log files older than this are deleted when the game starts (exports are kept)", unit: "days")]
    public int KeepLogDays
    {
        get => keepLogDays;
        set => SetField(ref keepLogDays, value);
    }

    [Button(label: "Where are the logs?", description: "Shows the folders the logs and exports are saved in")]
    public void ShowLogFolder()
    {
        try
        {
            MyGuiSandbox.AddScreen(
                MyGuiSandbox.CreateMessageBox(
                    MyMessageBoxStyleEnum.Info,
                    buttonType: MyMessageBoxButtonsType.OK,
                    messageText: new StringBuilder(
                        $"Logs are saved in:\n{PerfLog.Folder}\n\nOne file per game start, named {PerfLog.FilePrefix}<date>_<time>{PerfLog.FileExtension}. " +
                        $"Files older than {Current.KeepLogDays} days are deleted when the game starts.\n\n" +
                        $"Exports from the monitor are saved in:\n{Exporter.Folder}\n\nExports are never deleted by the plugin."),
                    messageCaption: new StringBuilder("Server Info Overhaul files"),
                    size: new Vector2(0.6f, 0.55f)
                )
            );
        }
        catch (Exception e)
        {
            // A button must never take the game down.
            MyLog.Default.WriteLine($"{Plugin.Name}: showing the log folder failed: {e}");
        }
    }

    #endregion

    #region Picked in the monitor

    // Comma separated stat ids. Kept as text: XmlSerializer adds a saved list to the default
    // list instead of replacing it.
    public string LoggedStats
    {
        get => loggedStats;
        set
        {
            if (SetField(ref loggedStats, value ?? ""))
                logged = null;
        }
    }

    public string PinnedStats
    {
        get => pinnedStats;
        set
        {
            if (SetField(ref pinnedStats, value ?? ""))
                pinned = null;
        }
    }

    public string SelectedStat
    {
        get => selectedStat;
        set => SetField(ref selectedStat, value);
    }

    public int RangeMinutes
    {
        get => rangeMinutes;
        set => SetField(ref rangeMinutes, value);
    }

    private HashSet<string> logged, pinned;

    public bool IsLogged(string id) => (logged ??= Split(loggedStats)).Contains(id);
    public bool IsPinned(string id) => (pinned ??= Split(pinnedStats)).Contains(id);

    public void SetLogged(string id, bool on) => LoggedStats = Toggle(loggedStats, id, on);
    public void SetPinned(string id, bool on) => PinnedStats = Toggle(pinnedStats, id, on);

    // The ids in the order they were added, so the pinned box keeps the order they were pinned in.
    public List<string> PinnedIds() => SplitList(pinnedStats);

    private static HashSet<string> Split(string text) => new(SplitList(text), StringComparer.OrdinalIgnoreCase);

    private static List<string> SplitList(string text)
    {
        var list = new List<string>();
        foreach (var part in (text ?? "").Split(','))
        {
            var id = part.Trim();
            if (id.Length > 0 && !list.Exists(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase)))
                list.Add(id);
        }

        return list;
    }

    private static string Toggle(string text, string id, bool on)
    {
        var list = SplitList(text);
        list.RemoveAll(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
        if (on)
            list.Add(id);
        return string.Join(",", list);
    }

    #endregion

    #region Property change notification boilerplate

    public static readonly Config Default = new Config();
    public static readonly Config Current = ConfigStorage.Load();

    public event PropertyChangedEventHandler PropertyChanged;

    protected virtual void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    #endregion
}
