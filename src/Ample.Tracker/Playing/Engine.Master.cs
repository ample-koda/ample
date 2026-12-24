// After OpenMPT soundlib/Sndmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Playing;

// The global volume on the whole mix: behind the plugins and the FM chip, with a glide of its own.

internal sealed partial class Engine
{
    /// <summary>The whole mix at full volume: 256 times 4096.</summary>
    internal const int Whole = 1048576;

    /// <summary>What the whole mix has, so many frames before the end of the glide.</summary>
    private double MasterAt(int left)
    {
        double goal = Gi[G.MasterGoal] < 0 ? Gi[G.MasterFrom] : Gi[G.MasterGoal];
        return left <= 0 ? goal : goal - (goal - Gi[G.MasterFrom]) * left / Gi[G.MasterFrames];
    }

    /// <summary>Aims the glide at the global volume of this tick. The first one is there at once.</summary>
    private void AimMaster()
    {
        int goal = Score.ByMaster ? Gi[G.GlobalVolume] * 4096 : Whole, was = Gi[G.MasterGoal];
        if (goal == was) return;
        int now = (int)Math.Floor(MasterAt(Gi[G.MasterLeft]) + 0.5), ramp = goal > was ? Score.MasterUp : Score.MasterDown, frames = was < 0 ? 0 : ramp;
        if (frames > 0 && Score.Profile.Mix == MixLaw.Rc2)
        {
            // this law takes far longer, so that a step never clicks
            int most = Math.Max(50, 10000 / (ramp + 1)), way = Math.Abs(goal - now);
            while (way / frames > most) frames += ramp;
        }

        Gi[G.MasterFrom] = frames > 0 ? now : goal;
        Gi[G.MasterGoal] = goal;
        Gi[G.MasterLeft] = frames;
        Gi[G.MasterFrames] = frames;
    }

    /// <summary>The factor of the whole mix over the next frames; the glide itself moves with <see cref="MoveMaster"/>.</summary>
    internal void FillMaster(double[] curve, int at, int frames)
    {
        int left = Gi[G.MasterLeft];
        for (int i = 0; i < frames; i++) curve[at + i] = MasterAt(left - 1 - i) / Whole;
    }

    /// <summary>Goes on with the glide.</summary>
    internal void MoveMaster(int frames) => Gi[G.MasterLeft] = Math.Max(0, Gi[G.MasterLeft] - frames);
}
