using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

internal static class LauncherWorker
{
    private const string Prefix = "CNF_LAUNCH_UI_";
    private const string GameName = "game_scarlett_master.exe";
    private static readonly string[] Keys = {
        "Runtime", "Game", "Console", "Resolution", "Fps", "Upscaler",
        "Scale", "FrameGen", "Display", "Budget", "SkipIntro", "FreshNvidiaLut"
    };

    public static string LogDirectory(string runtime)
    {
        return Path.Combine(runtime, "logs");
    }

    public static string RuntimeRoot(string input)
    {
        string path = FullPath(input, "Select the Larp runtime folder.");
        if (File.Exists(path) && Same(Path.GetFileName(path), "larp.exe"))
        {
            string bin = Path.GetDirectoryName(path);
            if (Same(Path.GetFileName(bin), "bin"))
                path = Path.GetDirectoryName(bin);
        }

        string runtimeBin = Path.Combine(path, "bin");
        if (!File.Exists(Path.Combine(runtimeBin, "larp.exe")) ||
            !Directory.Exists(Path.Combine(runtimeBin, "shader-replace")))
        {
            throw new InvalidOperationException(
                "Select a complete Larp runtime with bin\\larp.exe and bin\\shader-replace.");
        }

        return path;
    }

    public static string GameExe(string input)
    {
        string path = FullPath(input, "Select the game folder or executable.");
        if (Directory.Exists(path))
        {
            string direct = Path.Combine(path, GameName);
            path = File.Exists(direct) ? direct : Path.Combine(path, "game", GameName);
        }

        if (!File.Exists(path) || !Same(Path.GetFileName(path), GameName))
            throw new InvalidOperationException("Could not find " + GameName + " at the selected path.");

        return path;
    }

    public static Process Start(Dictionary<string, string> config)
    {
        var values = Validated(config);
        var start = ProcessInfo(Assembly.GetEntryAssembly().Location, Path.GetDirectoryName(Assembly.GetEntryAssembly().Location));
        start.Arguments = "--run-worker";
        foreach (var pair in values)
            start.EnvironmentVariables[Prefix + pair.Key] = pair.Value;

        return Process.Start(start);
    }

    public static int Run()
    {
        StreamWriter log = null;
        Mutex mutex = null;
        bool ownsMutex = false;
        try
        {
            var supplied = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string key in Keys)
                supplied[key] = Environment.GetEnvironmentVariable(Prefix + key);

            var values = Validated(supplied);
            string root = values["Runtime"];
            string bin = Path.Combine(root, "bin");
            string executable = Path.Combine(bin, "larp.exe");
            string logs = LogDirectory(root);
            Directory.CreateDirectory(logs);
            string logName = string.Format(CultureInfo.InvariantCulture, "larp-{0:yyyyMMdd-HHmmssfff}-{1}.log",
                DateTime.Now, Process.GetCurrentProcess().Id);
            log = new StreamWriter(new FileStream(Path.Combine(logs, logName),
                FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
            log.AutoFlush = true;

            mutex = new Mutex(false, MutexName(executable));
            try { ownsMutex = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { ownsMutex = true; }

            if (!ownsMutex || AlreadyRunning(executable))
                throw new InvalidOperationException("This Larp runtime is already running.");

            var start = ProcessInfo(executable, root);
            start.Arguments = "run \"" + values["Game"] + "\" --execute --console " + values["Console"];
            if (values["Budget"].Length != 0)
                start.Arguments += " --stream-budget " + values["Budget"];
            if (values["SkipIntro"] == "true")
                start.Arguments += " -- -skipToIIS";

            SetEnvironment(start, "LARP_CACHE_DIR", Path.Combine(root, "cache"));
            SetEnvironment(start, "LARP_DATA_DIR", Path.Combine(root, "data"));
            SetEnvironment(start, "LARP_DLSS_PATH", Path.Combine(bin, "dlss"));
            SetEnvironment(start, "LARP_FSR_PATH", Path.Combine(bin, "fsr"));
            SetEnvironment(start, "LARP_RESOLUTION", values["Resolution"]);
            SetEnvironment(start, "LARP_FRAME_RATE", values["Fps"]);
            SetEnvironment(start, "LARP_UPSCALER", values["Upscaler"]);
            SetEnvironment(start, "LARP_UPSCALER_SCALE", values["Scale"]);
            SetEnvironment(start, "LARP_FRAME_GENERATION", values["FrameGen"]);
            if (values["FrameGen"] != "off")
                SetEnvironment(start, "LARP_FRAME_GENERATOR", values["Upscaler"]);
            SetEnvironment(start, "LARP_DISPLAY_MODE", values["Display"]);
            string freshLut = values["FreshNvidiaLut"] == "true" ? "1" : "0";
            SetEnvironment(start, "LARP_NVIDIA_LUT_FRESH_PSO", freshLut);
            if (string.IsNullOrEmpty(start.EnvironmentVariables["RUST_LOG"]))
                start.EnvironmentVariables["RUST_LOG"] = "info";
            Directory.CreateDirectory(start.EnvironmentVariables["LARP_CACHE_DIR"]);
            Directory.CreateDirectory(start.EnvironmentVariables["LARP_DATA_DIR"]);

            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            start.StandardOutputEncoding = Encoding.UTF8;
            start.StandardErrorEncoding = Encoding.UTF8;

            log.WriteLine("Launching Larp (" + values["Console"] + ")");
            log.WriteLine(values["Game"]);
            log.WriteLine("Resolution = " + (values["Resolution"].Length == 0 ? "game default" : values["Resolution"]));
            log.WriteLine("LARP_NVIDIA_LUT_FRESH_PSO=" + freshLut);
            using (var process = new Process())
            {
                process.StartInfo = start;
                object writerLock = new object();
                DataReceivedEventHandler write = delegate(object sender, DataReceivedEventArgs args)
                {
                    if (args.Data != null)
                    {
                        lock (writerLock)
                        {
                            try { log.WriteLine(args.Data); }
                            catch (IOException) { }
                        }
                    }
                };
                process.OutputDataReceived += write;
                process.ErrorDataReceived += write;
                if (!process.Start())
                    throw new InvalidOperationException("Windows could not start Larp.");
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                process.WaitForExit();
                log.WriteLine("Exit code = " + process.ExitCode.ToString(CultureInfo.InvariantCulture));
                return process.ExitCode;
            }
        }
        catch (Exception error)
        {
            if (log != null)
            {
                try { log.WriteLine("Error — " + error.Message); }
                catch (IOException) { }
            }
            return 1;
        }
        finally
        {
            if (ownsMutex)
                mutex.ReleaseMutex();
            if (mutex != null)
                mutex.Dispose();
            if (log != null)
                log.Dispose();
        }
    }

    private static ProcessStartInfo ProcessInfo(string executable, string workingDirectory)
    {
        var start = new ProcessStartInfo(executable) {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        var remove = new List<string>();
        foreach (string key in start.EnvironmentVariables.Keys)
        {
            if (key.StartsWith("LARP_", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
                remove.Add(key);
        }
        foreach (string key in remove)
            start.EnvironmentVariables.Remove(key);
        return start;
    }

    private static void SetEnvironment(ProcessStartInfo start, string name, string value)
    {
        if (value.Length != 0)
            start.EnvironmentVariables[name] = value;
    }

    internal static Dictionary<string, string> Validated(Dictionary<string, string> config)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string key in Keys)
        {
            string value;
            values[key] = config.TryGetValue(key, out value) && value != null ? value.Trim() : "";
        }

        values["Runtime"] = RuntimeRoot(values["Runtime"]);
        values["Game"] = GameExe(values["Game"]);
        ValidateChoice(values, "Console", "console", "series-x", "series-s");
        ValidateChoice(values, "Resolution", "resolution",
            "", "3840x2160", "2560x1440", "1920x1080", "1664x936", "1280x720");
        ValidateChoice(values, "Fps", "frame rate cap", "30", "40", "60");
        ValidateChoice(values, "Upscaler", "upscaler", "dlss", "fsr", "off");
        ValidateChoice(values, "FrameGen", "frame generation", "off", "2x");
        ValidateChoice(values, "Display", "display mode", "windowed", "borderless");
        ValidateChoice(values, "SkipIntro", "intro video", "true", "false");
        if (values["FreshNvidiaLut"].Length == 0)
            values["FreshNvidiaLut"] = "false";
        ValidateChoice(values, "FreshNvidiaLut", "NVIDIA LUT bypass", "true", "false");

        string scale = values["Scale"];
        double parsedScale;
        if (scale.Length > 0 &&
            (!double.TryParse(scale, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out parsedScale) ||
             double.IsNaN(parsedScale) || parsedScale < 0.33 || parsedScale > 1.0))
            throw new InvalidOperationException("Select a valid render scale.");

        string budget = values["Budget"];
        int parsedBudget;
        if (budget.Length > 0 &&
            (!int.TryParse(budget, NumberStyles.None, CultureInfo.InvariantCulture, out parsedBudget) ||
             parsedBudget < 1 || parsedBudget > 9999999))
            throw new InvalidOperationException("The texture streaming budget must be a positive number of MB.");

        if (values["FrameGen"] != "off" && values["Upscaler"] == "off")
            throw new InvalidOperationException("Select DLSS or FSR to use frame generation.");

        if (values["Upscaler"] == "off")
            values["Scale"] = "";

        return values;
    }

    private static void ValidateChoice(Dictionary<string, string> values, string key, string label, params string[] choices)
    {
        string canonical = Array.Find(choices, choice => Same(choice, values[key]));
        if (canonical == null)
            throw new InvalidOperationException("Select a valid value for " + label + ".");
        values[key] = canonical;
    }

    private static string FullPath(string input, string error)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(input))
                return Path.GetFullPath(input.Trim().Trim('"'));
        }
        catch (ArgumentException) { }
        catch (NotSupportedException) { }
        catch (PathTooLongException) { }

        throw new InvalidOperationException(error);
    }

    private static string MutexName(string executable)
    {
        using (var hash = SHA256.Create())
        {
            byte[] fingerprint = hash.ComputeHash(Encoding.UTF8.GetBytes(executable.ToUpperInvariant()));
            return @"Local\LarpLauncher-" + BitConverter.ToString(fingerprint).Replace("-", "");
        }
    }

    private static bool AlreadyRunning(string executable)
    {
        bool running = false;
        foreach (Process process in Process.GetProcessesByName("larp"))
        {
            using (process)
            {
                try { running |= Same(executable, process.MainModule.FileName); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
                catch (NotSupportedException) { }
            }
        }
        return running;
    }

    private static bool Same(string a, string b)
    {
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
