using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Engine.Engine;

public sealed partial class BuildEngine
{
    static partial void PluginsOff(string blockType, AmpleDocument doc, ref string? reason) => reason = PluginPolicy.Off(blockType, doc);
}
