using Ample.Plugins.Standard;

namespace Ample.Serendipity;

public static partial class SettingsCatalog
{
    static partial void AddPluginItems(List<SettingItem> items)
    {
        items.Add(new("Plugins", "Plugin support",
            "Run plugins of other makers (CLAP, VST3, legacy). A plugin is a program that runs with the rights of the Studio. "
            + "A song also has to switch plugins on (features { plugins on } in its composition line). Windows only for now. A change applies at the next start.",
            SettingKind.Toggle, 0, 0,
            _ => ForeignPlugins.PlatformSupported && ForeignPlugins.FileEnabled(), (_, v) => ForeignPlugins.SetMachineEnabled((bool)v)));
        items.Add(new("Plugins", "Plugin folders",
            "Folders that are searched for plugins. The folders this computer already has are listed; tick the ones to search, or add a folder.",
            SettingKind.Folders, 0, 0, _ => string.Empty, (_, _) => { }));
    }
}
