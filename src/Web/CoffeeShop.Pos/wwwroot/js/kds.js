// Browser services of the barista display (T21): sounds, screen wake lock, per-device settings.

let audio;
let wakeLock;
let wantAwake = false;

function context() {
  audio ??= new AudioContext();
  return audio;
}

// Browsers start audio muted until the first touch: the display resumes it on any tap.
export function unlockAudio() {
  const ctx = context();
  if (ctx.state === 'suspended') {
    return ctx.resume().then(() => ctx.state === 'running');
  }
  return Promise.resolve(ctx.state === 'running');
}

export function audioReady() {
  return audio?.state === 'running';
}

function tone(ctx, frequency, start, duration, type) {
  const osc = ctx.createOscillator();
  const gain = ctx.createGain();
  osc.type = type;
  osc.frequency.value = frequency;
  gain.gain.setValueAtTime(0.0001, start);
  gain.gain.exponentialRampToValueAtTime(0.4, start + 0.02);
  gain.gain.exponentialRampToValueAtTime(0.0001, start + duration);
  osc.connect(gain).connect(ctx.destination);
  osc.start(start);
  osc.stop(start + duration + 0.05);
}

// 'NewTicket': a rising two-note chime. 'Cancelled': two low buzzes.
export function play(sound) {
  const ctx = context();
  if (ctx.state !== 'running') {
    return false;
  }
  const t = ctx.currentTime;
  if (sound === 'Cancelled') {
    tone(ctx, 220, t, 0.25, 'square');
    tone(ctx, 196, t + 0.3, 0.35, 'square');
  } else {
    tone(ctx, 880, t, 0.35, 'sine');
    tone(ctx, 1318.5, t + 0.18, 0.5, 'sine');
  }
  return true;
}

async function acquire() {
  if (!wantAwake || !('wakeLock' in navigator) || document.visibilityState !== 'visible') {
    return;
  }
  try {
    wakeLock = await navigator.wakeLock.request('screen');
  } catch {
    wakeLock = undefined; // low battery or not allowed: the display just may sleep
  }
}

// Keeps the screen on; the lock is lost when the tab is hidden, so it is taken again when it shows.
export async function keepAwake() {
  if (!wantAwake) {
    wantAwake = true;
    document.addEventListener('visibilitychange', acquire);
  }
  await acquire();
  return wakeLock !== undefined && !wakeLock.released;
}

export function getSetting(key) {
  try {
    return localStorage.getItem(key);
  } catch {
    return null;
  }
}

export function setSetting(key, value) {
  try {
    localStorage.setItem(key, value);
  } catch {
    // private mode: the setting lasts until reload
  }
}
