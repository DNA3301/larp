using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;
using System.Web.Script.Serialization;

internal sealed class Launcher
{
    private static readonly string Home = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CnfLarpLauncher");
    private static readonly string Settings = Path.Combine(Home, "settings.json");
    private readonly Window window;
    private readonly JavaScriptSerializer json = new JavaScriptSerializer();
    private readonly string[] choices = { "Resolution", "Fps", "Upscaler", "Scale", "Display", "FrameGen", "Console" };

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--run-worker") return LauncherWorker.Run();

        bool firstInstance;
        using (var guard = new Mutex(true, @"Local\CnfLarpLauncherSettingWindow", out firstInstance))
        {
            if (!firstInstance) return 0;
            try
            {
                var app = new Application();
                using (var xaml = typeof(Launcher).Assembly.GetManifestResourceStream("Launcher.xaml"))
                {
                    var screen = new Launcher((Window)XamlReader.Load(xaml));
                    return app.Run(screen.window);
                }
            }
            catch (Exception error)
            {
                MessageBox.Show(error.Message, "Larp Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }
    }

    private Launcher(Window window)
    {
        this.window = window;
        Add("Resolution", "", "Game default", "3840x2160", "4K · 3840 × 2160",
            "2560x1440", "1440p · 2560 × 1440", "1920x1080", "1080p · 1920 × 1080",
            "1664x936", "936p · 1664 × 936", "1280x720", "720p · 1280 × 720");
        Add("Fps", "30", "30 FPS", "40", "40 FPS", "60", "60 FPS");
        Add("Upscaler", "dlss", "NVIDIA DLSS", "fsr", "AMD FSR", "off", "In-game");
        Add("Scale", "0.6666667", "Quality", "0.58", "Balanced", "0.5", "Performance", "0.3333333", "Ultra performance");
        Add("Display", "windowed", "Windowed", "borderless", "Borderless fullscreen");
        Add("FrameGen", "off", "Off", "2x", "2×");
        Add("Console", "series-x", "Xbox Series X", "series-s", "Xbox Series S");

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            {"Runtime", ""}, {"Game", ""},
            {"Resolution", "1920x1080"}, {"Fps", "30"}, {"Upscaler", "off"}, {"Scale", "0.6666667"},
            {"Display", "windowed"}, {"FrameGen", "off"}, {"Console", "series-s"}, {"Budget", ""},
            {"SkipIntro", "true"}, {"FreshNvidiaLut", "false"}
        };

        string loadError = null;
        if (File.Exists(Settings))
        {
            try
            {
                var saved = json.Deserialize<Dictionary<string, string>>(File.ReadAllText(Settings));
                if (saved != null)
                    foreach (var key in new List<string>(values.Keys))
                        if (saved.ContainsKey(key) && saved[key] != null) values[key] = saved[key];
            }
            catch (Exception error)
            {
                loadError = "Could not read the previous settings. " + error.Message;
            }
        }
        foreach (var key in choices)
        {
            var box = Control<ComboBox>(key);
            foreach (ComboBoxItem item in box.Items)
                if ((string)item.Tag == values[key]) { box.SelectedItem = item; break; }
            box.SelectionChanged += delegate { RefreshSummary(); };
        }
        Control<TextBox>("Runtime").Text = values["Runtime"];
        Control<TextBox>("Game").Text = values["Game"];
        Control<TextBox>("Budget").Text = values["Budget"];
        Control<CheckBox>("SkipIntro").IsChecked = values["SkipIntro"] == "true";
        Control<CheckBox>("FreshNvidiaLut").IsChecked = values["FreshNvidiaLut"] == "true";
        foreach (string key in new[] { "Runtime", "Game" })
        {
            var field = Control<TextBox>(key);
            field.ToolTip = field.Text;
            field.TextChanged += delegate { field.ToolTip = field.Text; };
        }
        Control<Button>("BrowseRuntime").Click += delegate { Browse("Runtime", "larp.exe"); };
        Control<Button>("BrowseGame").Click += delegate { Browse("Game", "game_scarlett_master.exe"); };
        Control<Button>("Save").Click += delegate
        {
            try { WriteSettings(ReadSettings()); Status("Settings saved.", false); }
            catch (Exception error) { Status(error.Message, true); }
        };
        Control<Button>("OpenLogs").Click += delegate
        {
            try
            {
                string logs = LauncherWorker.LogDirectory(LauncherWorker.RuntimeRoot(Control<TextBox>("Runtime").Text));
                Directory.CreateDirectory(logs);
                Process.Start("explorer.exe", "\"" + logs + "\"");
            }
            catch (Exception error) { Status(error.Message, true); }
        };
        Control<Button>("Launch").Click += delegate { LaunchGame(); };
        RefreshSummary();

        if (loadError != null) Status(loadError, true);
        else if (string.IsNullOrWhiteSpace(values["Runtime"]) || string.IsNullOrWhiteSpace(values["Game"]))
            Status("Select the Larp runtime and game executable to get started.", false);
        else
        {
            try
            {
                LauncherWorker.RuntimeRoot(values["Runtime"]);
                LauncherWorker.GameExe(values["Game"]);
                Status("Runtime and game detected.", false);
            }
            catch (Exception error) { Status(error.Message, true); }
        }
    }

    private T Control<T>(string name) where T : FrameworkElement
    {
        return (T)window.FindName(name);
    }

    private void Add(string name, params string[] entries)
    {
        var box = Control<ComboBox>(name);
        for (int i = 0; i < entries.Length; i += 2)
            box.Items.Add(new ComboBoxItem { Tag = entries[i], Content = entries[i + 1] });
        box.SelectedIndex = 0;
    }

    private ComboBoxItem Selected(string key)
    {
        return (ComboBoxItem)Control<ComboBox>(key).SelectedItem;
    }

    private void RefreshSummary()
    {
        bool enabled = (string)Selected("Upscaler").Tag != "off";
        Control<ComboBox>("Scale").IsEnabled = enabled;
        var frameGen = Control<ComboBox>("FrameGen");
        frameGen.IsEnabled = enabled;
        if (!enabled) frameGen.SelectedIndex = 0;
        var names = new List<string>();
        foreach (var key in new[] { "Resolution", "Fps", "Console" })
            names.Add((string)Selected(key).Content);
        Control<TextBlock>("Summary").Text = string.Join("  /  ", names);
    }

    private Dictionary<string, string> ReadSettings()
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string key in choices) values[key] = (string)Selected(key).Tag;
        foreach (string key in new[] { "Runtime", "Game", "Budget" })
            values[key] = Control<TextBox>(key).Text.Trim();
        values["SkipIntro"] = Control<CheckBox>("SkipIntro").IsChecked == true ? "true" : "false";
        values["FreshNvidiaLut"] = Control<CheckBox>("FreshNvidiaLut").IsChecked == true ? "true" : "false";
        return values;
    }

    private void WriteSettings(Dictionary<string, string> values)
    {
        LauncherWorker.Validated(values);
        Directory.CreateDirectory(Home);
        string temporary = Settings + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, json.Serialize(values));
            if (File.Exists(Settings)) File.Replace(temporary, Settings, null);
            else File.Move(temporary, Settings);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private void Browse(string key, string executable)
    {
        var dialog = new OpenFileDialog
        {
            Title = key == "Game" ? "Select the game executable" : "Select larp.exe in the runtime",
            Filter = executable + "|" + executable, CheckFileExists = true
        };
        string current = Control<TextBox>(key).Text;
        string folder = File.Exists(current) ? Path.GetDirectoryName(current) : current;
        string nested = Path.Combine(folder, key == "Game" ? "game" : "bin");
        if (Directory.Exists(nested)) folder = nested;
        if (Directory.Exists(folder)) dialog.InitialDirectory = folder;
        if (dialog.ShowDialog(window) == true)
        {
            Control<TextBox>(key).Text = dialog.FileName;
            Status("Path selected.", false);
        }
    }

    private void LaunchGame()
    {
        var launch = Control<Button>("Launch");
        try
        {
            var values = ReadSettings();
            WriteSettings(values);
            var worker = LauncherWorker.Start(values);
            launch.IsEnabled = false;
            Status("Larp started. Initial compilation progress appears in the game window.", false);
            worker.Exited += delegate
            {
                int code = worker.ExitCode;
                worker.Dispose();
                window.Dispatcher.BeginInvoke(new Action(delegate
                {
                    launch.IsEnabled = true;
                    if (code == 0) Status("Larp session ended.", false);
                    else if (code == unchecked((int)0x887A0005))
                        Status("Larp exited with a graphics device error (0x887A0005). Open Logs for details.", true);
                    else Status("Larp exited with code " + code + ". Open Logs for details.", true);
                }));
            };
            worker.EnableRaisingEvents = true;
        }
        catch (Exception error)
        {
            launch.IsEnabled = true;
            Status(error.Message, true);
        }
    }

    private void Status(string text, bool error)
    {
        var status = Control<TextBlock>("Status");
        status.Text = text;
        status.Foreground = new SolidColorBrush(error ? Color.FromRgb(255, 170, 144) : Color.FromRgb(171, 184, 201));
    }
}