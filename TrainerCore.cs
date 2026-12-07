using Newtonsoft.Json.Linq;
using SwarmUI.Backends;
using SwarmUI.Core;
using SwarmUI.Utils;
using System.Diagnostics;
using System.IO;
using System.Net.Http;

namespace Omnichar.SwarmTrainer;

/// <summary>Installs and runs a private Inline Core (the Omnichar engine) for training, reachable on loopback only.</summary>
public static class TrainerCore
{
    public const string ProjectName = "SwarmTraining";

    public static volatile string State = "unknown";

    public static int Port;

    static Process Running;

    static readonly SemaphoreSlim Lock = new(1, 1);

    static readonly ConcurrentQueue<string> LogLines = new();

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };

    public static string Root => Utilities.CombinePathWithAbsolute(Environment.CurrentDirectory, "dlbackend/omnichar");

    static string VenvPython => OperatingSystem.IsWindows() ? $"{Root}/venv/Scripts/python.exe" : $"{Root}/venv/bin/python";

    public static bool Installed => File.Exists(VenvPython) && File.Exists($"{Root}/.installed");

    public static bool IsRunning => Running is not null && !Running.HasExited && State == "running";

    public static string TrainedLorasFolder => Utilities.CombinePathWithAbsolute(Program.ServerSettings.Paths.ActualModelRoot,
        Program.ServerSettings.Paths.SDLoraFolder.Split(';')[0], "Omnichar");

    public static string[] RecentLog() => [.. LogLines];

    static void Log(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }
        LogLines.Enqueue(line.Length > 500 ? line[..500] : line);
        while (LogLines.Count > 200 && LogLines.TryDequeue(out _)) { }
    }

    public static string CurrentState() => State == "unknown" ? (Installed ? "stopped" : "not_installed") : State;

    /// <summary>A venv under dlbackend/omnichar holding omnichar-core with its training extras.</summary>
    public static async Task Install()
    {
        await Lock.WaitAsync();
        try
        {
            State = "installing";
            Directory.CreateDirectory(Root);
            // PyPI's Windows torch wheel is CPU-only; Core pins the same CUDA index in its own uv config.
            string[] torchIndex = OperatingSystem.IsWindows() ? ["--extra-index-url", "https://download.pytorch.org/whl/cu126"] : [];
            // uv first: stock Ubuntu's python3 cannot make a venv with pip until python3.X-venv is installed.
            if (Probe("uv", ["--version"]) is not null)
            {
                await RunToEnd("uv", ["venv", "--allow-existing", $"{Root}/venv"]);
                await RunToEnd("uv", ["pip", "install", "--python", VenvPython, "--upgrade", "omnichar-core[all]", .. torchIndex]);
            }
            else
            {
                string python = FindSystemPython() ?? throw new SwarmUserErrorException("Python 3.10 or newer was not found on PATH. Install it (or uv), then try again.");
                try
                {
                    await RunToEnd(python, ["-m", "venv", $"{Root}/venv"]);
                }
                catch (SwarmUserErrorException)
                {
                    throw new SwarmUserErrorException("Python could not create a virtual environment. On Ubuntu/Debian install python3-venv (or install uv), then try again.");
                }
                await RunToEnd(VenvPython, ["-m", "pip", "install", "--upgrade", "pip"]);
                await RunToEnd(VenvPython, ["-m", "pip", "install", "--upgrade", "omnichar-core[all]", .. torchIndex]);
            }
            File.WriteAllText($"{Root}/.installed", DateTimeOffset.UtcNow.ToString("o"));
            State = "stopped";
        }
        catch (Exception ex)
        {
            Log($"Install failed: {ex.Message}");
            State = "failed";
            throw;
        }
        finally
        {
            Lock.Release();
        }
    }

    public static async Task Start()
    {
        await Lock.WaitAsync();
        try
        {
            if (IsRunning)
            {
                return;
            }
            if (!Installed)
            {
                throw new SwarmUserErrorException("Install the Omnichar trainer first.");
            }
            State = "starting";
            Port = NetworkBackendUtils.GetNextPort();
            ProcessStartInfo start = new(VenvPython) { WorkingDirectory = Root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("-m");
            start.ArgumentList.Add("inline_core.server");
            // Loopback only: Core's /rpc has no auth of its own, so nothing off this machine may reach it.
            start.Environment["INLINE_HOST"] = "127.0.0.1";
            start.Environment["INLINE_PORT"] = $"{Port}";
            start.Environment["INLINE_MODELS_DIR"] = $"{Root}/models";
            start.Environment["INLINE_EXTRA_MODELS_DIRS"] = Path.GetFullPath(Program.ServerSettings.Paths.ActualModelRoot);
            start.Environment["INLINE_TRAINED_LORAS_DIR"] = TrainedLorasFolder;
            start.Environment["INLINE_CHARACTERS_DIR"] = OmnicharTrainerExtension.CharactersFolder;
            start.Environment["INLINE_DATA_DIR"] = $"{Root}/.inline";
            start.Environment["INLINE_ASSET_DIR"] = $"{Root}/.inline-assets";
            start.Environment["INLINE_STUDIO_DATA_DIR"] = $"{Root}/data";
            start.Environment["INLINE_STUDIO_WORKSPACE_DIR"] = $"{Root}/projects";
            Directory.CreateDirectory(TrainedLorasFolder);
            Running = Process.Start(start);
            Running.OutputDataReceived += (_, e) => Log(e.Data);
            Running.ErrorDataReceived += (_, e) => Log(e.Data);
            Running.BeginOutputReadLine();
            Running.BeginErrorReadLine();
            await WaitHealthy(TimeSpan.FromMinutes(3));
            State = "running";
            await EnsureProject();
        }
        catch (Exception ex)
        {
            Log($"Start failed: {ex.Message}");
            State = "failed";
            StopProcess();
            throw;
        }
        finally
        {
            Lock.Release();
        }
    }

    public static void Stop()
    {
        StopProcess();
        State = "unknown";
    }

    static void StopProcess()
    {
        try
        {
            if (Running is not null && !Running.HasExited)
            {
                // The whole tree: a training run is a child process of Core.
                Running.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex)
        {
            Log($"Stop: {ex.Message}");
        }
        Running = null;
    }

    static async Task WaitHealthy(TimeSpan limit)
    {
        DateTimeOffset until = DateTimeOffset.UtcNow + limit;
        while (DateTimeOffset.UtcNow < until)
        {
            if (Running.HasExited)
            {
                throw new SwarmUserErrorException("The Omnichar trainer exited while starting. See its log.");
            }
            try
            {
                using HttpResponseMessage response = await Http.GetAsync($"http://127.0.0.1:{Port}/v1/health");
                if (response.IsSuccessStatusCode)
                {
                    return;
                }
            }
            catch (HttpRequestException) { }
            await Task.Delay(1000);
        }
        throw new SwarmUserErrorException("The Omnichar trainer did not come up in time. See its log.");
    }

    /// <summary>Training is project-scoped in Core, so Swarm keeps one project of its own.</summary>
    static async Task EnsureProject()
    {
        string folder = $"{Root}/projects/{ProjectName}.inlinestudio";
        JObject result = Directory.Exists(folder)
            ? await Rpc("project:open", [folder])
            : await Rpc("project:create", [new JObject() { ["name"] = ProjectName }]);
        if (result["ok"]?.Value<bool>() != true)
        {
            throw new SwarmUserErrorException($"The trainer could not open its project: {result["error"]}");
        }
    }

    public static async Task<JObject> Rpc(string channel, JArray args)
    {
        JObject body = new() { ["channel"] = channel, ["args"] = args };
        using HttpResponseMessage response = await Http.PostAsync($"http://127.0.0.1:{Port}/rpc", new StringContent(body.ToString(), Encoding.UTF8, "application/json"));
        return JObject.Parse(await response.Content.ReadAsStringAsync());
    }

    public static async Task<JObject> Upload(string fileName, byte[] data)
    {
        using HttpResponseMessage response = await Http.PostAsync($"http://127.0.0.1:{Port}/upload?name={Uri.EscapeDataString(fileName)}", new ByteArrayContent(data));
        return JObject.Parse(await response.Content.ReadAsStringAsync());
    }

    static string FindSystemPython()
    {
        string[] candidates = OperatingSystem.IsWindows() ? ["py", "python"] : ["python3", "python"];
        return candidates.FirstOrDefault(c => Probe(c, ["-c", "import sys; print(sys.version_info >= (3, 10))"]) == "True");
    }

    /// <summary>Runs a quick command and returns its trimmed stdout, or null when it is not installed or fails.</summary>
    static string Probe(string exe, string[] args)
    {
        try
        {
            ProcessStartInfo probe = new(exe) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string arg in args)
            {
                probe.ArgumentList.Add(arg);
            }
            using Process p = Process.Start(probe);
            string output = p.StandardOutput.ReadToEnd().Trim();
            p.WaitForExit();
            return p.ExitCode == 0 ? output : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    static async Task RunToEnd(string exe, string[] args)
    {
        ProcessStartInfo start = new(exe) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string arg in args)
        {
            start.ArgumentList.Add(arg);
        }
        Log($"> {Path.GetFileName(exe)} {string.Join(' ', args)}");
        using Process p = Process.Start(start);
        p.OutputDataReceived += (_, e) => Log(e.Data);
        p.ErrorDataReceived += (_, e) => Log(e.Data);
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        await p.WaitForExitAsync(Program.GlobalProgramCancel);
        if (p.ExitCode != 0)
        {
            throw new SwarmUserErrorException($"{Path.GetFileName(exe)} exited with code {p.ExitCode}. See the trainer log.");
        }
    }
}
