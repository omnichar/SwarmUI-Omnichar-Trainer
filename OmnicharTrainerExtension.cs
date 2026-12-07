using SwarmUI.Accounts;
using SwarmUI.Core;
using SwarmUI.Utils;
using System.IO;

namespace Omnichar.SwarmTrainer;

/// <summary>A LoRA trainer tab driving a private, loopback-only Omnichar engine.</summary>
public class OmnicharTrainerExtension : Extension
{
    public static PermInfo PermTrain = Permissions.Register(new("omnichar_train", "[Omnichar] Train LoRAs",
        "Allows this user to install and run the Omnichar trainer, which uses the GPU for long stretches.",
        PermissionDefault.POWERUSERS, Permissions.GroupControl, PermSafetyLevel.UNTESTED));

    public override void OnPreInit()
    {
        ExtensionAuthor = "Omnichar";
        Description = "Train LoRAs on your own GPU from a SwarmUI tab, with Omnichar's training engine.";
        License = "MIT";
        ReadmeURL = "https://github.com/omnichar/SwarmUI-Omnichar-Trainer";
        ScriptFiles.Add("Assets/omnichar-trainer.js");
        StyleSheetFiles.Add("Assets/omnichar-trainer.css");
    }

    public override void OnInit()
    {
        TrainerAPI.Register();
    }

    public override void OnShutdown()
    {
        TrainerCore.Stop();
    }

    /// <summary>Swarm's characters folder; the engine writes a character it builds here, where the character extension reads it.</summary>
    public static string CharactersFolder
    {
        get
        {
            string folder = Utilities.CombinePathWithAbsolute(Program.ServerSettings.Paths.ActualModelRoot, "characters");
            Directory.CreateDirectory(folder);
            return folder;
        }
    }

    public static List<string> ListCharacters()
    {
        try
        {
            return [.. Directory.EnumerateFiles(CharactersFolder, "*.char", SearchOption.TopDirectoryOnly).Select(f => Path.GetFileName(f)).Order()];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
