// SatieWebAudio.jslib: where Satie's sound goes in a WebGL build.
// Unity has no audio callback in the browser, so SatieCoreBehaviour renders the core a little
// ahead of the browser's audio clock and hands each piece here with the exact time it starts.
// Pieces scheduled back to back on the same clock join without a gap.
var SatieWebAudioLibrary = {
  // `stats` is for a developer's console (window.SatieWebAudio.stats): pieces and frames scheduled,
  // pieces that arrived after their time (heard as a click) and restarts after the sound ran dry.
  $SatieWeb: { context: null, own: false, out: null, wake: null, seen: null, end: 0, stats: { pieces: 0, frames: 0, late: 0, restarts: 0 } },

  // The audio context: Unity's own when the game has one (it is unlocked by the player's first
  // input along with the rest of the game's sound), else one of Satie's. Returns its sample rate.
  SatieWebAudio_Open: function () {
    var S = SatieWeb;
    if (!S.context) {
      var shared = (typeof WEBAudio !== 'undefined' && WEBAudio && WEBAudio.audioContext) ? WEBAudio.audioContext : null;
      if (shared) { S.context = shared; S.own = false; }
      else {
        var Ctor = window.AudioContext || window.webkitAudioContext;
        if (!Ctor) return 0;
        S.context = new Ctor();
        S.own = true;
      }
      // A browser starts a page's sound only after the player does something.
      S.wake = function () { if (S.context && S.context.state !== 'running') S.context.resume(); };
      ['pointerdown', 'keydown', 'touchend'].forEach(function (name) { window.addEventListener(name, S.wake); });
      S.out = S.context.createGain();
      S.out.connect(S.context.destination);
      // A hidden page (another tab in front, a covered window) is run about once a second by the
      // browser, far too seldom to feed the sound: fade out at once, and back in when it is seen.
      S.seen = function () {
        if (!S.context || !S.out) return;
        var gain = S.out.gain, now = S.context.currentTime;
        gain.cancelScheduledValues(now);
        gain.setTargetAtTime(document.hidden ? 0 : 1, now, document.hidden ? 0.01 : 0.04);
      };
      document.addEventListener('visibilitychange', S.seen);
      S.seen();
      if (typeof window !== 'undefined') window.SatieWebAudio = S;
    }
    return S.context.sampleRate;
  },

  // The audio clock in seconds, or -1 while the page cannot sound: the browser has not let it yet,
  // or it is hidden.
  SatieWebAudio_Time: function () {
    var S = SatieWeb;
    return S.context && S.context.state === 'running' && !document.hidden ? S.context.currentTime : -1;
  },

  // `frames` of interleaved stereo at `pointer`, to start at `when` on the audio clock.
  SatieWebAudio_Push: function (pointer, frames, when) {
    var S = SatieWeb;
    if (!S.context || frames < 1) return;
    var buffer = S.context.createBuffer(2, frames, S.context.sampleRate);
    var left = buffer.getChannelData(0), right = buffer.getChannelData(1), at = pointer >> 2;
    for (var i = 0; i < frames; i++) { left[i] = HEAPF32[at + 2 * i]; right[i] = HEAPF32[at + 2 * i + 1]; }
    var node = S.context.createBufferSource();
    node.buffer = buffer;
    node.connect(S.out);
    node.start(when);
    S.stats.pieces++;
    S.stats.frames += frames;
    if (when < S.context.currentTime) S.stats.late++;
    if (S.end > 0 && when > S.end + 0.001) S.stats.restarts++;
    S.end = when + frames / S.context.sampleRate;
  },

  // The component is gone: what was scheduled stops with it.
  SatieWebAudio_Close: function () {
    var S = SatieWeb;
    if (!S.context) return;
    if (S.out) S.out.disconnect();
    ['pointerdown', 'keydown', 'touchend'].forEach(function (name) { window.removeEventListener(name, S.wake); });
    document.removeEventListener('visibilitychange', S.seen);
    if (S.own) S.context.close();
    S.context = null; S.out = null; S.wake = null; S.seen = null; S.end = 0;
  }
};
autoAddDeps(SatieWebAudioLibrary, '$SatieWeb');
mergeInto(LibraryManager.library, SatieWebAudioLibrary);
