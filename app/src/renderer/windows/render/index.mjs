import { VirtualClock } from '../../render/virtual-clock.mjs';
import { installFrozenShim } from '../../render/frozen-shim.mjs';
import { keyCandidates } from '../../render/timing.mjs';
import {
  createRenderKeyRouter,
  slotCanonical,
} from '../../render/key-router.mjs';

const nativeInvoke = window.__TAURI_INTERNALS__.invoke.bind(
  window.__TAURI_INTERNALS__,
);
const nativeTimeout = window.setTimeout.bind(window);
// The real clock, for the stage timings; the render clock replaces performance.now.
const realNow = performance.now.bind(performance);
const realSleep = (ms) => new Promise((resolve) => nativeTimeout(resolve, ms));
const acknowledge = (result, error = null) =>
  nativeInvoke('dmnote_render_ack', { result, error });
// This callback is private to the backend and is never a plugin clock source.
const paint = async () => {
  // Hidden native windows can suspend real rAF. Finish GPU work and yield a
  // task; WK snapshot/WebView2 capture provides the compositor completion ACK.
  for (const canvas of document.querySelectorAll('canvas')) {
    const gl = canvas.getContext('webgl2') || canvas.getContext('webgl');
    if (gl) gl.finish();
  }
  await realSleep(0);
};

// Fonts and images are local by the time the page waits for them; the deadline only
// keeps one that never settles from costing the render its key viewers.
const SETTLE_MS = 4000;
const settles = (promise, ms) =>
  Promise.race([promise.then(() => true), realSleep(ms).then(() => false)]);

const hasRemoteFonts = (text) =>
  typeof text === 'string' &&
  /@(?:font-face|import)\b/i.test(text) &&
  /https?:/i.test(text);

// A web font whose server never answers kept the page from ever being ready. The
// backend fetches every remote font within a deadline and returns its stylesheets with
// data URLs; one that did not arrive draws with the fallback font for the whole video.
async function freezeRemoteFonts(snapshot, builtinFonts, warnings) {
  const sheets = new Set();
  const visit = (value) => {
    if (hasRemoteFonts(value)) sheets.add(value);
    else if (value && typeof value === 'object')
      Object.values(value).forEach(visit);
  };
  visit(snapshot);
  builtinFonts.forEach((font) => visit(font.cssContent));
  if (!sheets.size) return builtinFonts;
  const list = [...sheets];
  let frozen;
  try {
    const { css, failed } = await nativeInvoke('dmnote_render_freeze_fonts', {
      css: list,
    });
    if (failed.length)
      warnings.push(
        `fonts drawn with the fallback font, not fetched: ${failed.join(', ')}`,
      );
    frozen = new Map(list.map((text, index) => [text, css[index]]));
  } catch (error) {
    warnings.push(`remote fonts were not fetched: ${error}`);
    return builtinFonts;
  }
  const replace = (holder) => {
    for (const [key, value] of Object.entries(holder)) {
      if (typeof value === 'string' && frozen.has(value))
        holder[key] = frozen.get(value);
      else if (value && typeof value === 'object') replace(value);
    }
  };
  replace(snapshot);
  return builtinFonts.map((font) =>
    frozen.has(font.cssContent)
      ? { ...font, cssContent: frozen.get(font.cssContent) }
      : font,
  );
}

async function start() {
  const config = window.__dmnRenderConfig;
  const warnings = [];
  // Before the shim: it copies the snapshot.
  const { BUILTIN_FONTS } = await import('@src/types/settings/fonts');
  const builtinFonts = await freezeRemoteFonts(
    config.snapshot,
    BUILTIN_FONTS,
    warnings,
  );
  const clock = new VirtualClock();
  clock.nowMs = Number(config.initialOutputTimeUs) / 1000;
  clock.install();
  let seed = 0x4d4e5231;
  Math.random = () => {
    seed = (Math.imul(1664525, seed) + 1013904223) | 0;
    return (seed >>> 0) / 4294967296;
  };
  for (const [key, value] of Object.entries(config.localStorage || {}))
    if (value != null) localStorage.setItem(key, value);
  const shim = installFrozenShim(
    config.snapshot,
    config.viewerKind,
    config.assetUrls,
    config.pluginStorage,
    config.pluginElements,
    config.counterBaseline,
  );
  const [
    { createRoot },
    { flushSync },
    React,
    { I18nProvider },
    { default: App },
    { useKeyStore },
    { usePluginDisplayElementStore },
    { ghostKeyLabels },
    { useFontStore },
  ] = await Promise.all([
    import('react-dom/client'),
    import('react-dom'),
    import('react'),
    import('@contexts/I18nContext'),
    import('@windows/overlay/App'),
    import('@stores/data/useKeyStore'),
    import('@stores/plugin/usePluginDisplayElementStore'),
    import('@src/renderer/editor/model/ghostKeys'),
    import('@stores/useFontStore'),
    import('@components/overlay/WebGLTracksOGL'),
    import('@api/dmnoteApi'),
    import('@styles/viewer-compat-v1.css'),
  ]);
  useFontStore.setState({ builtinFonts });
  const container = document.getElementById('root');
  container.dataset.dmnViewerSurface = '';
  const root = createRoot(container);
  flushSync(() =>
    root.render(
      React.createElement(I18nProvider, null, React.createElement(App)),
    ),
  );
  const animations = new WeakMap();
  const sampleStyles = () => {
    flushSync(() => {});
    for (const animation of document.getAnimations()) {
      if (!animations.has(animation)) {
        animations.set(animation, clock.nowMs);
        animation.pause();
      }
      animation.currentTime = clock.nowMs - animations.get(animation);
    }
  };
  clock.afterTask = sampleStyles;
  const deadline = 1000;
  for (
    let attempt = 0;
    attempt < deadline &&
    (!useKeyStore.getState().isBootstrapped || !shim.ready());
    attempt++
  )
    await realSleep(10);
  if (!useKeyStore.getState().isBootstrapped || !shim.ready())
    throw new Error('The render overlay did not initialize.');
  flushSync(() =>
    usePluginDisplayElementStore
      .getState()
      .setElements(config.pluginElements || [], { skipSync: true }),
  );
  // Plugin restoration includes a 100ms timer; finish it before the first input.
  clock.advanceTo(clock.nowMs + 100);
  clock.sampleFrame();
  sampleStyles();
  // WKWebView can resolve fonts.ready for the previous layout in a hidden window.
  // Start the frozen local faces explicitly before allowing the first capture.
  const loadFonts = async () => {
    const local = useFontStore
      .getState()
      .getAllFonts()
      .filter((font) => font.enabled && font.type === 'local' && font.localPath);
    await Promise.allSettled(
      local.map((font) => document.fonts.load(`16px "${CSS.escape(font.name)}"`)),
    );
    await document.fonts.ready;
  };
  if (!(await settles(loadFonts(), SETTLE_MS)))
    warnings.push(
      `fonts still loading after ${SETTLE_MS} ms: ${[...document.fonts]
        .filter((font) => font.status === 'loading')
        .map((font) => font.family)
        .join(', ')}`,
    );
  if (
    !(await settles(
      Promise.all([...document.images].map((image) => image.decode())),
      SETTLE_MS,
    ))
  )
    warnings.push(
      `images still loading after ${SETTLE_MS} ms: ${[...document.images]
        .filter((image) => !image.complete)
        .map((image) => String(image.currentSrc || image.src).slice(0, 80))
        .join(', ')}`,
    );
  // Never give the private render surface keyboard focus or DOM input events.
  for (const event of [
    'keydown',
    'keyup',
    'mousedown',
    'mouseup',
    'pointerdown',
    'pointerup',
  ])
    window.addEventListener(
      event,
      (e) => {
        e.preventDefault();
        e.stopImmediatePropagation();
      },
      true,
    );
  let nextFrame = 0;
  const initialKeys = useKeyStore.getState();
  const initialMode = initialKeys.selectedKeyType;
  const rawSlots = config.snapshot.keys[initialMode] || [];
  const router = createRenderKeyRouter(
    rawSlots.concat(
      ghostKeyLabels(
        rawSlots.map(slotCanonical),
        initialKeys.positions[initialMode] || [],
      ),
    ),
  );
  const active = router.active;
  window.__dmnRenderFrame = async (request) => {
    const started = realNow();
    try {
      if (request.frameIndex !== nextFrame)
        throw new Error('Render frame is out of sequence.');
      const keyState = useKeyStore.getState();
      const selectedMode = keyState.selectedKeyType;
      for (const event of request.events) {
        clock.advanceTo(event.outputTimeUs / 1000);
        sampleStyles();
        let candidates;
        try {
          candidates = keyCandidates(event.key);
        } catch {
          // A key the viewer cannot show (a gamepad button, say) must not
          // end the whole render; the remaining keys still play.
          continue;
        }
        // Raw events reach plugins even if this preset has no visible mapped key.
        flushSync(() =>
          shim.emit('input:raw', {
            device: event.key.startsWith('Mouse') ? 'mouse' : 'keyboard',
            label: candidates[0],
            labels: candidates,
            state: event.down ? 'DOWN' : 'UP',
          }),
        );
        for (const change of router.process(
          event.key,
          candidates,
          event.down,
          clock.nowMs,
        )) {
          const { key, transition, press, holdDurationMs } = change;
          flushSync(() => {
            if (press && shim.counterEnabled) {
              const byKey = (shim.counters[selectedMode] ||= {});
              const count = (byKey[key] = (byKey[key] || 0) + 1);
              shim.emit('keys:counter', { mode: selectedMode, key, count });
            }
            if (transition !== null)
              shim.emit('keys:state', {
                mode: selectedMode,
                key,
                state: transition ? 'DOWN' : 'UP',
                eventAgeMs: 0,
                ...(holdDurationMs === undefined ? {} : { holdDurationMs }),
              });
          });
        }
        await Promise.resolve();
        sampleStyles();
      }
      clock.advanceTo(request.outputTimeUs / 1000);
      clock.sampleFrame();
      await Promise.resolve();
      sampleStyles();
      const drawn = realNow();
      await paint();
      nextFrame++;
      await acknowledge({
        frameIndex: request.frameIndex,
        outputTimeUs: request.outputTimeUs,
        replayTimeUs: request.replayTimeUs,
        activeKeys: [...active],
        timing: { scriptMs: drawn - started, paintMs: realNow() - drawn },
        ...(config.verify
          ? {
              counters: shim.counters,
              pluginStorage: shim.storage,
              pluginElements: usePluginDisplayElementStore.getState().elements,
            }
          : {}),
      });
    } catch (error) {
      await acknowledge({}, String(error));
    }
  };
  // The overlay publishes the viewport and padding it laid out, the same values
  // the in-game host crops by; the backend sizes this surface to match.
  const published = [
    'dmnViewerWidth',
    'dmnViewerHeight',
    'dmnViewerPadding',
  ].map((name) => Number(container.dataset[name]));
  const [width, height, padding] = published;
  const layout =
    published.every(Number.isFinite) && width > 0 && height > 0 && padding >= 0
      ? { width, height, padding }
      : null;
  await acknowledge({ ready: true, layout, warnings });
}
start().catch((error) => acknowledge({}, String(error)));
