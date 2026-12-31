/* The screen: layers, sliders, Surprise me, preview, and making the photo or video. */
'use strict';

const STYLES = [
  ['Vivid', 'Vivid blend', 'Blends every layer, then restores colour and contrast.'],
  ['Detail', 'Detail fusion', 'Keeps the sharpest edges and textures from every layer.'],
  ['Patchwork', 'Soft patchwork', 'Each area comes mostly from one layer, with soft transitions.'],
  ['Stripes', 'Stripes', 'Soft bands, one per layer.'],
  ['Rings', 'Rings', 'Soft circles from the centre out, one per layer.'],
  ['Plain', 'Plain average', 'The ordinary average. Honest, and often muted.'],
  ['Exposure', 'Long exposure', 'Averages the light, as a camera shutter would.'],
  ['Median', 'Median', 'Keeps what most layers agree on. Best with 3 or more.'],
  ['Lighten', 'Light trails', 'Brightest pixel wins.'],
  ['Darken', 'Shadows', 'Darkest pixel wins.'],
  ['Screen', 'Glow', 'Stacks light on light, like projecting slides together.'],
  ['Standout', 'Standout', 'Each pixel comes from the layer that differs most from the rest.']];

const EFFECTS = [
  ['none', 'Blend only', 'Just the blend style above, with any finishing touches.'],
  ['pixels', 'Pixel swap', 'B shows through A wherever the chosen rule says so.'],
  ['time', 'Time warp', 'Parts of A run late: the rule decides how far back in time each pixel comes from. Needs a video as A.'],
  ['push', 'Displace', 'The rule bends and pushes A around.'],
  ['detail', 'Ghost detail', 'The broad shapes of one with the fine texture of the other.'],
  ['colour', 'Repaint', 'A repainted in the colours of B.'],
  ['mosaic', 'Living mosaic', 'A rebuilt out of tiny tiles cut from B.'],
  ['smear', 'Flow smear', 'B is dragged along by the movement in A, like a datamosh. Needs a video as A.']];

/* name, number used by the engine, needs a video */
const DRIVERS = [['Brightness', 0], ['Colour', 1], ['Edges', 2], ['Movement', 3, true], ['Sound', 4, true], ['Waves', 5], ['Rings', 6], ['Spiral', 7],
  ['Checkers', 8], ['Cells', 9], ['Fractal', 10], ['Clouds', 11], ['Slit scan', 12], ['Game of Life', 13]];

const MASKED = ['Patchwork', 'Stripes', 'Rings'], SMART = ['Vivid', 'Detail', ...MASKED];
const styled = () => S.effect === 'none' || layers.length > 2;       // does the blend style affect the picture?
const fxIs = (...names) => () => names.includes(S.effect);
const drv = (...numbers) => () => S.effect !== 'none' && numbers.includes(S.driver);

/* [id, label, min, max, step, default, shown when] */
const GROUPS = [
  ['Blend style', [
    ['boost', 'Colour and contrast boost', 0, 2, 0.05, 1, () => styled() && SMART.includes(S.mode)],
    ['patchScale', 'Number of patches or bands', 0.4, 5, 0.1, 1, () => styled() && MASKED.includes(S.mode)],
    ['patchSoft', 'Edge softness', 0.02, 1, 0.02, 0.3, () => styled() && MASKED.includes(S.mode)],
    ['stripeAngle', 'Stripe angle', 0, 180, 5, 0, () => styled() && S.mode === 'Stripes'],
    ['motion', 'Movement during video', 0, 2, 0.05, 0.35, () => styled() && MASKED.includes(S.mode)]]],
  ['Effect strength and shape', [
    ['amount', 'Amount', 0, 1.5, 0.05, 1, () => S.effect !== 'none'],
    ['threshold', 'Cut-off point', 0, 1, 0.01, 0.5, () => S.effect !== 'none'],
    ['softness', 'Softness', 0, 0.5, 0.01, 0.3, () => S.effect !== 'none'],
    ['invert_mask', 'Flip the rule', 0, 1, 1, 0, () => S.effect !== 'none'],
    ['scale', 'Rule size or sensitivity', 0.2, 4, 0.05, 1, () => S.effect !== 'none'],
    ['speed', 'Pattern speed', 0, 4, 0.05, 1, drv(5, 6, 7, 8, 9, 10, 11, 12)],
    ['angle', 'Pattern angle', 0, 360, 5, 0, drv(5, 7, 8, 9, 10, 11, 12)],
    ['warp', 'Pattern wobble', 0, 1, 0.02, 0, drv(5, 6, 7, 8, 9, 10, 11, 12)],
    ['hue', 'Which colour', 0, 360, 5, 30, drv(1)],
    ['lifeCell', 'Cell size', 2, 24, 1, 6, drv(13)],
    ['lifeSpeed', 'Generations per frame', 1, 6, 1, 1, drv(13)],
    ['lifeSeed', 'Seeding from edges', 0, 2, 0.05, 0.5, drv(13)],
    ['lifeFade', 'Ghost cells linger', 0, 0.98, 0.02, 0.85, drv(13)],
    ['soundPush', 'React to sound', 0, 1, 0.02, 0, () => S.effect !== 'none' && hasVideo()]]],
  ['This effect', [
    ['other', 'Mix in the rest of B', 0, 1, 0.02, 0, fxIs('time', 'push', 'detail', 'colour')],
    ['timeDepth', 'How far back in time (seconds)', 0.2, 4, 0.1, 1.2, fxIs('time')],
    ['rainbow', 'Colour split through time', 0, 1, 0.02, 0, fxIs('time')],
    ['timeSmooth', 'Smooth between moments', 0, 1, 1, 1, fxIs('time')],
    ['pushAngle', 'Push direction', 0, 360, 5, 0, fxIs('push')],
    ['pushSwirl', 'Push twist', 0, 2, 0.05, 0.5, fxIs('push')],
    ['split', 'Detail size', 1, 6, 1, 4, fxIs('detail')],
    ['hueTurn', 'Turn the hues', -180, 180, 5, 0, fxIs('colour')],
    ['tiles', 'Tiles across', 8, 120, 2, 40, fxIs('mosaic')],
    ['bank', 'Choice of tiles', 4, 24, 1, 14, fxIs('mosaic')],
    ['variety', 'Tile variety', 0, 1, 0.02, 0.2, fxIs('mosaic')],
    ['tint', 'Tint tiles to match', 0, 1, 0.02, 0.6, fxIs('mosaic')],
    ['gap', 'Tile gaps', 0, 1, 0.02, 0.15, fxIs('mosaic')],
    ['smear', 'Drag strength', 0, 4, 0.05, 1.3, fxIs('smear')],
    ['refresh', 'Refresh rate', 0, 0.3, 0.005, 0.03, fxIs('smear')],
    ['block', 'Blockiness', 1, 48, 1, 12, fxIs('smear')]]],
  ['Shape and space', [
    ['kaleido', 'Kaleidoscope slices', 1, 16, 1, 1],
    ['kaleidoTurn', 'Kaleidoscope turn', 0, 360, 5, 0],
    ['mirrorX', 'Mirror left to right', 0, 1, 1, 0],
    ['mirrorY', 'Mirror top to bottom', 0, 1, 1, 0],
    ['zoomOut', 'Zoom', 0.3, 3, 0.05, 1],
    ['swirl', 'Swirl', -2, 2, 0.05, 0],
    ['ripple', 'Ripple', 0, 1, 0.02, 0],
    ['rippleSize', 'Ripple tightness', 0.2, 4, 0.1, 1],
    ['pixelate', 'Pixelate', 1, 60, 1, 1]]],
  ['Colour and texture', [
    ['hueShift', 'Hue shift', -180, 180, 5, 0],
    ['saturation', 'Saturation', 0, 2.5, 0.05, 1],
    ['brightness', 'Brightness', -0.4, 0.4, 0.01, 0],
    ['contrast', 'Contrast', 0.4, 2.2, 0.05, 1],
    ['chroma', 'Colour fringing', 0, 1, 0.02, 0],
    ['glow', 'Edge glow', 0, 1, 0.02, 0],
    ['solarise', 'Solarise', 0, 1, 0.02, 0],
    ['posterize', 'Poster levels (1 is off)', 1, 12, 1, 1],
    ['invert', 'Negative', 0, 1, 0.02, 0],
    ['scanlines', 'Scan lines', 0, 1, 0.02, 0],
    ['grain', 'Film grain', 0, 1, 0.02, 0],
    ['vignette', 'Dark corners', 0, 1, 0.02, 0]]],
  ['Trails and feedback', [
    ['trail', 'Trail length', 0, 0.97, 0.01, 0],
    ['trailKind', 'Trail type: fade, light, dark, glow', 0, 3, 1, 0],
    ['trailZoom', 'Trail zoom', 0.9, 1.1, 0.005, 1],
    ['trailTurn', 'Trail spin', -6, 6, 0.25, 0],
    ['trailDrift', 'Trail drift', -1, 1, 0.05, 0]]]];

const LAYER_SLIDERS = [['strength', 'Strength', 0, 2, 0.05, 1], ['zoom', 'Zoom', 0.3, 3, 0.05, 1], ['x', 'Move sideways', -0.5, 0.5, 0.01, 0],
  ['y', 'Move up or down', -0.5, 0.5, 0.01, 0], ['turn', 'Turn (degrees)', -180, 180, 1, 0], ['speed', 'Playback speed', 0.25, 3, 0.05, 1], ['delay', 'Start offset (seconds)', 0, 10, 0.1, 0]];

const $ = id => document.getElementById(id);
const el = (tag, props, ...kids) => { const e = Object.assign(document.createElement(tag), props || {}); e.append(...kids); return e; };
const defaults = () => Object.fromEntries(GROUPS.flatMap(g => g[1]).map(s => [s[0], s[5]]));
const S = { mode: 'Vivid', effect: 'none', driver: 0, from: 'a', seed: 1, p: defaults() };
let layers = [], rendering = false, cancelled = false, result = null, engine = null, engineError = '';
const hasVideo = () => layers.some(l => l.video);
try { engine = MergeEngine.create(); } catch (e) { engineError = e.message; }

/* ---- keep settings when the page is updated ---- */
const hot = window.claude?.hot;
const snapshotState = () => JSON.parse(JSON.stringify(S));
hot?.snapshot(snapshotState);
function restore(data) {
  if (!data || !data.p) return;
  Object.assign(S, data, { p: { ...defaults(), ...data.p } });
}

/* ---------- reading files ---------- */
const once = (target, name, ms) => new Promise((ok, no) => {
  const t = setTimeout(() => { done(); no(new Error('Timed out reading the file.')); }, ms || 20000);
  const yes = () => { done(); ok(); }, bad = () => { done(); no(new Error('This file type cannot be read here.')); };
  function done() { clearTimeout(t); target.removeEventListener(name, yes); target.removeEventListener('error', bad); }
  target.addEventListener(name, yes); target.addEventListener('error', bad);
});
const fresh = o => Object.assign(o, Object.fromEntries(LAYER_SLIDERS.map(s => [s[0], s[5]])), { flip: false });

async function open(file) {
  const url = URL.createObjectURL(file);
  const video = file.type.startsWith('video/') || /\.(mp4|mov|m4v|webm)$/i.test(file.name);
  if (!video) {
    const img = new Image(); img.src = url;
    try { await img.decode(); } catch (e) { URL.revokeObjectURL(url); throw new Error('Could not read ' + file.name + '.'); }
    /* through a canvas, so the camera's rotation is applied and huge pictures fit on the graphics chip */
    const k = Math.min(1, (engine?.maxSize || 4096) / Math.max(img.naturalWidth, img.naturalHeight));
    const c = el('canvas', { width: Math.round(img.naturalWidth * k), height: Math.round(img.naturalHeight * k) });
    c.getContext('2d').drawImage(img, 0, 0, c.width, c.height);
    return fresh({ name: file.name, file, url, video: false, media: c, w: c.width, h: c.height, seconds: 0 });
  }
  const v = el('video', { muted: true, playsInline: true, preload: 'auto' });
  v.src = url;
  const ready = once(v, 'loadeddata'); v.load();
  try { await v.play(); v.pause(); } catch (e) {}
  if (v.readyState < 2) await ready; else ready.catch(() => {});
  if (!v.videoWidth) throw new Error('Could not read ' + file.name + '.');
  return fresh({ name: file.name, file, url, video: true, media: v, w: v.videoWidth, h: v.videoHeight, seconds: isFinite(v.duration) ? v.duration : 5 });
}
async function seek(layer, t) {
  const v = layer.media, d = layer.seconds;
  t = Math.max(0, t * layer.speed + layer.delay);
  t = d > 0.2 ? t % (d - 0.05) : 0;
  if (Math.abs(v.currentTime - t) < 0.001 && v.readyState >= 2) return;
  const done = once(v, 'seeked'); v.currentTime = t; await done;
}

/* ---------- sound ---------- */
const soundCache = new WeakMap();
async function soundOf(layer) {
  if (soundCache.has(layer)) return soundCache.get(layer);
  const Ctx = window.AudioContext || window.webkitAudioContext;
  let out = null;
  if (Ctx) {
    const ctx = new Ctx();
    try {
      const buffer = await ctx.decodeAudioData(await layer.file.arrayBuffer());
      /* loudness 30 times a second, and how sharply it rises (the beats) */
      const data = buffer.getChannelData(0), step = Math.floor(buffer.sampleRate / 30), loud = [], beat = [];
      for (let i = 0; i + step <= data.length; i += step) { let q = 0; for (let j = i; j < i + step; j++) q += data[j] * data[j]; loud.push(Math.sqrt(q / step)); }
      const max = Math.max(1e-4, ...loud);
      let tail = 0, before = 0;
      for (let i = 0; i < loud.length; i++) { loud[i] /= max; tail = Math.max(tail * 0.8, Math.max(0, loud[i] - before) * 3); before = loud[i]; beat.push(Math.min(1, tail)); }
      out = { buffer, loud, beat };
    } catch (e) {}
    finally { ctx.close().catch(() => {}); }
  }
  soundCache.set(layer, out);
  return out;
}

/* ---------- building a frame ---------- */
const sizeFor = (side, even) => {
  const b = layers[0], s = Math.min(1, side / Math.max(b.w, b.h));
  let w = Math.max(16, Math.round(b.w * s)), h = Math.max(16, Math.round(b.h * s));
  if (even) { w &= ~1; h &= ~1; }
  return [w, h];
};
function length() {
  const d = layers[0].video ? layers[0].seconds / layers[0].speed : Math.max(...layers.filter(l => l.video).map(l => l.seconds / l.speed));
  return Math.min(d || 5, +$('seconds').value);
}
/* the frames remembered for time warp, within about 160 MB of graphics memory */
function historyFor(w, h, fps) {
  const most = Math.max(2, Math.min(96, Math.floor(160e6 / (w * h * 4))));
  const wanted = Math.max(2, Math.round(S.p.timeDepth * fps));
  const slots = Math.min(most, wanted);
  return { slots, every: Math.max(1, Math.round(wanted / slots)) };
}
const isStateful = () => S.effect === 'smear' || S.effect === 'time' || S.p.trail > 0 || (S.effect !== 'none' && (S.driver === 3 || S.driver === 13));

const uploaded = new WeakMap();   // photos are uploaded once, video frames every time
async function frame(job, st, t, sound) {
  for (const l of layers) {
    if (l.video) { await seek(l, t); engine.upload(l, l.media, l.w, l.h); }
    else if (!uploaded.has(l)) { engine.upload(l, l.media, l.w, l.h); uploaded.set(l, true); }
  }
  const at = sound ? Math.floor(t * 30) : 0;
  engine.render({
    ...job, time: t, loud: sound?.loud[at % sound.loud.length] || 0, beat: sound?.beat[at % sound.beat.length] || 0,
    layers: layers.map(l => ({ key: l, strength: l.strength, zoom: l.zoom, x: l.x, y: l.y, turn: l.turn * Math.PI / 180, flip: l.flip })),
  }, st);
}
function jobFor(w, h, history, extra) {
  return { w, h, history, contain: $('fit').value === 'contain', p: { ...S.p }, mode: S.mode, effect: S.effect, driver: S.driver, from: S.from, seed: S.seed,
    moving: hasVideo() && S.p.motion > 0, ...extra };
}
const needsSound = () => S.effect !== 'none' && (S.driver === 4 || S.p.soundPush > 0) && hasVideo();

/* One still at time t. Effects that remember things are run for a few frames first. */
async function still(side, t, extra, stale) {
  const [w, h] = sizeFor(side);
  const job = jobFor(w, h, null, extra);
  const st = engine.newState();
  const speaker = needsSound() && layers.find(l => l.video);
  const sound = speaker ? await soundOf(speaker) : null;
  const warm = job.effect === 'none' && !job.p.trail ? 1 : isStateful() ? 12 : 1;
  const span = job.effect === 'time' ? job.p.timeDepth : warm / +$('fps').value;
  job.history = { slots: Math.max(2, warm), every: 1 };
  try {
    for (let i = 0; i < warm; i++) {
      if (stale && stale()) return null;
      await frame(job, st, hasVideo() ? Math.max(0, t - span * (warm - 1 - i) / Math.max(1, warm - 1)) : t - (warm - 1 - i) / 24, sound);
    }
    const c = el('canvas', { width: w, height: h });
    c.getContext('2d').drawImage(engine.canvas, 0, 0);
    return c;
  } finally { engine.release(st); }
}

/* Video elements and the engine are shared, so only one job uses them at a time. */
let chain = Promise.resolve();
const inTurn = job => { const p = chain.then(job); chain = p.catch(() => {}); return p; };

/* ---------- preview and contact sheet ---------- */
let timer, run = 0, sheetKey = '';
function refresh() { run++; clearTimeout(timer); timer = setTimeout(() => preview(run), 180); }
async function preview(mine) {
  if (rendering) return;
  const stage = $('stage');
  if (engineError) { $('error').textContent = engineError; return; }
  if (layers.length < 2) {
    stage.replaceChildren(el('p', { textContent: layers.length ? 'Add at least one overlay.' : 'Add a base and at least one overlay. Photos and videos both work.' }));
    for (const b of $('sheet').children) b.firstChild.getContext('2d').clearRect(0, 0, 999, 999);
    sheetKey = '';
    return;
  }
  stage.querySelector('.busy')?.remove();
  stage.append(el('div', { className: 'busy', textContent: 'Updating preview' }));
  const t = hasVideo() ? +$('time').value : 2;
  const stale = () => mine !== run || rendering;
  try {
    await inTurn(async () => {
      if (stale()) return;
      const c = await still(S.effect === 'none' && !S.p.trail ? 640 : 480, t, null, stale);
      if (c && !stale()) { stage.replaceChildren(c); $('error').textContent = ''; }
    });
    /* the thumbnails only show the blend style, so redraw them only when that could change */
    const key = JSON.stringify([layers.map(l => [l.name, ...LAYER_SLIDERS.map(s => l[s[0]]), l.flip]), t, $('fit').value, S.seed, S.p.boost, S.p.patchScale, S.p.patchSoft, S.p.stripeAngle]);
    if (key !== sheetKey) {
      for (const b of $('sheet').children) {
        await inTurn(async () => {
          if (stale()) return;
          const c = await still(160, t, { mode: b.dataset.mode, effect: 'none', p: { ...defaults(), boost: S.p.boost, patchScale: S.p.patchScale, patchSoft: S.p.patchSoft, stripeAngle: S.p.stripeAngle } });
          b.firstChild.width = c.width; b.firstChild.height = c.height; b.firstChild.getContext('2d').drawImage(c, 0, 0);
        });
      }
      if (!stale()) sheetKey = key;
    }
  } catch (x) { if (mine === run) $('error').textContent = x.message; }
  finally { if (mine === run) stage.querySelector('.busy')?.remove(); }
}

/* ---------- screen ---------- */
const show_ = v => Math.abs(v) >= 10 || Number.isInteger(v) ? String(Math.round(v * 10) / 10) : v.toFixed(2);
function slider([id, label, min, max, step, def], value, onInput) {
  const out = el('output', { textContent: show_(value) });
  const input = el('input', { type: 'range', min, max, step, id: 'p_' + id, ariaLabel: label });
  input.value = value;
  const box = el('div', { className: 'slider' }, el('label', { htmlFor: input.id }, el('span', { textContent: label }), out), input);
  box.classList.toggle('changed', value !== def);
  input.oninput = () => { const v = +input.value; out.textContent = show_(v); box.classList.toggle('changed', v !== def); onInput(v); };
  input.onchange = () => { drawSettings(); refresh(); };
  return box;
}

const boxes = {};
function buildSliders() {
  const host = $('sliders');
  host.replaceChildren(...GROUPS.map(([title, list], i) => {
    const body = el('div');
    for (const spec of list) {
      const box = slider(spec, S.p[spec[0]], v => { S.p[spec[0]] = v; });
      box.querySelector('input').addEventListener('pointerdown', () => remember(), { passive: true });
      boxes[spec[0]] = box;
      body.append(box);
    }
    const reset = el('button', { textContent: 'Reset these', onclick: () => { remember(); for (const s of list) S.p[s[0]] = s[5]; syncSliders(); drawSettings(); refresh(); } });
    const d = el('details', { open: i < 3 }, el('summary', { textContent: title }), body, el('p', {}, reset));
    d.dataset.group = title;
    return d;
  }));
}
function syncSliders() {
  for (const [id, , , , , def] of GROUPS.flatMap(g => g[1])) {
    const box = boxes[id];
    box.querySelector('input').value = S.p[id];
    box.querySelector('output').textContent = show_(S.p[id]);
    box.classList.toggle('changed', S.p[id] !== def);
  }
}

function drawLayers() {
  const openDetails = new Set([...document.querySelectorAll('#list details[open]')].map(d => d.dataset.name));
  $('list').replaceChildren(...layers.map((l, i) => {
    const thumb = el('canvas', { width: 112, height: 112 });
    const s = Math.max(112 / l.w, 112 / l.h); thumb.getContext('2d').drawImage(l.media, (112 - l.w * s) / 2, (112 - l.h * s) / 2, l.w * s, l.h * s);
    const move = to => { layers.splice(i, 1); layers.splice(to, 0, l); changed(); };
    const upb = el('button', { textContent: 'Move up', disabled: i === 0 || rendering, onclick: () => move(i - 1) });
    const base = el('button', { textContent: 'Make base', disabled: i === 0 || rendering, onclick: () => move(0) });
    const flip = el('button', { textContent: 'Flip', disabled: rendering, ariaPressed: String(l.flip), onclick: () => { l.flip = !l.flip; changed(); } });
    const gone = el('button', { textContent: 'Remove', disabled: rendering, onclick: () => { layers.splice(i, 1); URL.revokeObjectURL(l.url); engine?.forget(l); changed(); } });
    const more = el('details', { open: openDetails.has(l.name) }, el('summary', { textContent: 'Strength, position and timing' }),
      ...LAYER_SLIDERS.filter(spec => l.video || !['speed', 'delay'].includes(spec[0])).map(spec => slider([spec[0] + '_' + i, ...spec.slice(1)], l[spec[0]], v => { l[spec[0]] = v; })));
    more.dataset.name = l.name;
    return el('li', { className: 'layer' }, thumb, el('div', { className: 'name', textContent: l.name }),
      el('div', { className: 'meta', textContent: (i === 0 ? 'A, the base' : 'Part of B') + ', ' + (l.video ? 'video ' + l.seconds.toFixed(1) + 's' : 'photo') }),
      el('div', { className: 'row' }, upb, base, flip, gone), more);
  }));
}

function chips(host, items, current, pick) {
  $(host).replaceChildren(...items.map(([value, label, off]) => el('button', { textContent: label, ariaPressed: String(value === current), disabled: !!off, onclick: () => { remember(); pick(value); drawSettings(); refresh(); } })));
}
function drawSettings() {
  const video = hasVideo(), aVideo = !!layers[0]?.video;
  $('videofields').hidden = !video; $('scrub').hidden = !video; $('formatfield').hidden = video; $('sizefield').hidden = video;
  chips('effects', EFFECTS.map(e => [e[0], e[1], layers.length && (e[0] === 'time' || e[0] === 'smear') && !aVideo]), S.effect, v => S.effect = v);
  chips('drivers', DRIVERS.map(d => [d[1], d[0], d[2] && !video]), S.driver, v => S.driver = v);
  $('effectabout').textContent = EFFECTS.find(e => e[0] === S.effect)[2];
  $('driverbox').hidden = S.effect === 'none';
  $('frombox').hidden = !drv(0, 1, 2, 3, 13)();
  $('fromb').checked = S.from === 'b';
  $('about').textContent = styled() ? STYLES.find(s => s[0] === S.mode)[2] : 'With one overlay, the effect below uses it directly. Add a third layer to blend the overlays with a style.';
  for (const [title, list] of GROUPS) {
    let any = false;
    for (const spec of list) { const shown = !spec[6] || spec[6](); boxes[spec[0]].hidden = !shown; any = any || shown; }
    document.querySelector(`details[data-group="${title}"]`).hidden = !any;
  }
  $('render').textContent = video ? 'Make video' : 'Make photo';
  $('render').disabled = layers.length < 2 || rendering || !engine;
  $('surprise').disabled = rendering;
  if (video) { $('time').max = Math.max(0, length() - 0.1).toFixed(1); $('timeout').textContent = (+$('time').value).toFixed(1) + 's'; }
  for (const b of $('sheet').children) b.setAttribute('aria-pressed', b.dataset.mode === S.mode);
}
function changed() {
  if (layers.length && !layers[0].video && (S.effect === 'time' || S.effect === 'smear')) S.effect = 'pixels';
  if (layers.length && !hasVideo() && (S.driver === 3 || S.driver === 4)) S.driver = 0;
  sheetKey = ''; drawLayers(); drawSettings(); refresh();
}

/* ---------- surprise me, undo, reset ---------- */
const history_ = [];
function remember() {
  const now = JSON.stringify(S);
  if (history_[history_.length - 1] !== now) { history_.push(now); if (history_.length > 40) history_.shift(); }
  $('undo').disabled = false;
}
const rnd = (a, b) => a + Math.random() * (b - a);
const pick = list => list[Math.floor(Math.random() * list.length)];
const chance = p => Math.random() < p;
function surprise() {
  remember();
  const p = defaults(), video = hasVideo(), aVideo = !!layers[0]?.video;
  S.seed = 1 + Math.floor(Math.random() * 9999);
  S.mode = pick(STYLES)[0];
  S.effect = pick(EFFECTS.filter(e => e[0] !== 'none' && (aVideo || !['time', 'smear'].includes(e[0]))).map(e => e[0]).concat(chance(0.15) ? ['none'] : []));
  S.driver = pick(DRIVERS.filter(d => video || !d[2]))[1];
  S.from = chance(0.3) ? 'b' : 'a';
  Object.assign(p, {
    boost: rnd(0.8, 1.4), patchScale: rnd(0.7, 3), patchSoft: rnd(0.1, 0.7), stripeAngle: pick([0, 45, 90, 135]), motion: rnd(0.15, 0.9),
    amount: rnd(0.75, 1.1), threshold: rnd(0.35, 0.65), softness: rnd(0.05, 0.4), invert_mask: chance(0.25) ? 1 : 0, scale: rnd(0.5, 2.2), speed: rnd(0.4, 2), angle: rnd(0, 360), warp: chance(0.4) ? rnd(0.1, 0.8) : 0, hue: rnd(0, 360),
    lifeCell: Math.round(rnd(3, 12)), lifeSpeed: Math.round(rnd(1, 3)), other: chance(0.4) ? rnd(0.15, 0.6) : 0, timeDepth: rnd(0.5, 2.5), rainbow: chance(0.35) ? rnd(0.3, 1) : 0,
    pushAngle: rnd(0, 360), pushSwirl: rnd(0, 1.5), split: Math.round(rnd(2, 5)), hueTurn: chance(0.4) ? rnd(-120, 120) : 0,
    tiles: Math.round(rnd(20, 70)), variety: rnd(0, 0.6), tint: rnd(0.2, 0.9), gap: chance(0.5) ? rnd(0.05, 0.4) : 0, smear: rnd(0.8, 2.5), refresh: rnd(0.01, 0.1), block: pick([1, 8, 16, 32]),
    soundPush: video && chance(0.3) ? rnd(0.2, 0.7) : 0,
  });
  /* a couple of finishing touches, not all of them at once */
  const touches = [
    () => { p.kaleido = pick([3, 4, 5, 6, 8]); p.kaleidoTurn = rnd(0, 360); }, () => p.mirrorX = 1, () => p.swirl = rnd(-1, 1), () => { p.ripple = rnd(0.15, 0.6); p.rippleSize = rnd(0.5, 2.5); },
    () => p.pixelate = Math.round(rnd(4, 14)), () => p.hueShift = rnd(-180, 180), () => p.saturation = rnd(1.3, 2), () => p.chroma = rnd(0.2, 0.7), () => p.glow = rnd(0.15, 0.6),
    () => p.solarise = rnd(0.4, 1), () => p.posterize = Math.round(rnd(3, 6)), () => { p.scanlines = rnd(0.3, 0.7); p.grain = rnd(0.1, 0.4); }, () => p.vignette = rnd(0.3, 0.8),
    () => { p.trail = rnd(0.6, 0.9); p.trailKind = pick([0, 1, 3]); p.trailZoom = rnd(0.98, 1.04); p.trailTurn = chance(0.5) ? rnd(-2, 2) : 0; }];
  for (let i = chance(0.5) ? 1 : 2; i > 0; i--) touches.splice(Math.floor(Math.random() * touches.length), 1)[0]();
  /* round to each slider's steps so what is shown is what is used */
  for (const [id, , min, max, step] of GROUPS.flatMap(g => g[1])) p[id] = +Math.min(max, Math.max(min, Math.round(p[id] / step) * step)).toFixed(3);
  S.p = p;
  syncSliders(); drawSettings(); describe(); refresh();
}
function describe() {
  const parts = [EFFECTS.find(e => e[0] === S.effect)[1]];
  if (S.effect !== 'none') parts.push('decided by ' + DRIVERS.find(d => d[1] === S.driver)[0].toLowerCase());
  if (styled()) parts.push(STYLES.find(s => s[0] === S.mode)[1] + ' blend');
  $('recipe').textContent = parts.join(', ');
}
$('surprise').onclick = surprise;
$('undo').onclick = () => {
  const last = history_.pop(); if (!last) return;
  restore(JSON.parse(last)); $('undo').disabled = !history_.length;
  syncSliders(); drawSettings(); describe(); refresh();
};
$('resetall').onclick = () => {
  remember();
  Object.assign(S, { mode: 'Vivid', effect: 'none', driver: 0, from: 'a', seed: 1, p: defaults() });
  syncSliders(); drawSettings(); $('recipe').textContent = ''; refresh();
};

/* ---------- making the result ---------- */
async function firstSupported(Encoder, choices) {
  if (!Encoder) return null;
  for (const c of choices) { try { if ((await Encoder.isConfigSupported(c.config)).supported) return c; } catch (e) {} }
  return null;
}
async function makeVideo(progress) {
  const [w, h] = sizeFor(+$('vsize').value, true), fps = +$('fps').value, seconds = length(), total = Math.max(1, Math.round(seconds * fps));
  if (typeof Mp4Muxer === 'undefined') throw new Error('The video library did not load. Check your connection and reload.');
  const bitrate = Math.round(Math.max(1.5e6, w * h * fps * 0.18));
  const video = await firstSupported(window.VideoEncoder, [['avc', 'avc1.640028'], ['avc', 'avc1.4d0028'], ['avc', 'avc1.42001f'], ['vp9', 'vp09.00.31.08']]
    .map(([kind, codec]) => ({ kind, config: { codec, width: w, height: h, bitrate, framerate: fps } })));
  if (!video) throw new Error('This phone or browser cannot write video. Update it, or open this page in Safari or Chrome.');

  let sound = null, audio = null, note = '';
  const speaker = layers.find(l => l.video);
  const keep = $('audio').checked;
  if (keep || needsSound()) sound = await soundOf(speaker);
  if (keep) {
    if (sound) {
      const channels = Math.min(2, sound.buffer.numberOfChannels), rate = sound.buffer.sampleRate;
      audio = await firstSupported(window.AudioEncoder, [['aac', 'mp4a.40.2'], ['opus', 'opus']]
        .map(([kind, codec]) => ({ kind, config: { codec, sampleRate: rate, numberOfChannels: channels, bitrate: 128000 } })));
    }
    if (!audio) note = 'The video has no sound: this phone could not copy it.';
  }
  const target = new Mp4Muxer.ArrayBufferTarget();
  const muxer = new Mp4Muxer.Muxer({ target, fastStart: 'in-memory', firstTimestampBehavior: 'offset',
    video: { codec: video.kind, width: w, height: h, frameRate: fps },
    ...(audio && { audio: { codec: audio.kind, sampleRate: audio.config.sampleRate, numberOfChannels: audio.config.numberOfChannels } }) });
  let failed = null;
  const enc = new VideoEncoder({ output: (c, m) => muxer.addVideoChunk(c, m), error: e => failed = e });
  enc.configure(video.config);
  const job = jobFor(w, h, historyFor(w, h, fps)), st = engine.newState();
  try {
    for (let f = 0; f < total; f++) {
      if (cancelled) return null;
      if (failed) throw failed;
      await frame(job, st, f / fps, sound);
      const image = new VideoFrame(engine.canvas, { timestamp: Math.round(f * 1e6 / fps), duration: Math.round(1e6 / fps) });
      enc.encode(image, { keyFrame: f % (fps * 2) === 0 }); image.close();
      while (enc.encodeQueueSize > 8 && !failed) await new Promise(r => setTimeout(r, 10));
      if (f % 3 === 0) $('stage').replaceChildren(engine.canvas);
      progress(f + 1, total);
    }
    await enc.flush();
    if (failed) throw failed;
  } finally { if (enc.state !== 'closed') enc.close(); engine.release(st); }

  if (audio) {
    const rate = audio.config.sampleRate, channels = audio.config.numberOfChannels, samples = Math.floor(seconds * rate);
    const aenc = new AudioEncoder({ output: (c, m) => muxer.addAudioChunk(c, m), error: e => failed = e });
    aenc.configure(audio.config);
    const offset = Math.floor(speaker.delay * rate);
    for (let at = 0; at < samples; at += 4096) {
      const n = Math.min(4096, samples - at), planes = new Float32Array(n * channels);   // silence past the end of the sound
      for (let c = 0; c < channels; c++) planes.set(sound.buffer.getChannelData(c).subarray(at + offset, at + offset + n), c * n);
      const chunk = new AudioData({ format: 'f32-planar', sampleRate: rate, numberOfFrames: n, numberOfChannels: channels, timestamp: Math.round(at * 1e6 / rate), data: planes });
      aenc.encode(chunk); chunk.close();
    }
    await aenc.flush(); aenc.close();
    if (failed) throw failed;
  }
  muxer.finalize();
  return { blob: new Blob([target.buffer], { type: 'video/mp4' }), ext: 'mp4', note };
}
async function makePhoto() {
  const c = await still(+$('size').value, 2);
  if (cancelled || !c) return null;
  const png = $('format').value === 'png';
  const blob = await new Promise(r => c.toBlob(r, png ? 'image/png' : 'image/jpeg', 0.95));
  if (!blob) throw new Error('The phone ran out of memory. Pick a smaller size.');
  return { blob, ext: png ? 'png' : 'jpg', note: '' };
}
function stamp() { const d = new Date(), p = n => String(n).padStart(2, '0'); return '' + d.getFullYear() + p(d.getMonth() + 1) + p(d.getDate()) + '-' + p(d.getHours()) + p(d.getMinutes()) + p(d.getSeconds()); }

$('render').onclick = async () => {
  rendering = true; cancelled = false; run++; $('error').textContent = '';
  $('render').hidden = true; $('job').hidden = false; $('bar').removeAttribute('value'); $('jobtext').textContent = 'Getting ready';
  drawLayers(); drawSettings(); $('stage').querySelector('.busy')?.remove();
  const video = hasVideo(), started = Date.now();
  try {
    const made = await inTurn(() => video ? makeVideo((done, total) => {
      $('bar').value = done / total;
      const left = Math.round((Date.now() - started) / done * (total - done) / 1000);
      $('jobtext').textContent = 'Frame ' + done + ' of ' + total + (done > 5 ? ', about ' + (left > 90 ? Math.round(left / 60) + ' min' : left + ' s') + ' left' : '');
    }) : makePhoto());
    if (made) show(made);
  } catch (x) { $('error').textContent = x.message || 'Something went wrong. Try a smaller size.'; }
  finally {
    rendering = false; $('render').hidden = false; $('job').hidden = true;
    drawLayers(); drawSettings(); refresh();
  }
};
$('cancel').onclick = () => { cancelled = true; $('jobtext').textContent = 'Cancelling'; };

/* ---------- showing and saving ---------- */
const downloads = window.claude?.use ? window.claude.use('downloads') : Promise.resolve(null);
function show(made) {
  if (result) URL.revokeObjectURL(result.url);
  result = { ...made, url: URL.createObjectURL(made.blob), name: 'merge-' + stamp() + '.' + made.ext };
  const node = made.ext === 'mp4' ? el('video', { src: result.url, controls: true, playsInline: true, loop: true }) : el('img', { src: result.url, alt: 'The merged picture' });
  $('resultbox').replaceChildren(node); $('result').hidden = false;
  $('savehint').textContent = made.note;
  $('result').scrollIntoView({ behavior: 'smooth' });
}
$('save').onclick = async () => {
  const d = await downloads;
  if (!d) { $('savehint').textContent = result.ext === 'mp4' ? 'Saving is not available in this view. Open the page in the Claude app or claude.ai.' : 'Long-press the picture above to save it.'; return; }
  $('save').disabled = true;
  try { await d.save({ filename: result.name, data: result.blob }); $('savehint').textContent = 'Saved.'; }
  catch (e) { $('savehint').textContent = e.code === 'declined' ? 'Not saved.' : e.code === 'too_large' ? 'That file is too large to save here. Make a smaller one.' : 'Could not save here. Try opening the page in Safari or Chrome.'; }
  $('save').disabled = false;
};

/* ---------- start ---------- */
async function add(files) {
  const list = [...files]; $('file').value = ''; $('error').textContent = '';
  for (const [i, f] of list.entries()) {
    if (layers.length >= 8) { $('error').textContent = 'Eight layers is the most it takes.'; break; }
    $('adding').textContent = 'Adding ' + (i + 1) + ' of ' + list.length;
    try { layers.push(await inTurn(() => open(f))); changed(); } catch (x) { $('error').textContent = x.message; }
  }
  $('adding').textContent = '';
}
function start(data) {
  restore(data);
  for (const [id, title] of STYLES) {
    const b = el('button', { className: 'style' }, el('canvas', { width: 160, height: 120 }), el('span', { textContent: title }));
    b.dataset.mode = id;
    b.onclick = () => { remember(); S.mode = id; drawSettings(); refresh(); };
    $('sheet').append(b);
  }
  buildSliders();
  drawSettings();
  $('error').textContent = engineError;
}
$('drop').onclick = () => $('file').click();
$('file').onchange = () => add($('file').files);
document.addEventListener('dragover', e => e.preventDefault());
document.addEventListener('drop', e => { e.preventDefault(); add(e.dataTransfer.files); });
$('fit').onchange = refresh;
$('fromb').onchange = () => { remember(); S.from = $('fromb').checked ? 'b' : 'a'; refresh(); };
$('seconds').onchange = () => { drawSettings(); refresh(); };
$('time').oninput = () => $('timeout').textContent = (+$('time').value).toFixed(1) + 's';
$('time').onchange = refresh;
if (hot?.ready) hot.ready(start); else start(hot?.data);
