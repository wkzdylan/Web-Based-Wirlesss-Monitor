(() => {
  const statusEl = document.getElementById('status');
  const hintEl = document.getElementById('hint');
  const mjpegEl = document.getElementById('mjpeg');
  const canvasEl = document.getElementById('canvas');
  const touchEl = document.getElementById('touch');
  const topbarEl = document.getElementById('topbar');
  const revealEl = document.getElementById('reveal');
  const fsBtn = document.getElementById('fsBtn');

  const params = parseQuery(location.search);
  const mode = params.mode || 'mjpeg';

  hintEl.textContent = mode === 'mjpeg'
    ? 'Mode: MJPEG (Android 4.4 compatible). Add ?mode=ws for WebSocket frames.'
    : 'Mode: WebSocket frames.';

  let inputWs = null;
  let connected = false;

  function setStatus(t) {
    statusEl.textContent = t;
  }

  function setVh() {
    const vh = window.innerHeight * 0.01;
    document.documentElement.style.setProperty('--vh', vh + 'px');
  }

  function hideTopbar() {
    if (!topbarEl) return;
    topbarEl.classList.add('hidden');
  }

  function showTopbar() {
    if (!topbarEl) return;
    topbarEl.classList.remove('hidden');
  }

  function requestFullscreen() {
    const el = document.documentElement;
    const fn =
      el.requestFullscreen ||
      el.webkitRequestFullscreen ||
      el.mozRequestFullScreen ||
      el.msRequestFullscreen;
    if (fn) fn.call(el);
    setTimeout(() => window.scrollTo(0, 1), 50);
  }

  function isFullscreen() {
    return !!(document.fullscreenElement ||
      document.webkitFullscreenElement ||
      document.mozFullScreenElement ||
      document.msFullscreenElement);
  }

  function connectInput() {
    const wsUrl = wsBase() + '/ws/input';
    inputWs = new WebSocket(wsUrl);
    inputWs.onopen = () => {};
    inputWs.onclose = () => {};
    inputWs.onerror = () => {};
  }

  function sendInput(type, xNorm, yNorm, button) {
    if (!inputWs || inputWs.readyState !== WebSocket.OPEN) return;
    const msg = {
      type,
      x: clamp01(xNorm),
      y: clamp01(yNorm),
      button: button || 0,
      clientTimestampMs: Date.now()
    };
    inputWs.send(JSON.stringify(msg));
  }

  function bindTouch() {
    let active = false;

    touchEl.addEventListener('touchstart', (e) => {
      if (!e.touches || e.touches.length === 0) return;
      active = true;
      const p = e.touches[0];
      const n = normPoint(p.clientX, p.clientY);
      sendInput('down', n.x, n.y, 0);
      e.preventDefault();
    }, { passive: false });

    touchEl.addEventListener('touchmove', (e) => {
      if (!active) return;
      if (!e.touches || e.touches.length === 0) return;
      const p = e.touches[0];
      const n = normPoint(p.clientX, p.clientY);
      sendInput('move', n.x, n.y, 0);
      e.preventDefault();
    }, { passive: false });

    touchEl.addEventListener('touchend', (e) => {
      if (!active) return;
      active = false;
      const n = normPoint(lastTouchX, lastTouchY);
      sendInput('up', n.x, n.y, 0);
      e.preventDefault();
    }, { passive: false });

    let lastTouchX = 0;
    let lastTouchY = 0;
    touchEl.addEventListener('touchstart', (e) => {
      if (!e.touches || e.touches.length === 0) return;
      lastTouchX = e.touches[0].clientX;
      lastTouchY = e.touches[0].clientY;
    });
    touchEl.addEventListener('touchmove', (e) => {
      if (!e.touches || e.touches.length === 0) return;
      lastTouchX = e.touches[0].clientX;
      lastTouchY = e.touches[0].clientY;
    });
  }

  function startMjpeg() {
    canvasEl.style.display = 'none';
    mjpegEl.style.display = 'block';
    mjpegEl.src = '/mjpeg?ts=' + Date.now();
    setStatus('Streaming (MJPEG)');

    mjpegEl.onload = () => {
      if (connected) return;
      connected = true;
      setStatus('Connected (tap Fullscreen)');
      setTimeout(hideTopbar, 800);
    };
  }

  function startWsFrames() {
    mjpegEl.style.display = 'none';
    canvasEl.style.display = 'block';

    const ctx = canvasEl.getContext('2d');
    const wsUrl = wsBase() + '/ws/frames';
    const ws = new WebSocket(wsUrl);
    ws.binaryType = 'arraybuffer';

    let lastUrl = null;
    let lastImg = new Image();
    lastImg.onload = () => {
      canvasEl.width = lastImg.width;
      canvasEl.height = lastImg.height;
      ctx.drawImage(lastImg, 0, 0);
      if (lastUrl) URL.revokeObjectURL(lastUrl);
      lastUrl = null;
    };

    ws.onopen = () => setStatus('Connected (WS)');
    ws.onclose = () => setStatus('Disconnected');
    ws.onerror = () => setStatus('Error');

    ws.onmessage = (ev) => {
      if (typeof ev.data === 'string') return;
      const buf = ev.data;
      if (!buf || buf.byteLength < 16) return;
      if (!connected) {
        connected = true;
        setStatus('Connected (tap Fullscreen)');
        setTimeout(hideTopbar, 800);
      }
      const jpegBytes = new Uint8Array(buf, 16);
      const blob = new Blob([jpegBytes], { type: 'image/jpeg' });
      const url = URL.createObjectURL(blob);
      lastUrl = url;
      lastImg.src = url;
    };
  }

  function wsBase() {
    const proto = location.protocol === 'https:' ? 'wss:' : 'ws:';
    return proto + '//' + location.host;
  }

  function normPoint(clientX, clientY) {
    const r = touchEl.getBoundingClientRect();
    const x = (clientX - r.left) / Math.max(1, r.width);
    const y = (clientY - r.top) / Math.max(1, r.height);
    return { x: clamp01(x), y: clamp01(y) };
  }

  function clamp01(v) {
    if (v < 0) return 0;
    if (v > 1) return 1;
    return v;
  }

  function parseQuery(qs) {
    const out = {};
    if (!qs) return out;
    const s = qs[0] === '?' ? qs.slice(1) : qs;
    if (!s) return out;
    s.split('&').forEach((kv) => {
      const p = kv.split('=');
      out[decodeURIComponent(p[0])] = decodeURIComponent(p[1] || '');
    });
    return out;
  }

  connectInput();
  bindTouch();
  setVh();
  window.addEventListener('resize', setVh);
  window.addEventListener('orientationchange', () => setTimeout(setVh, 250));

  if (fsBtn) {
    fsBtn.addEventListener('click', () => {
      requestFullscreen();
      if (connected) setTimeout(hideTopbar, 600);
    });
  }

  if (touchEl) {
    touchEl.addEventListener('click', () => {
      if (!connected) return;
      if (!isFullscreen()) requestFullscreen();
      setTimeout(hideTopbar, 600);
    });
  }

  const fsEvents = ['fullscreenchange', 'webkitfullscreenchange', 'mozfullscreenchange', 'MSFullscreenChange'];
  fsEvents.forEach((ev) => {
    document.addEventListener(ev, () => {
      if (!fsBtn) return;
      fsBtn.textContent = isFullscreen() ? 'Exit FS' : 'Fullscreen';
    });
  });

  if (revealEl) {
    revealEl.addEventListener('click', () => {
      showTopbar();
      setTimeout(() => {
        if (connected) hideTopbar();
      }, 2500);
    });
  }

  if (mode === 'ws') startWsFrames();
  else startMjpeg();

  fetch('/api/info').then(r => r.json()).then(info => {
    if (info && info.ipv4 && info.ipv4.length) {
      setStatus('Open: http://' + info.ipv4[0] + ':' + info.port + '/');
    }
  }).catch(() => {});
})();
