---
title: Bars, beats and tempo
lead: Music counts in beats, and beats in bars. AMPLE counts bars.
---

<h2 id="b">Beat and bar</h2><p>A <b>beat</b> is the pulse you tap your foot to. Most songs count four beats in a <b>bar</b> (4/4). <code>tempo 96</code> is 96 beats per minute.</p>
<h2 id="a">At and for</h2><p><code>at 1 for 8</code> means: from bar 1, for 8 bars. A block lives in a stretch of bars.</p>{{pv {"title":"One bar of four beats","src":"drums","fx":"dry","p":{},"note":"Kick on 1 and 3, snare on 2 and 4, hi-hat on the eighth notes."}}}
<h2 id="t">For auto and a tail</h2><p><code>for auto</code> makes a block as long as the notes that feed it. A block that should ring on after its last note (a reverb, a held arp) says so with <code>tail</code>: <code>synth arp at 1 for 24 { tail 1bar ... }</code>, also <code>tail 2beats</code> or <code>tail 500ms</code>. With <code>for auto</code> the tail is added to the notes; with <code>for 24</code> the editor checks that the notes and the tail fill the 24 bars, and offers <i>Add tail</i> with the exact difference when they do not. A tail never changes the sound.</p>
