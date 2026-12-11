/* Thawline website: lazy clips, the melt-the-ice toy, downloads for your system, and the game in a frame. */
(function () {
  "use strict";
  var reduceMotion = window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches;

  // ------------------------------------------------------------------ top bar
  var bar = document.querySelector(".topbar");
  function onScroll() { bar.classList.toggle("solid", window.scrollY > 40); }
  window.addEventListener("scroll", onScroll, { passive: true });
  onScroll();

  // ------------------------------------------------------------------ clips: load and play only while on screen
  var lazy = Array.prototype.slice.call(document.querySelectorAll("video[data-lazy]"));
  function load(v) {
    if (v.dataset.loaded) return;
    v.dataset.loaded = "1";
    Array.prototype.forEach.call(v.querySelectorAll("source[data-src]"), function (s) { s.src = s.dataset.src; });
    v.load();
  }
  if ("IntersectionObserver" in window) {
    var io = new IntersectionObserver(function (entries) {
      entries.forEach(function (e) {
        var v = e.target;
        if (e.isIntersecting) {
          load(v);
          if (!reduceMotion || v.classList.contains("hero-video")) { var p = v.play(); if (p && p.catch) p.catch(function () {}); }
        } else if (!v.paused) v.pause();
      });
    }, { rootMargin: "200px 0px", threshold: 0.15 });
    lazy.forEach(function (v) { io.observe(v); });
  } else lazy.forEach(function (v) { load(v); v.play(); });

  // the trailer lives in a release; hide the player until it is there
  var trailer = document.getElementById("trailer-video");
  if (trailer) {
    var tframe = trailer.closest(".frame");
    fetch("media/trailer.mp4", { method: "HEAD" }).then(function (r) {
      if (!r.ok) tframe.style.display = "none";
    }).catch(function () {});
    document.getElementById("trailer-play").addEventListener("click", function () {
      tframe.classList.add("playing");
      trailer.controls = true;
      var p = trailer.play();
      if (p && p.catch) p.catch(function () {});
    });
  }

  // ------------------------------------------------------------------ downloads and controls for this visitor
  var ua = navigator.userAgent || "";
  var touch = navigator.maxTouchPoints > 1;
  var os = /Android/i.test(ua) ? "android"
    : /iPhone|iPad|iPod/i.test(ua) || (/Macintosh/.test(ua) && touch) ? "ios"
    : /Windows/i.test(ua) ? "windows"
    : /Mac OS X|Macintosh/i.test(ua) ? "mac"
    : /Linux|X11|CrOS/i.test(ua) ? "linux" : "";
  var mine = os && document.querySelector('.dl[data-os="' + os + '"]');
  if (mine) {
    mine.classList.add("yours");
    var label = document.querySelector("[data-download-label]");
    var names = { windows: "Download for Windows", mac: "Download for Mac", linux: "Download for Linux", android: "Get it for Android" };
    if (label && names[os]) { label.textContent = names[os]; label.href = mine.getAttribute("href"); }
  }
  var dev = touch && (os === "ios" || os === "android") ? "touch" : "mouse";
  function markDevice(d) {
    Array.prototype.forEach.call(document.querySelectorAll(".ctl"), function (c) { c.classList.toggle("active", c.dataset.dev === d); });
  }
  markDevice(dev);
  window.addEventListener("gamepadconnected", function () { markDevice("pad"); });

  // ------------------------------------------------------------------ the game, in a frame, only when asked
  var start = document.getElementById("play-start");
  if (start) start.addEventListener("click", function () {
    var phone = os === "ios" || os === "android";
    if (phone || window.innerWidth < 760) { window.location.href = "play/"; return; }
    var frame = document.getElementById("play-frame");
    var f = document.createElement("iframe");
    f.src = "play/";
    f.title = "Thawline";
    f.allow = "fullscreen; gamepad; autoplay";
    f.setAttribute("allowfullscreen", "");
    frame.appendChild(f);
    frame.classList.add("live");
    f.addEventListener("load", function () { try { f.focus(); } catch (e) {} });
  });

  // ------------------------------------------------------------------ melt the ice
  var canvas = document.getElementById("melt");
  if (!canvas || !canvas.getContext) return;
  var ctx = canvas.getContext("2d");
  var N = 100;                      // cells across
  var R = N / 2 - 0.5;              // radius of the world, in cells
  var cells = new Int8Array(N * N); // hit points left; 0 = water, -1 = outside the world
  var total = 0, melted = 0;
  var embers = [], bits = [];
  var base = document.createElement("canvas"), ice = document.createElement("canvas");
  var bctx = base.getContext("2d"), ictx = ice.getContext("2d");
  var size = 0, cs = 0, dpr = 1;
  var mural = new Image();
  var colors = ["#ff8a3d", "#ffe25c", "#6e96ff", "#ff548c", "#6cff7a", "#ff3e30", "#7ff7ff"];
  var sprites = {};
  var pct = document.getElementById("melt-pct"), tip = document.getElementById("melt-tip");
  var visible = false, running = false, last = 0, idle = 0, autoT = 0, touched = false;

  function rng(a, b) { return a + Math.random() * (b - a); }
  function tierAt(x, y) {
    var d = Math.hypot(x + 0.5 - N / 2, y + 0.5 - N / 2) / R;
    return d < 0.3 ? 1 : d < 0.55 ? 2 : d < 0.75 ? 3 : d < 0.9 ? 4 : 5;
  }
  var tierFill = ["", "#38507a", "#2f4469", "#283a5a", "#22314d", "#1c2941"];

  function freeze() {
    total = 0; melted = 0; embers.length = 0; bits.length = 0;
    for (var y = 0; y < N; y++) for (var x = 0; x < N; x++) {
      var d = Math.hypot(x + 0.5 - N / 2, y + 0.5 - N / 2);
      var i = y * N + x;
      if (d > R) { cells[i] = -1; continue; }
      if (d < 5.5) { cells[i] = 0; continue; }          // the clear pocket you start in
      cells[i] = tierAt(x, y);
      total++;
    }
    drawIce();
    updatePct();
  }

  function cellColor(x, y) {
    // ice next to open water catches the light, like the frontier in the game
    var i = y * N + x;
    var lit = (x > 0 && cells[i - 1] === 0) || (x < N - 1 && cells[i + 1] === 0) || (y > 0 && cells[i - N] === 0) || (y < N - 1 && cells[i + N] === 0);
    if (lit) return "#e6f4ff";
    var h = ((x * 73856093) ^ (y * 19349663)) >>> 0;
    var t = cells[i];
    var c = tierFill[t];
    return (h % 7 === 0) ? shade(c, 10) : (h % 5 === 0 ? shade(c, -6) : c);
  }
  function shade(hex, amt) {
    var n = parseInt(hex.slice(1), 16);
    var r = Math.max(0, Math.min(255, (n >> 16) + amt)), g = Math.max(0, Math.min(255, ((n >> 8) & 255) + amt)), b = Math.max(0, Math.min(255, (n & 255) + amt));
    return "rgb(" + r + "," + g + "," + b + ")";
  }
  function paintCell(x, y) {
    var i = y * N + x, px = x * cs, py = y * cs;
    ictx.clearRect(px, py, cs, cs);
    if (cells[i] <= 0) return;
    // solid ice: a dark seam around each block, so nothing underneath shows through until it melts
    ictx.fillStyle = "#0b1120";
    ictx.fillRect(px, py, cs, cs);
    ictx.fillStyle = cellColor(x, y);
    var g = Math.max(1, Math.round(cs * 0.1));
    ictx.fillRect(px + g * 0.5, py + g * 0.5, cs - g, cs - g);
  }
  function drawIce() {
    ictx.clearRect(0, 0, ice.width, ice.height);
    for (var y = 0; y < N; y++) for (var x = 0; x < N; x++) if (cells[y * N + x] > 0) paintCell(x, y);
  }

  function drawBase() {
    bctx.clearRect(0, 0, base.width, base.height);
    var c = size / 2;
    var g = bctx.createRadialGradient(c, c, 0, c, c, c);
    g.addColorStop(0, "#0e3a4a");
    g.addColorStop(0.55, "#0a2335");
    g.addColorStop(1, "#071423");
    bctx.fillStyle = g;
    bctx.beginPath(); bctx.arc(c, c, R * cs, 0, Math.PI * 2); bctx.fill();
    if (mural.complete && mural.naturalWidth) {
      bctx.save();
      bctx.beginPath(); bctx.arc(c, c, R * cs, 0, Math.PI * 2); bctx.clip();
      bctx.shadowColor = "rgba(159, 227, 255, 0.75)";
      bctx.shadowBlur = 6 * dpr;
      // the mural fills the world's disc
      var m = (R * 2 + 1) * cs * 1.02;
      bctx.drawImage(mural, c - m / 2, c - m / 2, m, m);
      bctx.restore();
    }
    bctx.strokeStyle = "rgba(150, 205, 255, 0.35)";
    bctx.lineWidth = 2 * dpr;
    bctx.beginPath(); bctx.arc(c, c, R * cs + dpr, 0, Math.PI * 2); bctx.stroke();
  }

  function sprite(color) {
    if (sprites[color]) return sprites[color];
    var s = document.createElement("canvas"), r = 24;
    s.width = s.height = r * 2;
    var g = s.getContext("2d"), gr = g.createRadialGradient(r, r, 0, r, r, r);
    gr.addColorStop(0, "#fff");
    gr.addColorStop(0.18, color);
    gr.addColorStop(0.45, color + "66");
    gr.addColorStop(1, color + "00");
    g.fillStyle = gr; g.fillRect(0, 0, r * 2, r * 2);
    return (sprites[color] = s);
  }

  function resize() {
    var rect = canvas.getBoundingClientRect();
    dpr = Math.min(window.devicePixelRatio || 1, 2);
    size = Math.max(200, Math.round(rect.width * dpr));
    cs = size / N;
    canvas.width = base.width = ice.width = size;
    canvas.height = base.height = ice.height = size;
    drawBase();
    drawIce();
  }

  function updatePct() {
    var p = total ? Math.floor(100 * melted / total) : 0;
    pct.textContent = p + "% uncovered";
  }

  function hit(x, y) {
    var i = y * N + x;
    if (cells[i] <= 0) return false;
    if (--cells[i] === 0) {
      melted++;
      paintCell(x, y);
      if (x > 0) paintCell(x - 1, y);
      if (x < N - 1) paintCell(x + 1, y);
      if (y > 0) paintCell(x, y - 1);
      if (y < N - 1) paintCell(x, y + 1);
      for (var k = 0; k < 3; k++) bits.push({ x: x + 0.5, y: y + 0.5, vx: rng(-6, 6), vy: rng(-6, 6), life: rng(0.25, 0.5), t: 0 });
      if (melted % 25 === 0) updatePct();
    } else paintCell(x, y);
    return true;
  }

  function throwEmber(x, y, dx, dy) {
    if (embers.length > 90) embers.shift();
    var a = (dx || dy) ? Math.atan2(dy, dx) : rng(0, Math.PI * 2);
    a += rng(-0.25, 0.25);
    var sp = rng(26, 34);
    var gx = Math.floor(x), gy = Math.floor(y);
    if (gx >= 0 && gy >= 0 && gx < N && gy < N && cells[gy * N + gx] > 0) { while (cells[gy * N + gx] > 0) hit(gx, gy); }
    embers.push({ x: x, y: y, vx: Math.cos(a) * sp, vy: Math.sin(a) * sp, life: rng(5, 8), t: 0, c: colors[Math.floor(Math.random() * colors.length)], trail: [] });
  }

  function step(dt) {
    var c = N / 2;
    for (var e = embers.length - 1; e >= 0; e--) {
      var b = embers[e];
      b.t += dt;
      if (b.t > b.life) { embers.splice(e, 1); continue; }
      var n = Math.ceil(Math.max(Math.abs(b.vx), Math.abs(b.vy)) * dt / 0.45);
      var h = dt / n;
      for (var s = 0; s < n; s++) {
        var nx = b.x + b.vx * h, ny = b.y + b.vy * h;
        var cx = Math.floor(nx), cy = Math.floor(b.y);
        if (cx >= 0 && cx < N && cy >= 0 && cy < N && cells[cy * N + cx] > 0) { hit(cx, cy); b.vx = -b.vx; nx = b.x; }
        cx = Math.floor(nx); cy = Math.floor(ny);
        if (cx >= 0 && cx < N && cy >= 0 && cy < N && cells[cy * N + cx] > 0) { hit(cx, cy); b.vy = -b.vy; ny = b.y; }
        var dx = nx - c, dy = ny - c, d = Math.hypot(dx, dy);
        if (d > R - 0.4) {
          var ux = dx / d, uy = dy / d, dot = b.vx * ux + b.vy * uy;
          b.vx -= 2 * dot * ux; b.vy -= 2 * dot * uy;
          nx = c + ux * (R - 0.5); ny = c + uy * (R - 0.5);
        }
        b.x = nx; b.y = ny;
      }
      b.trail.push(b.x, b.y);
      if (b.trail.length > 16) b.trail.splice(0, 2);
    }
    for (var k = bits.length - 1; k >= 0; k--) {
      var p = bits[k];
      p.t += dt;
      if (p.t > p.life) { bits.splice(k, 1); continue; }
      p.x += p.vx * dt; p.y += p.vy * dt;
    }
  }

  function render() {
    ctx.clearRect(0, 0, size, size);
    ctx.drawImage(base, 0, 0);
    ctx.drawImage(ice, 0, 0);
    ctx.globalCompositeOperation = "lighter";
    for (var e = 0; e < embers.length; e++) {
      var b = embers[e], fade = Math.min(1, (b.life - b.t) / 0.6);
      ctx.globalAlpha = 0.35 * fade;
      ctx.strokeStyle = b.c;
      ctx.lineWidth = cs * 0.5;
      ctx.lineCap = "round";
      ctx.beginPath();
      for (var t = 0; t < b.trail.length; t += 2) {
        var tx = b.trail[t] * cs, ty = b.trail[t + 1] * cs;
        if (t === 0) ctx.moveTo(tx, ty); else ctx.lineTo(tx, ty);
      }
      ctx.stroke();
      ctx.globalAlpha = fade;
      var sp = sprite(b.c), r = cs * 2.6;
      ctx.drawImage(sp, b.x * cs - r, b.y * cs - r, r * 2, r * 2);
    }
    ctx.globalAlpha = 1;
    ctx.fillStyle = "#e6f4ff";
    for (var k = 0; k < bits.length; k++) {
      var p = bits[k], a = 1 - p.t / p.life;
      ctx.globalAlpha = a;
      ctx.fillRect(p.x * cs - cs * 0.25, p.y * cs - cs * 0.25, cs * 0.5, cs * 0.5);
    }
    ctx.globalAlpha = 1;
    ctx.globalCompositeOperation = "source-over";
  }

  function frame(now) {
    if (!visible) { running = false; return; }
    var dt = Math.min(0.05, (now - last) / 1000 || 0.016);
    last = now;
    idle += dt;
    // keep it alive on its own: an ember now and then from the middle
    if (!reduceMotion && embers.length < 18) {
      autoT -= dt;
      if (autoT <= 0) { autoT = touched ? 2.4 : 0.9; throwEmber(N / 2, N / 2, 0, 0); }
    }
    step(dt);
    render();
    if (melted % 25 !== 0 && idle > 0.4) updatePct();
    requestAnimationFrame(frame);
  }
  function run() { if (!running && visible) { running = true; last = performance.now(); requestAnimationFrame(frame); } }

  // input: drag to throw a stream, tap for a burst
  var down = null, lastThrow = 0;
  function toCell(ev) {
    var r = canvas.getBoundingClientRect();
    return { x: (ev.clientX - r.left) / r.width * N, y: (ev.clientY - r.top) / r.height * N };
  }
  function inside(p) { return Math.hypot(p.x - N / 2, p.y - N / 2) < R - 0.5; }
  canvas.addEventListener("pointerdown", function (ev) {
    var p = toCell(ev);
    if (!inside(p)) return;
    canvas.setPointerCapture(ev.pointerId);
    down = { x: p.x, y: p.y, t: performance.now() };
    touched = true; idle = 0;
    tip.classList.add("gone");
    for (var k = 0; k < 3; k++) throwEmber(p.x, p.y, 0, 0);
    run();
  });
  canvas.addEventListener("pointermove", function (ev) {
    if (!down) return;
    var p = toCell(ev), now = performance.now();
    if (!inside(p) || now - lastThrow < 70) return;
    lastThrow = now;
    throwEmber(p.x, p.y, p.x - down.x, p.y - down.y);
    down.x = p.x; down.y = p.y;
  });
  function up() { down = null; }
  canvas.addEventListener("pointerup", up);
  canvas.addEventListener("pointercancel", up);
  document.getElementById("melt-reset").addEventListener("click", function () { freeze(); render(); });

  mural.onload = function () { drawBase(); render(); };
  mural.src = "img/mural.png";
  freeze();
  resize();
  render();
  window.addEventListener("resize", function () { resize(); render(); });
  if ("IntersectionObserver" in window) {
    new IntersectionObserver(function (entries) {
      visible = entries[0].isIntersecting;
      if (visible) run();
    }, { threshold: 0.2 }).observe(canvas);
  } else { visible = true; run(); }
})();
