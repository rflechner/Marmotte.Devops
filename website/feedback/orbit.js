const TAU = Math.PI * 2;
const EXIT_TRAVEL_MS = 624;
const ORBIT_RADIANS_PER_MS = .0006625;
const parseRGB = hex => [1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16));

export function makeOrbit(canvas, body, labels, center, hint, exitNodes, reducedMotion) {
  const ctx = canvas.getContext('2d');
  if (!ctx) {
    hint.hidden = true;
    return { update() {} };
  }

  let w, h, k, ratio, frame, lastTime, progress = 0;
  let mode = 'local', active = 0, nodes = [], angles = [], labelEls = [];
  let exitIndex = -1, exitAt = 0, anchors = [];
  let yaw = -.12, tilt = .62, shiftX = 0, shiftY = 0, drag = null;
  let inView = true;
  const colors = { local: '#39e6d7', remote: '#ffc763' };

  function resize() {
    ({ width: w, height: h } = body.getBoundingClientRect());
    ratio = Math.min(window.devicePixelRatio || 1, 2);
    canvas.width = Math.round(w * ratio);
    canvas.height = Math.round(h * ratio);
    k = Math.min(w * .213, h * .33);
    ctx.setTransform(ratio, 0, 0, ratio, 0, 0);
    measureExit();
    paint();
  }

  function measureExit() {
    const rect = body.getBoundingClientRect();
    anchors = mode === 'local' ? exitNodes.map(node => {
      const box = node.getBoundingClientRect();
      return [box.left - rect.left + box.width / 2, box.top - rect.top + box.height / 2];
    }) : [];
  }

  function project(x, y, z) {
    const turn = yaw + shiftX, slope = tilt + shiftY;
    const rx = x * Math.cos(turn) - z * Math.sin(turn);
    const rz = x * Math.sin(turn) + z * Math.cos(turn);
    const zoom = 5.2 / (5.2 - rz * .45 + y * .14);
    return [
      w * .5 + rx * k * zoom,
      h * (mode === 'local' ? .385 : .44) + (rz * slope - y * .85) * k * zoom,
      zoom,
    ];
  }

  function curve(t, side = 0, y = 0) {
    const wide = mode === 'local' ? 1.42 : 1.76;
    const deep = mode === 'local' ? .95 : 1.15;
    return project((wide + side) * Math.cos(t), y, (deep + side) * Math.sin(t));
  }

  function stroke(points, color, width = 1, close = false) {
    ctx.beginPath();
    for (let n = 0; n < points.length; n++) {
      const [x, y] = points[n];
      if (n === 0) ctx.moveTo(x, y);
      else ctx.lineTo(x, y);
    }
    if (close) ctx.closePath();
    ctx.strokeStyle = color;
    ctx.lineWidth = width;
    ctx.stroke();
  }

  function fill(points, color) {
    ctx.beginPath();
    for (let n = 0; n < points.length; n++) {
      const [x, y] = points[n];
      if (n === 0) ctx.moveTo(x, y);
      else ctx.lineTo(x, y);
    }
    ctx.closePath();
    ctx.fillStyle = color;
    ctx.fill();
  }

  function dot(x, y, radius, color) {
    ctx.beginPath();
    ctx.arc(x, y, radius, 0, TAU);
    ctx.fillStyle = color;
    ctx.fill();
  }

  function path(side = 0, y = 0, start = 0, span = TAU, n = 100) {
    return Array.from({ length: n + 1 }, (_, i) => curve(start + i * span / n, side, y));
  }

  function paint() {
    if (!w || !h || !nodes.length) return;
    ctx.clearRect(0, 0, w, h);
    const base = colors[mode];
    const [r, g, b] = parseRGB(base);
    const color = a => `rgba(${r},${g},${b},${a})`;

    const gridY = -.66;
    for (let i = -7; i <= 7; i++) {
      const x = i * .38;
      stroke([project(x, gridY, -1.96), project(x, gridY, 1.96)], i === 0 ? '#3d6c6d85' : '#41777837');
    }
    for (let i = -5; i <= 5; i++) {
      const z = i * .39;
      stroke([project(-2.66, gridY, z), project(2.66, gridY, z)], i === 0 ? '#3d6c6d85' : '#41777837');
    }
    const gridCorners = [[-2.66,-1.96],[2.66,-1.96],[2.66,1.96],[-2.66,1.96]].map(([x,z]) => project(x, gridY,z));
    stroke(gridCorners, '#5e92917c', 1, true);
    for (const [x, y] of gridCorners) dot(x, y, 2, '#71a2a19a');

    const side = .105, thickness = -.19;
    const trackOuter = path(side), trackOuterLow = path(side, thickness);
    const trackInner = path(-side), trackInnerLow = path(-side, thickness);
    stroke(path(0, gridY), color(.22));
    // Draw the far inner wall and near outer wall before the top surface.
    fill([...trackInner.slice(50), ...trackInnerLow.slice(50).reverse()], color(.3));
    fill([...trackOuter.slice(0, 51), ...trackOuterLow.slice(0, 51).reverse()], '#112f33');
    fill([...trackOuter.slice(0, 51), ...trackOuterLow.slice(0, 51).reverse()], color(.22));
    stroke(trackOuterLow.slice(0, 51), color(.48));
    fill([...trackOuter, ...[...trackInner].reverse()], '#102d32');
    fill([...trackOuter, ...[...trackInner].reverse()], color(.22));
    stroke(trackOuter, color(.85), 1.3);
    stroke(trackInner, color(.52), 1);
    ctx.setLineDash([2, 6]);
    stroke(path(), color(.52));
    ctx.setLineDash([]);

    const start = angles[0];
    const cursor = reducedMotion.matches ? (angles[active ?? 0] ?? start) : start + progress;
    const [px, py, zoom] = curve(cursor);
    if (!reducedMotion.matches && exitIndex < 0) {
      ctx.shadowColor = base;
      ctx.shadowBlur = 14;
      stroke(path(0, 0, cursor - .62, .62, 18), base, 2.1);
      dot(px, py, 3.65 * zoom, '#effff7');
      ctx.shadowBlur = 0;
    }

    center.style.top = `${h * (mode === 'local' ? .369 : .424)}px`;
    angles.forEach((angle, i) => {
      const [x, y, z] = curve(angle);
      const ground = curve(angle, 0, gridY);
      stroke([ground, [x, y]], color(i === active ? .59 : .32));
      dot(ground[0], ground[1], 2.2, color(.38));
      dot(x, y, (i === active ? 9 : 6.7) * z, '#0f292e');
      dot(x, y, (i === active ? 6 : 3.3) * z, i === active ? base : color(.77));
      if (i === active) dot(x, y, 2 * z, '#f2fff9');

      const el = labelEls[i];
      const isNear = Math.sin(angle + yaw + shiftX) > -.04;
      const labelW = el.offsetWidth || 72;
      const labelX = Math.max(labelW / 2 + 6, Math.min(w - labelW / 2 - 6, x));
      const labelY = Math.max(15, Math.min(h - 36, y + (isNear ? 24 : -24)));
      stroke([[x, y + (isNear ? 5 : -5)], [labelX, labelY + (isNear ? -9 : 9)]], color(.46));
      el.style.left = `${labelX}px`;
      el.style.top = `${labelY}px`;
    });
    if (mode === 'local' && anchors.length === 3) paintExit();
  }

  function paintExit() {
    const start = curve(2.48, .11);
    const gate = anchors[0];
    const bendY = Math.max(start[1] + 8, gate[1] - 33);
    const entry = [[start[0], start[1]], [start[0], bendY - 5], [start[0] + (gate[0] > start[0] ? 6 : -6), bendY], [gate[0], bendY], gate];
    const ready = exitIndex >= 0;
    ctx.setLineDash(ready ? [] : [3, 5]);
    stroke(entry, ready ? '#8ee2bb' : '#638e8c', ready ? 2 : 1);
    ctx.setLineDash([]);
    dot(start[0], start[1], 3, ready ? '#9af4c5' : '#739b97');
    if (!ready || reducedMotion.matches) return;
    const t = Math.min(1, (performance.now() - exitAt) / EXIT_TRAVEL_MS);
    if (t >= 1) return;
    const path = exitIndex === 0 ? entry : [anchors[exitIndex - 1], anchors[exitIndex]];
    const segments = path.slice(1).map((point, i) => Math.hypot(point[0] - path[i][0], point[1] - path[i][1]));
    let distance = segments.reduce((sum, length) => sum + length, 0) * t;
    for (let i = 0; i < segments.length; i++) {
      if (distance > segments[i]) { distance -= segments[i]; continue; }
      const p = segments[i] ? distance / segments[i] : 0;
      const x = path[i][0] + (path[i+1][0] - path[i][0]) * p;
      const y = path[i][1] + (path[i+1][1] - path[i][1]) * p;
      dot(x, y, 4, '#e5fff2');
      break;
    }
  }

  function tick(now) {
    if (lastTime != null) progress = (progress + Math.min(42, now - lastTime) * ORBIT_RADIANS_PER_MS) % TAU;
    lastTime = now;
    paint();
    frame = requestAnimationFrame(tick);
  }

  function scheduling() {
    if (frame) cancelAnimationFrame(frame);
    frame = null;
    lastTime = null;
    if (inView && !document.hidden && !reducedMotion.matches) frame = requestAnimationFrame(tick);
    else paint();
  }

  function update(key, newNodes, activeIndex, stage) {
    if (mode !== key || !nodes.length) {
      mode = key;
      nodes = newNodes;
      const degrees = mode === 'local' ? [-155, -59, 22, 126] : [-160, -94, -13, 61, 137];
      angles = degrees.map(a => a * Math.PI / 180);
      progress = 0;
      labelEls = nodes.map(label => {
        const el = document.createElement('span');
        el.className = 'scene-node';
        el.textContent = label;
        return el;
      });
      labels.replaceChildren(...labelEls);
    }
    if (active !== activeIndex && activeIndex !== null) progress = angles[activeIndex] - angles[0];
    active = activeIndex;
    if (stage !== exitIndex) exitAt = performance.now();
    exitIndex = stage;
    measureExit();
    labelEls.forEach((el, i) => el.classList.toggle('active', i === active));
    paint();
  }

  new ResizeObserver(resize).observe(body);
  new IntersectionObserver(([entry]) => { inView = entry.isIntersecting; scheduling(); }).observe(body);
  document.addEventListener('visibilitychange', scheduling);
  reducedMotion.addEventListener('change', scheduling);

  canvas.addEventListener('pointerdown', event => {
    if (!event.isPrimary || event.button !== 0) return;
    drag = { id: event.pointerId, x: event.clientX, y: event.clientY, dx: shiftX, dy: shiftY };
    canvas.setPointerCapture(event.pointerId);
  });
  canvas.addEventListener('pointermove', event => {
    if (!drag || drag.id !== event.pointerId) return;
    shiftX = Math.max(-.55, Math.min(.55, drag.dx + (event.clientX - drag.x) * .0042));
    shiftY = Math.max(-.14, Math.min(.22, drag.dy - (event.clientY - drag.y) * .0024));
    paint();
  });
  for (const type of ['pointerup', 'pointercancel', 'lostpointercapture']) {
    canvas.addEventListener(type, () => { drag = null; });
  }
  canvas.addEventListener('dblclick', () => { shiftX = shiftY = 0; paint(); });

  return { update };
}
