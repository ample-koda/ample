---
title: The talkbox
lead: A synth lead says the words of a voice track.
---
<h2 id="h">How it works</h2><p>The voice is analysed in short overlapping windows. The result shapes the sound on the audio input, so a saw lead seems to speak. The voice can be any track: a <code>speech</code> block, an <code>ai-voice</code> block fed by a <code>lyrics</code> block, or a recording. A voice track that only feeds the talkbox is not heard.</p>
<pre><code>speech voice at 1 for 4 {
  text "Ample. Ample."
}

talkbox talk {
  from lead.audio -&gt; audio
  from voice.audio -&gt; modulator
}</code></pre>
<p><code>level matched</code> (the default) brings the voice to a fixed average level, so a quiet voice still gives a full result. <code>limit on</code> keeps plosives from bursting out. <code>wet</code>, <code>dry</code> and <code>gain</code> set the levels. The result lags the voice by about 16 ms. The block is built, not played live.</p><p>See the <a href="#/blocks/talkbox"><code>talkbox</code></a> block.</p>
