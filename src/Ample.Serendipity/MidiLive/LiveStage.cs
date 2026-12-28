namespace Ample.Serendipity.MidiLive;

/// <summary>How far the sound of a target is that was chosen last (<see cref="LiveInstruments.StageOf"/>). It is a state of this moment: no take and no song has it.</summary>
public enum LiveStage
{
    /// <summary>Nobody plays, so no sound is made.</summary>
    None,

    /// <summary>It is being made: the keys play the sound before it, or a plugin that starts is silent.</summary>
    Preparing,

    /// <summary>The keys play the instrument alone: the effects, the gains and the mixer after it are being made.</summary>
    Playable,

    /// <summary>The effects, the gains and the mixer after it could not be made: the instrument plays alone, or with those of before a change.</summary>
    NoEffects,

    /// <summary>
    /// The keys play it with everything that comes after it for live playing. An effect that live playing leaves out (<see cref="LiveInstruments.EffectsOf"/> has the list)
    /// is not part of that.
    /// </summary>
    Ready,

    /// <summary>It could not be made, or its plugin did not start: the keys play another sound, or none.</summary>
    Failed,
}
