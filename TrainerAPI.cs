using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SwarmUI.Accounts;
using SwarmUI.Utils;
using SwarmUI.WebAPI;
using System.IO;

namespace Omnichar.SwarmTrainer;

/// <summary>Swarm API routes for the Trainer tab; the browser never talks to Inline Core directly.</summary>
public static class TrainerAPI
{
    /// <summary>Channels that take a server path or fetch from the network stay off, so a user cannot point Core at the host's disk.</summary>
    public static readonly HashSet<string> AllowedChannels =
    [
        "training:listDatasets", "training:createDataset", "training:updateDataset", "training:listItems",
        "training:removeItem", "training:setCaption", "training:autoCaption", "training:captioners",
        "training:listRuns", "training:start", "training:resume", "training:cancel", "training:discard",
        "training:status", "training:live", "training:snapshots", "training:exportSnapshot",
        "characters:list", "models:requirements", "models:download"
    ];

    /// <summary>The model channels serve only the trainer's base weights: Core's fixed component list, never a URL.</summary>
    public const string TrainerNodeType = "train/lora";

    public static readonly HashSet<string> ImageExtensions = [".png", ".jpg", ".jpeg", ".webp"];

    public const int MaxArgsChars = 64 * 1024;

    public const int MaxUploadBytes = 32 * 1024 * 1024;

    public static void Register()
    {
        API.RegisterAPICall(OmnicharTrainerStatus, false, OmnicharTrainerExtension.PermTrain);
        API.RegisterAPICall(OmnicharTrainerInstall, true, OmnicharTrainerExtension.PermTrain);
        API.RegisterAPICall(OmnicharTrainerStart, true, OmnicharTrainerExtension.PermTrain);
        API.RegisterAPICall(OmnicharTrainerStop, true, OmnicharTrainerExtension.PermTrain);
        API.RegisterAPICall(OmnicharTrainerCall, true, OmnicharTrainerExtension.PermTrain);
        API.RegisterAPICall(OmnicharTrainerUpload, true, OmnicharTrainerExtension.PermTrain);
    }

    public static async Task<JObject> OmnicharTrainerStatus(Session session, bool include_log = false)
    {
        JObject result = new()
        {
            ["state"] = TrainerCore.CurrentState(),
            ["lora_folder"] = "Lora/Omnichar",
            ["characters"] = new JArray(OmnicharTrainerExtension.ListCharacters())
        };
        if (include_log)
        {
            result["log"] = new JArray(TrainerCore.RecentLog().TakeLast(60));
        }
        return result;
    }

    public static async Task<JObject> OmnicharTrainerInstall(Session session)
    {
        string state = TrainerCore.CurrentState();
        if (state is "installing" or "starting")
        {
            return new JObject() { ["error"] = "The trainer is busy; wait for it to finish." };
        }
        Logs.Info($"[Omnichar] User {session.User.UserID} started the trainer install.");
        _ = Task.Run(async () =>
        {
            try { await TrainerCore.Install(); }
            catch (Exception ex) { Logs.Error($"[Omnichar] Trainer install failed: {ex.Message}"); }
        });
        return new JObject() { ["success"] = true };
    }

    public static async Task<JObject> OmnicharTrainerStart(Session session)
    {
        _ = Task.Run(async () =>
        {
            try { await TrainerCore.Start(); }
            catch (Exception ex) { Logs.Error($"[Omnichar] Trainer start failed: {ex.Message}"); }
        });
        return new JObject() { ["success"] = true };
    }

    public static async Task<JObject> OmnicharTrainerStop(Session session)
    {
        TrainerCore.Stop();
        return new JObject() { ["success"] = true };
    }

    public static async Task<JObject> OmnicharTrainerCall(Session session, string channel, string args = "[]")
    {
        if (!AllowedChannels.Contains(channel))
        {
            return new JObject() { ["error"] = $"Channel '{channel}' is not available from SwarmUI." };
        }
        if (!TrainerCore.IsRunning)
        {
            return new JObject() { ["error"] = "The Omnichar trainer is not running. Start it first." };
        }
        if (args.Length > MaxArgsChars)
        {
            return new JObject() { ["error"] = "Request too large." };
        }
        JArray parsed;
        try
        {
            parsed = JArray.Parse(args);
        }
        catch (JsonException)
        {
            return new JObject() { ["error"] = "Arguments must be a JSON array." };
        }
        if (channel.StartsWith("models:") && parsed.FirstOrDefault()?.ToString() != TrainerNodeType)
        {
            return new JObject() { ["error"] = "Only the trainer's base models can be fetched from SwarmUI." };
        }
        if (channel is "training:start" or "training:resume")
        {
            // Hand the GPU over: Swarm's Comfy backends drop their models before a run claims VRAM.
            await BackendAPI.FreeBackendMemory(null, false);
        }
        return Envelope(await TrainerCore.Rpc(channel, parsed));
    }

    public static async Task<JObject> OmnicharTrainerUpload(Session session, string dataset_id, string file_name, string data)
    {
        if (!TrainerCore.IsRunning)
        {
            return new JObject() { ["error"] = "The Omnichar trainer is not running. Start it first." };
        }
        string original = Path.GetFileName(file_name ?? "");
        string extension = Path.GetExtension(original).ToLowerInvariant();
        if (!ImageExtensions.Contains(extension))
        {
            return new JObject() { ["error"] = "Only PNG, JPEG and WebP images can be added to a dataset." };
        }
        // StrictFilenameClean drops every '.', so the stem is cleaned apart from its extension; it permits '/', which is then flattened.
        string stem = Utilities.StrictFilenameClean(Path.GetFileNameWithoutExtension(original)).Replace('/', '_');
        string name = $"{(string.IsNullOrWhiteSpace(stem) ? "image" : stem)}{extension}";
        if (string.IsNullOrWhiteSpace(dataset_id) || dataset_id.Length > 100)
        {
            return new JObject() { ["error"] = "Pick a dataset first." };
        }
        int comma = data?.IndexOf(',') ?? -1;
        string base64 = comma >= 0 ? data[(comma + 1)..] : data ?? "";
        // Base64 is 4 chars per 3 bytes; refusing before decoding keeps a huge body from being allocated twice.
        if (base64.Length > MaxUploadBytes / 3 * 4 + 4)
        {
            return new JObject() { ["error"] = "Image is larger than 32 MB." };
        }
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return new JObject() { ["error"] = "Image data is not valid base64." };
        }
        JObject uploaded = await TrainerCore.Upload(name, bytes);
        string assetId = uploaded["value"]?["id"]?.ToString();
        if (uploaded["ok"]?.Value<bool>() != true || string.IsNullOrEmpty(assetId))
        {
            return new JObject() { ["error"] = $"Upload failed: {uploaded["error"] ?? "no asset was created"}" };
        }
        return Envelope(await AppendItem(dataset_id, assetId));
    }

    static readonly SemaphoreSlim DatasetLock = new(1, 1);

    /// <summary>Core's addItems/commitStaged replace the dataset with what is passed, so the current rows go back in with their captions.</summary>
    static async Task<JObject> AppendItem(string datasetId, string assetId)
    {
        await DatasetLock.WaitAsync();
        try
        {
            JObject current = await TrainerCore.Rpc("training:listItems", [datasetId]);
            if (current["ok"]?.Value<bool>() != true)
            {
                return current;
            }
            JArray rows = [];
            foreach (JToken item in current["value"] as JArray ?? [])
            {
                rows.Add(new JObject() { ["assetId"] = item["assetId"], ["caption"] = item["caption"], ["referenceAssetId"] = item["referenceAssetId"] });
            }
            JObject staged = await TrainerCore.Rpc("training:stageAssets", [new JArray(assetId)]);
            if (staged["ok"]?.Value<bool>() != true)
            {
                return staged;
            }
            foreach (JToken row in staged["value"] as JArray ?? [])
            {
                rows.Add(row);
            }
            return await TrainerCore.Rpc("training:commitStaged", [datasetId, rows]);
        }
        finally
        {
            DatasetLock.Release();
        }
    }

    /// <summary>Core's {ok, value | error} becomes Swarm's {value} or {error}, which genericRequest already shows.</summary>
    static JObject Envelope(JObject core)
    {
        return core["ok"]?.Value<bool>() == true
            ? new JObject() { ["value"] = core["value"] }
            : new JObject() { ["error"] = core["error"]?.ToString() ?? "The trainer returned an error." };
    }
}
