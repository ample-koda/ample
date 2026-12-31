// Options > Audio setup, with what a browser can do: the output device (where the browser lets a page choose it), the sample rate, the delay the browser
// reports and a test tone at -20 dB. A chosen device that is gone falls back to the system's device, and the Studio says so.
import { $, el, toast } from './ui.js';
import { leaveGoneDevice, onOutputDevice, outputDeviceId, playbackContext, playbackOutput, setOutputDevice } from './playback-volume.js';

const TONE_GAIN = 0.1;   // -20 dB

export const canChooseOutput = () => typeof globalThis.AudioContext?.prototype.setSinkId === 'function';

const devices = async () => await navigator.mediaDevices?.enumerateDevices?.() ?? [];
const outputs = async () => (await devices()).filter((device) => device.kind === 'audiooutput' && device.deviceId && device.deviceId !== 'default');

/** Back to the system's device when the chosen one is no longer there; called when the list of devices changes. */
export async function checkOutputDevice() {
  if (await leaveGoneDevice(devices)) toast('The chosen sound output is gone: the Studio plays on the output of the system.');
}

function tone() {
  const context = playbackContext();
  context.resume();
  const oscillator = context.createOscillator(), gain = context.createGain(), at = context.currentTime;
  oscillator.frequency.value = 440;
  gain.gain.setValueAtTime(0, at);
  gain.gain.linearRampToValueAtTime(TONE_GAIN, at + 0.05);
  gain.gain.setValueAtTime(TONE_GAIN, at + 0.95);
  gain.gain.linearRampToValueAtTime(0, at + 1);
  oscillator.connect(gain).connect(playbackOutput(context));
  oscillator.start(at); oscillator.stop(at + 1);
}

function facts() {
  const context = playbackContext();
  const delay = (context.baseLatency || 0) + (context.outputLatency || 0);
  return [
    ['Sample rate', `${context.sampleRate} Hz, stereo`],
    ['Delay', delay ? `${Math.round(delay * 1000)} ms, as the browser measures it` : 'This browser does not tell it.'],
  ];
}

async function deviceRow() {
  if (!canChooseOutput()) {
    return el('p', { className: 'note', textContent: 'This browser does not let a page choose the output device: choose it in the system settings.' });
  }
  const list = await outputs();
  const select = el('select', { id: 'audio-device' }, [
    el('option', { value: '', textContent: 'The output of the system' }),
    ...list.map((device, i) => el('option', { value: device.deviceId, textContent: device.label || `Output ${i + 1}` })),
  ]);
  select.setAttribute('aria-label', 'Output device');
  // the list can leave out the device that is heard: without a permission the browser names none
  const show = (id) => {
    if (id && ![...select.options].some((option) => option.value === id)) select.append(el('option', { value: id, textContent: 'The chosen output' }));
    select.value = id;
  };
  show(outputDeviceId());
  const stop = onOutputDevice((id) => { if (select.isConnected) show(id); else stop(); });
  select.onchange = async () => {
    try { await setOutputDevice(select.value); }
    catch (error) { select.value = outputDeviceId(); toast(`The browser does not open that device: ${error.message}`); }
  };
  const row = el('p', {}, [el('label', { htmlFor: 'audio-device', textContent: 'Output device ' }), select]);
  if (list.some((device) => !device.label)) row.append(el('span', { className: 'note', textContent: ' The browser gives no names to a page.' }));
  return row;
}

export async function openAudioSetup() {
  if ($('#audio-setup')?.open) return;
  $('#audio-setup')?.remove();
  const body = el('div', {});
  const dialog = el('dialog', { id: 'audio-setup', className: 'ask-dialog' }, [
    el('h3', { textContent: 'Audio setup' }), body,
    el('div', { className: 'row' }, [
      el('button', { type: 'button', textContent: 'Play a test tone', title: 'One second of 440 Hz at -20 dB', onclick: tone }),
      el('button', { type: 'button', className: 'primary', textContent: 'Close', onclick: () => dialog.close() }),
    ]),
  ]);
  dialog.setAttribute('aria-label', 'Audio setup');
  dialog.addEventListener('close', () => dialog.remove());
  document.body.append(dialog);
  dialog.showModal();
  const device = await deviceRow();
  body.replaceChildren(device, el('dl', { className: 'audio-facts' }, facts().flatMap(([name, value]) => [el('dt', { textContent: name }), el('dd', { textContent: value })])));
}
