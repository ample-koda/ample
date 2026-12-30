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
        items.Add(new("Plugins", "Plugins started twice",
            "How many plugins of a song get a second copy at Play in Quick and Dynamic, so the first edit is heard sooner. A copy takes as much memory as the plugin itself. "
            + "Instruments go first. 0 to 32; 4 by default, 0 is off. Applies from the next Play.",
            SettingKind.Number, 0, PlaybackSettings.MaxSparePlugins,
            s => (double)s.Playback.SparePlugins,
            (s, v) =>
            {
                s.Playback.SparePlugins = (int)Math.Round(Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture));
                s.Playback.Normalize();
            }));
        items.Add(new("Plugins", "Plugin folders",
            "Folders that are searched for plugins. The folders this computer already has are listed; tick the ones to search, or add a folder.",
            SettingKind.Folders, 0, 0, _ => string.Empty, (_, _) => { }));
    }
}
