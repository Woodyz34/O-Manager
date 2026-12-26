/* The route choice page: three real questions from the game, and a small picture of how the routes are found. */
(function () {
  "use strict";
  var $ = function (id) { return document.getElementById(id); };
  var doc = document.documentElement;
  var lang = function () { return doc.lang === "en" ? "en" : "sv"; };
  var reduce = window.matchMedia("(prefers-reduced-motion: reduce)").matches;

  /* ---------- Quiz ---------- */
  var COL = { blue: ["1", "#2160e0", "Blå", "Blue"], green: ["2", "#189c3c", "Grön", "Green"], yellow: ["3", "#f6c60c", "Gul", "Yellow"], red: ["4", "#da2424", "Röd", "Red"] };
  // Times as the game showed them. [colour, metres, seconds behind the fastest]
  var LEGS = [
    { n: 8, best: "02:01", routes: [["red", 520, 0], ["yellow", 421, 2], ["blue", 626, 21], ["green", 631, 22]] },
    { n: 1, best: "01:49", routes: [["blue", 408, 0], ["red", 502, 0], ["green", 519, 8]] },
    { n: 10, best: "01:54", routes: [["blue", 532, 0], ["red", 620, 0], ["yellow", 609, 3], ["green", 570, 11]] }
  ];
  var at = 0, picked = null;
  var img = $("quizImg");
  var src = function (answer) { return img.src.replace(/rc[qa]\d+-l/, "rc" + (answer ? "a" : "q") + LEGS[at].n + "-l"); };
  function draw() {
    var leg = LEGS[at], l = lang(), i = l === "sv" ? 2 : 3;
    $("quizLeg").textContent = (l === "sv" ? "Sträcka " : "Leg ") + leg.n + (l === "sv" ? " av 18" : " of 18");
    var order = ["blue", "green", "yellow", "red"];
    $("quizBtns").innerHTML = "";
    order.forEach(function (c) {
      if (!leg.routes.some(function (r) { return r[0] === c; })) return;
      var b = document.createElement("button");
      b.type = "button";
      b.className = "quiz-btn" + (picked === c ? " picked" : "");
      b.style.background = COL[c][1];
      if (c === "yellow") b.style.color = "#3b2a0c";
      b.innerHTML = "<b>" + COL[c][0] + "</b>" + COL[c][i];
      b.disabled = picked !== null;
      b.addEventListener("click", function () { picked = c; img.src = src(true); draw(); });
      $("quizBtns").appendChild(b);
    });
    var times = $("quizTimes"), verdict = $("quizVerdict");
    times.hidden = picked === null;
    verdict.textContent = "";
    verdict.className = "quiz-verdict";
    if (picked === null) { times.innerHTML = ""; return; }   // no times or lengths left from the last leg
    times.innerHTML = leg.routes.map(function (r, k) {
      return '<li' + (r[0] === picked ? ' class="mine"' : "") + '><i style="background:' + COL[r[0]][1] + '"></i><span>' + COL[r[0]][i] + " <small>" + r[1] + " m</small></span><b>" + (k === 0 ? leg.best : "+" + r[2] + " s") + "</b></li>";
    }).join("");
    var mine = leg.routes.filter(function (r) { return r[0] === picked; })[0];
    var right = mine[2] === 0;
    verdict.className = "quiz-verdict " + (right ? "good" : "bad");
    verdict.textContent = right ? (l === "sv" ? "Rätt! Du valde det snabbaste." : "Right! You picked the fastest.")
      : (l === "sv" ? "Inte riktigt. Du tappade " + mine[2] + " sekunder." : "Not quite. You lost " + mine[2] + " seconds.");
  }
  $("quizNext").addEventListener("click", function () { at = (at + 1) % LEGS.length; picked = null; img.src = src(false); draw(); });
  $("lang").addEventListener("click", function () { setTimeout(draw, 0); });
  document.addEventListener("keydown", function (e) {
    if (picked !== null || document.querySelector("dialog[open]")) return;
    var r = $("quiz").getBoundingClientRect();
    if (r.bottom < 0 || r.top > window.innerHeight) return;
    var c = Object.keys(COL).filter(function (k) { return COL[k][0] === e.key; })[0];
    if (c && LEGS[at].routes.some(function (x) { return x[0] === c; })) { picked = c; img.src = src(true); draw(); }
  });
  draw();
  // Fetch the answers ahead, so the swap is instant
  LEGS.forEach(function (leg) { [0, 1].forEach(function (a) { new Image().src = img.src.replace(/rc[qa]\d+-l/, "rc" + (a ? "a" : "q") + leg.n + "-l"); }); });

  /* ---------- How the routes are found: A* on a small made-up town ---------- */
  var cv = $("algo"), g = cv.getContext("2d");
  var W = 48, H = 30, S = cv.width / W;
  // 0 street, 1 house (cannot be passed), 2 park (slow)
  var map = [];
  for (var y = 0; y < H; y++) { map.push([]); for (var x = 0; x < W; x++) map[y].push(0); }
  function box(x0, y0, w, h, v) { for (var y = y0; y < y0 + h; y++) for (var x = x0; x < x0 + w; x++) map[y][x] = v; }
  box(7, 3, 7, 8, 1); box(17, 2, 9, 5, 1); box(29, 4, 6, 9, 1); box(38, 2, 7, 6, 1);
  box(5, 14, 9, 6, 1); box(17, 10, 8, 9, 1); box(28, 16, 10, 6, 1); box(40, 12, 5, 11, 1);
  box(8, 23, 12, 4, 1); box(23, 22, 7, 6, 1); box(33, 25, 9, 3, 1);
  box(26, 8, 3, 7, 2); box(14, 19, 8, 3, 2);
  var START = [3, 25], GOAL = [43, 9];

  function search(blocked) {
    var cost = {}, from = {}, open = [], seen = [], done = {};
    var key = function (x, y) { return y * W + x; };
    var h = function (x, y) { var dx = Math.abs(x - GOAL[0]), dy = Math.abs(y - GOAL[1]); return Math.max(dx, dy) + 0.414 * Math.min(dx, dy); };
    cost[key(START[0], START[1])] = 0;
    open.push([h(START[0], START[1]), START[0], START[1]]);
    while (open.length) {
      open.sort(function (a, b) { return b[0] - a[0]; });
      var c = open.pop(), cx = c[1], cy = c[2], ck = key(cx, cy);
      if (done[ck]) continue;
      done[ck] = 1; seen.push([cx, cy]);
      if (cx === GOAL[0] && cy === GOAL[1]) break;
      for (var dy = -1; dy <= 1; dy++) for (var dx = -1; dx <= 1; dx++) {
        var nx = cx + dx, ny = cy + dy;
        if ((!dx && !dy) || nx < 0 || ny < 0 || nx >= W || ny >= H || map[ny][nx] === 1 || (blocked && blocked[key(nx, ny)])) continue;
        if (dx && dy && (map[cy][nx] === 1 || map[ny][cx] === 1)) continue;
        var nc = cost[ck] + (dx && dy ? 1.414 : 1) * (map[ny][nx] === 2 ? 1.8 : 1), nk = key(nx, ny);
        if (cost[nk] === undefined || nc < cost[nk]) { cost[nk] = nc; from[nk] = [cx, cy]; open.push([nc + h(nx, ny), nx, ny]); }
      }
    }
    var path = [GOAL], p = GOAL;
    while (from[key(p[0], p[1])]) { p = from[key(p[0], p[1])]; path.unshift(p); }
    return { seen: seen, path: path, time: cost[key(GOAL[0], GOAL[1])] };
  }

  var first = search(null);
  var wall = {}, mid = first.path[Math.floor(first.path.length / 2)];
  for (var by = -4; by <= 4; by++) for (var bx = -4; bx <= 4; bx++) {
    var X = mid[0] + bx, Y = mid[1] + by;
    if (X >= 0 && Y >= 0 && X < W && Y < H) wall[Y * W + X] = 1;
  }
  var second = search(wall);

  var CAPS = [
    ["Sökningen sprider sig från start och provar de mest lovande rutorna först.", "The search spreads from the start and tries the most promising squares first."],
    ["Snabbaste vägen är hittad.", "The fastest way is found."],
    ["En del av den spärras av, och datorn söker igen.", "Part of it is blocked, and the computer searches again."],
    ["Nu finns två olika vägval att jämföra.", "Now there are two different routes to compare."]
  ];
  var phase = 0, step = 0, hold = 0, running = false;

  function cell(x, y, c) { g.fillStyle = c; g.fillRect(x * S, y * S, S + 0.5, S + 0.5); }
  function line(path, colour, share) {
    var n = Math.max(2, Math.round(path.length * share));
    g.beginPath();
    for (var i = 0; i < n && i < path.length; i++) g[i ? "lineTo" : "moveTo"]((path[i][0] + 0.5) * S, (path[i][1] + 0.5) * S);
    g.lineWidth = 8; g.lineCap = g.lineJoin = "round"; g.strokeStyle = colour; g.stroke();
  }
  function ring(p, double) {
    g.lineWidth = 4; g.strokeStyle = "#b93ba8";
    [16, double ? 10 : 0].forEach(function (r) { if (!r) return; g.beginPath(); g.arc((p[0] + 0.5) * S, (p[1] + 0.5) * S, r, 0, 7); g.stroke(); });
  }
  function paint() {
    for (var y = 0; y < H; y++) for (var x = 0; x < W; x++) cell(x, y, map[y][x] === 1 ? "#8b8f8c" : map[y][x] === 2 ? "#cfd86a" : "#f6dfc4");
    var run = phase >= 2 ? second : first;
    if (phase === 0 || phase === 2) for (var i = 0; i < Math.min(step, run.seen.length); i++) cell(run.seen[i][0], run.seen[i][1], "rgba(46,106,73,.3)");
    if (phase >= 2) Object.keys(wall).forEach(function (k) { if (map[Math.floor(k / W)][k % W] !== 1) cell(k % W, Math.floor(k / W), "rgba(218,36,36,.35)"); });
    if (phase >= 1) line(first.path, "#2160e0", phase === 1 ? step / 40 : 1);
    if (phase === 3) line(second.path, "#da2424", step / 40);
    ring(START); ring(GOAL, true);
    $("algoCap").textContent = CAPS[phase][lang() === "sv" ? 0 : 1];
  }
  function tick() {
    if (!running) return;
    var run = phase >= 2 ? second : first;
    var end = phase === 0 || phase === 2 ? run.seen.length : 40;
    if (step < end) step += phase === 0 || phase === 2 ? 7 : 1;
    else if (++hold > (phase === 3 ? 200 : 60)) { phase = (phase + 1) % 4; step = 0; hold = 0; }
    paint();
    requestAnimationFrame(tick);
  }
  if (reduce) { phase = 3; step = 40; paint(); }
  else {
    paint();
    new IntersectionObserver(function (es) {
      var on = es[es.length - 1].isIntersecting;
      if (on && !running) { running = true; requestAnimationFrame(tick); }
      else if (!on) running = false;
    }).observe(cv);
  }
  $("lang").addEventListener("click", function () { setTimeout(paint, 0); });
})();
