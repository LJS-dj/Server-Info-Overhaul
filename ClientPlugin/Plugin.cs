using System;
using System.Reflection;
using ClientPlugin.Settings;
using ClientPlugin.Settings.Layouts;
using Sandbox.Graphics.GUI;
using VRage.Input;
using VRage.Plugins;
using VRage.Utils;

// Define assembly version when compiled by Pulsar
#if !LOCAL_BUILD
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

#endif
namespace ClientPlugin;

// ReSharper disable once UnusedType.Global
public class Plugin : IPlugin
{
    public const string Name = "ServerInfoOverhaul";
    public static Plugin Instance { get; private set; }
    private SettingsGenerator settingsGenerator;
    private bool failed;

    [System.Runtime.CompilerServices.MethodImpl(
        System.Runtime.CompilerServices.MethodImplOptions.NoInlining
    )]
    public void Init(object gameInstance)
    {
        Instance = this;
        Instance.settingsGenerator = new SettingsGenerator();

        // No game code is patched. The stats are read from the game's own values a few times
        // a second; the monitor is an ordinary screen and the pinned box never takes input.
        StatCatalog.Build();
        MyGuiSandbox.AddScreen(new PinOverlay());

        // Old log files go whether or not logging is on now.
        try
        {
            PerfLog.DeleteOld(Config.Current.KeepLogDays);
        }
        catch (Exception e)
        {
            MyLog.Default.WriteLine($"{Name}: could not clean up old logs: {e.Message}");
        }
    }

    public void Dispose()
    {
        try
        {
            PerfLog.Close();
        }
        catch
        {
            // Exiting anyway.
        }

        Instance = null;
    }

    public void Update()
    {
        if (failed)
            return;

        try
        {
            History.Update();

            var input = MyInput.Static;
            if (input != null && TogglePressed(input, Config.Current))
                MonitorScreen.Toggle();
        }
        catch (Exception e)
        {
            // Stop for the rest of the session rather than throwing every frame.
            failed = true;
            MyLog.Default.WriteLine($"{Name}: stopped after an error: {e}");
            try
            {
                MonitorScreen.Close();
                PerfLog.Close();
            }
            catch
            {
                // Already stopping.
            }
        }
    }

    private static bool TogglePressed(IMyInput input, Config config)
    {
        var brackets = config.ToggleWithBrackets && BracketsPressed(input);
        var extra = config.ExtraToggleKey.HasPressed(input);
        return (brackets || extra) && !Typing();
    }

    // [ and ] down together, the moment the second one goes down, in either order.
    // Without Ctrl, Alt or Shift, which other plugins combine with the brackets.
    private static bool BracketsPressed(IMyInput input)
    {
        if (input.IsAnyCtrlKeyPressed() || input.IsAnyAltKeyPressed() || input.IsAnyShiftKeyPressed())
            return false;

        return (input.IsNewKeyPressed(MyKeys.OemOpenBrackets) && input.IsKeyPress(MyKeys.OemCloseBrackets))
            || (input.IsNewKeyPressed(MyKeys.OemCloseBrackets) && input.IsKeyPress(MyKeys.OemOpenBrackets));
    }

    // Typing in the chat or any text box: the keys are text then.
    private static bool Typing()
    {
        var focused = MyScreenManager.GetScreenWithFocus()?.FocusedControl;
        return focused is MyGuiControlTextbox || focused is MyGuiControlMultilineEditableText;
    }

    // ReSharper disable once UnusedMember.Global
    public void OpenConfigDialog()
    {
        Instance.settingsGenerator.SetLayout<Simple>();
        MyGuiSandbox.AddScreen(Instance.settingsGenerator.Dialog);
    }
}
