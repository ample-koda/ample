using Ample.Tracker.Playing;

namespace Ample.Tracker;

public sealed partial record TrackerPlayOptions
{
    public partial string Identity => OptionRules.Text(this);
}
