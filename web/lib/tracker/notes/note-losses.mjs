// The twin of src/Ample.Tracker/Notes/NoteLosses.cs: the same names, the same order of work, the same bits.
import { TrackerEffect, VolumeCommand, trackerNoteIsNote, trackerNoteIsParameter } from '../model/cell.mjs';
import { trackerLoss, trackerPlace } from '../model/enums.mjs';

// Counts what a song does that a list of notes cannot say, over the rows that are played.
export class NoteLosses {
  names = [];
  counts = [];
  places = [];
  static offsets = 'starts inside a sample';
  static volumes = 'changes of volume inside a note';
  static pans = 'changes of pan inside a note';
  static macros = 'filter and MIDI macros';

  // One more of a kind.
  add(what, place) {
    let at = this.names.indexOf(what);
    if (at < 0) {
      this.names.push(what);
      this.counts.push(1);
      this.places.push(place);
      return;
    }

    this.counts[at]++;
  }

  // The list, in the order the kinds were met.
  all() {
    let all = [];
    for (let i = 0; i < this.names.length; i++) all.push(trackerLoss('AMP7072', this.names[i], this.counts[i], this.places[i], true));
    return all;
  }

  // Looks at every cell of a row that is played.
  row(module, time) {
    if (time.pattern < 0 || time.pattern >= module.patterns.length) return;
    let pattern = module.patterns[time.pattern];
    if (time.row >= pattern.rows) return;
    for (let c = 1; c <= pattern.channels; c++) {
      let cell = pattern.cells[time.row * pattern.channels + c - 1];
      let what = NoteLosses.ofVolume(cell), more = NoteLosses.ofEffect(cell);
      if (trackerNoteIsParameter(cell.note)) {
        what = 'plugin parameters';
        more = '';
      }

      let place = trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, time.order, time.pattern, time.row, c);
      if (what.length > 0) this.add(what, place);
      if (more.length > 0 && more !== what) this.add(more, place);
    }
  }

  static ofVolume(cell) {
    switch (cell.volumeCommand) {
      case VolumeCommand.Volume:
        return trackerNoteIsNote(cell.note) ? '' : NoteLosses.volumes;
      case VolumeCommand.Panning:
        return trackerNoteIsNote(cell.note) ? '' : NoteLosses.pans;
      case VolumeCommand.SlideUp:
      case VolumeCommand.SlideDown:
      case VolumeCommand.FineUp:
      case VolumeCommand.FineDown:
        return NoteLosses.volumes;
      case VolumeCommand.PanLeft:
      case VolumeCommand.PanRight:
        return NoteLosses.pans;
      case VolumeCommand.Cue:
        return NoteLosses.offsets;
      default:
        return '';
    }
  }

  static ofEffect(cell) {
    let note = trackerNoteIsNote(cell.note);
    switch (cell.effect) {
      case TrackerEffect.Offset:
        return NoteLosses.offsets;
      case TrackerEffect.VolumeSlide:
      case TrackerEffect.TonePortamentoVolumeSlide:
      case TrackerEffect.VibratoVolumeSlide:
      case TrackerEffect.Tremolo:
      case TrackerEffect.Tremor:
      case TrackerEffect.ChannelVolumeSlide:
      case TrackerEffect.GlobalVolume:
      case TrackerEffect.GlobalVolumeSlide:
        return NoteLosses.volumes;
      case TrackerEffect.Volume:
      case TrackerEffect.ChannelVolume:
        return note ? '' : NoteLosses.volumes;
      case TrackerEffect.Retrigger:
        return cell.param >= 16 ? NoteLosses.volumes : '';
      case TrackerEffect.PanningSlide:
      case TrackerEffect.Panbrello:
        return NoteLosses.pans;
      case TrackerEffect.Panning8:
        return note ? '' : NoteLosses.pans;
      case TrackerEffect.Macro:
      case TrackerEffect.MacroSmooth:
        return NoteLosses.macros;
      case TrackerEffect.EnvelopePosition:
        return 'jumps in an envelope';
      case TrackerEffect.ModExtended:
        return NoteLosses.ofModExtended(cell.param >> 4, note);
      case TrackerEffect.S3mExtended:
        return NoteLosses.ofS3mExtended(cell.param, note);
      default:
        return '';
    }
  }

  static ofModExtended(sub, note) {
    if (sub === 10 || sub === 11) return NoteLosses.volumes;
    if (sub === 8) return note ? '' : NoteLosses.pans;
    return sub === 15 ? 'changes of the sample itself' : '';
  }

  static ofS3mExtended(param, note) {
    let sub = param >> 4;
    if (sub === 8) return note ? '' : NoteLosses.pans;
    if (sub === 10) return NoteLosses.offsets;
    if (param === 0x9F || param === 0x9E) return 'changes of direction in a sample';
    return param === 0x91 ? 'surround' : '';
  }
}
