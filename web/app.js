/* Anvil Aide phone app. Plain JavaScript, no libraries, no external requests.
   Everything that comes from the PC (names, log lines) is inserted with textContent, never as HTML. */
(function () {
  'use strict';

  var REF_W = 1080, REF_H = 1920;
  var TABS = ['status', 'controls', 'pvp', 'screen', 'more'];
  var MORE_PAGES = [['gear', 'Gear check'], ['stats', 'Stat roll ranges'], ['clan', 'Clan activity'], ['log', 'Log'], ['devices', 'Paired phones']];
  var $ = function (id) { return document.getElementById(id); };

  var S = {
    tab: 'status', sub: null,
    token: null, paired: false, checked: false,
    standby: false, startMsg: '', startBad: false, startAt: 0,
    status: null, skew: 0, lastOk: 0, fails: 0, offline: false, authMsg: '',
    pvp: null, gear: null, stats: null, clan: null, devices: null,
    log: [], logLast: 0,
    clanOnly: false, clanDays: 3,
    draft: null, sig: {}, toast: '', toastTimer: 0,
    frameUrl: null, frameAt: 0, frameFull: false, frameAuto: true, tap: null, frameMsg: '',
    lockUntil: 0, pairMsg: '', pairBusy: false
  };

  /* ---------- storage (may be blocked: never required) ---------- */
  function store(k, v) {
    try { if (v === undefined) return window.localStorage.getItem(k); if (v === null) window.localStorage.removeItem(k); else window.localStorage.setItem(k, v); } catch (e) { /* private mode */ }
    return null;
  }

  /* ---------- tiny DOM helper ---------- */
  function h(tag, props) {
    var e = document.createElement(tag);
    if (props) {
      Object.keys(props).forEach(function (k) {
        var v = props[k];
        if (v === null || v === undefined || v === false) return;
        if (k === 'class') e.className = v;
        else if (k === 'text') e.textContent = v;
        else if (k.indexOf('on') === 0) e.addEventListener(k.slice(2), v);
        else if (v === true) e.setAttribute(k, '');
        else e.setAttribute(k, v);
      });
    }
    for (var i = 2; i < arguments.length; i++) add(e, arguments[i]);
    return e;
  }
  function add(parent, c) {
    if (c === null || c === undefined || c === false) return;
    if (Array.isArray(c)) { c.forEach(function (x) { add(parent, x); }); return; }
    parent.appendChild(typeof c === 'object' ? c : document.createTextNode(String(c)));
  }
  function clear(e) { while (e.firstChild) e.removeChild(e.firstChild); }

  /* ---------- formatting ---------- */
  function now() { return Date.now() + S.skew; }
  function two(n) { return n < 10 ? '0' + n : '' + n; }
  function dur(ms) {
    var s = Math.max(0, Math.round(ms / 1000));
    var d = Math.floor(s / 86400), hh = Math.floor((s % 86400) / 3600), m = Math.floor((s % 3600) / 60), sec = s % 60;
    if (d > 0) return d + 'd ' + hh + 'h';
    if (hh > 0) return hh + 'h ' + two(m) + 'm';
    if (m > 0) return m + 'm ' + two(sec) + 's';
    return sec + 's';
  }
  function until(ms) { var d = ms - now(); return d <= 0 ? 'due now' : 'in ' + dur(d); }
  function ago(ms) { var d = now() - ms; return d < 5000 ? 'just now' : dur(d) + ' ago'; }
  function big(n) {
    if (n === null || n === undefined || isNaN(n)) return '-';
    var a = Math.abs(n), units = [[1e12, 't'], [1e9, 'b'], [1e6, 'm'], [1e3, 'k']];
    for (var i = 0; i < units.length; i++) if (a >= units[i][0]) return trim(n / units[i][0]) + units[i][1];
    return trim(n);
  }
  function trim(n) { return String(Math.round(n * 100) / 100); }
  function pct(p, digits) { return p === null || p === undefined ? '-' : (p * 100).toFixed(digits || 0) + '%'; }
  function signed(n, suffix) { if (n === null || n === undefined) return '-'; return (n > 0 ? '+' : '') + trim(n) + (suffix || ''); }
  function tone(n) { return n === null || n === undefined ? '' : n > 0.05 ? 'good' : n < -0.05 ? 'bad' : ''; }
  /* A countdown that the one-second timer keeps current without rebuilding the page. */
  function due(ms, prefix) {
    return h('span', { class: 'count', 'data-due': String(ms), 'data-prefix': prefix || '', text: (prefix || '') + until(ms) });
  }
  function tickCountdowns() {
    var list = document.querySelectorAll('[data-due]');
    for (var i = 0; i < list.length; i++) list[i].textContent = (list[i].getAttribute('data-prefix') || '') + until(Number(list[i].getAttribute('data-due')));
    var ages = document.querySelectorAll('[data-ago]');
    for (var j = 0; j < ages.length; j++) ages[j].textContent = ago(Number(ages[j].getAttribute('data-ago')));
  }
  function agoSpan(ms) { return h('span', { 'data-ago': String(ms), text: ago(ms) }); }

  /* ---------- network ---------- */
  function api(method, path, body, raw) {
    var headers = {};
    if (S.token) headers['Authorization'] = 'Bearer ' + S.token;
    var opts = { method: method, headers: headers, credentials: 'same-origin', cache: 'no-store' };
    if (body !== undefined) { headers['Content-Type'] = 'application/json'; opts.body = JSON.stringify(body); }
    return fetch(path, opts).then(function (r) {
      S.fails = 0;
      if (S.offline) { S.offline = false; updateChrome(); }
      if (raw && r.ok) return r;
      return r.text().then(function (t) {
        var data = null;
        try { data = t ? JSON.parse(t) : null; } catch (e) { data = null; }
        if (r.status === 401 && path !== '/api/pair' && S.paired && !(data && data.error === 'standby-unpaired')) { lostAuth('Your pairing expired or was revoked. Pair again with a new PIN.'); }
        return { ok: r.ok, status: r.status, data: data, retryAfter: r.headers.get('Retry-After') };
      });
    }, function () {
      S.fails++;
      if (S.fails >= 2 && !S.offline) { S.offline = true; updateChrome(); }
      return { ok: false, status: 0, data: null, offline: true };
    });
  }
  function lostAuth(message) {
    S.paired = false; S.checked = true; S.token = null; store('aa_token', null);
    S.authMsg = message || '';
    S.status = null;
    render(true);
  }

  /* ---------- chrome: header, banner, tabs ---------- */
  function updateChrome() {
    var paired = S.paired;
    $('top').hidden = !paired;
    $('tabs').hidden = !paired || S.standby;
    var pill = $('pill');
    var st = S.status;
    if (S.standby) { pill.className = 'pill offline'; pill.textContent = S.startAt ? 'Starting' : 'Closed'; }
    else if (S.offline) { pill.className = 'pill offline'; pill.textContent = 'Offline'; }
    else if (st) { pill.className = 'pill ' + (st.state || ''); pill.textContent = st.stateText || st.state || ''; }
    else { pill.className = 'pill'; pill.textContent = '...'; }
    var b = $('banner');
    if (S.standby && (S.startAt || !S.offline)) b.hidden = true;
    else if (S.offline) {
      b.hidden = false; b.className = 'banner bad';
      b.textContent = 'Cannot reach Anvil Aide on your PC. Check that it is running and that this phone is on the same Wi-Fi. Retrying' + (S.lastOk ? ' (last update ' + ago(S.lastOk) + ')' : '') + '...';
    } else if (S.toast) { b.hidden = false; b.className = 'banner'; b.textContent = S.toast; }
    else if (st && st.attention) { b.hidden = false; b.className = 'banner bad'; b.textContent = st.attention; }
    else b.hidden = true;
    var buttons = $('tabs').querySelectorAll('button');
    var current = TABS.indexOf(S.tab) >= 0 ? S.tab : 'more';
    for (var i = 0; i < buttons.length; i++) buttons[i].className = buttons[i].getAttribute('data-tab') === current ? 'on' : '';
  }
  function toast(msg) {
    S.toast = msg; updateChrome();
    clearTimeout(S.toastTimer);
    S.toastTimer = setTimeout(function () { S.toast = ''; updateChrome(); }, 4000);
  }

  /* ---------- commands ---------- */
  function command(name, args, label) {
    return api('POST', '/api/command', { command: name, args: args || {} }).then(function (r) {
      if (r.offline) { toast('Not sent: the PC is unreachable.'); return r; }
      if (r.status === 401) return r;
      if (r.ok && r.data) toast((r.data.ok ? '' : 'Refused: ') + (r.data.message || (label || name)));
      else toast((r.data && r.data.message) || 'The command failed.');
      pollStatus();
      return r;
    });
  }
  function ask(text, then) { if (window.confirm(text)) then(); }

  /* ---------- views ---------- */
  function section(title) { return h('h2', { text: title }); }
  function card() { var c = h('div', { class: 'card' }); for (var i = 0; i < arguments.length; i++) add(c, arguments[i]); return c; }
  function row(left, right) { return h('div', { class: 'row' }, left, right); }
  function empty(text) { return h('p', { class: 'muted', text: text }); }
  function loading() { return empty('Loading...'); }
  function btn(text, onclick, cls, extra) { var o = { type: 'button', class: cls || '', onclick: onclick }; if (extra) Object.keys(extra).forEach(function (k) { o[k] = extra[k]; }); o.text = text; return h('button', o); }

  function viewStatus() {
    var st = S.status, out = h('div');
    add(out, h('h1', { text: 'Status' }));
    if (!st) { add(out, loading()); return out; }
    var c = card();
    add(c, row(h('span', { class: 'big', text: st.stateText || st.state }), h('span', { class: 'badge', text: st.running ? 'engine on' : 'engine off' })));
    if (st.activity) add(c, h('div', { class: 'muted', text: st.activity }));
    if (st.pausedUntilMs && st.pausedUntilMs > now()) add(c, row(h('span', { text: 'You are playing. Resumes' }), due(st.pausedUntilMs)));
    add(c, row(h('span', { text: 'Game instance' }), h('span', { class: st.instanceOpen === false ? 'warn' : 'good', text: (st.instanceName || 'BlueStacks') + ': ' + (st.instanceOpen === null || st.instanceOpen === undefined ? 'unknown' : st.instanceOpen ? 'open' : 'closed') })));
    if (st.nextRoundMs) add(c, row(h('span', { text: 'Next round' }), due(st.nextRoundMs)));
    add(out, c);

    add(out, section('Timers'));
    (st.tasks || []).forEach(function (t) {
      var c2 = card();
      add(c2, row(h('strong', { text: t.name }), t.enabled ? (t.running ? h('span', { class: 'badge', text: 'running' }) : (t.nextDueMs ? due(t.nextDueMs) : h('span', { class: 'muted', text: 'no timer' }))) : h('span', { class: 'badge', text: 'off' })));
      if (t.lastResult || t.lastRunMs) {
        var line = h('div', { class: 'muted' });
        add(line, h('span', { class: t.lastOk === false ? 'bad' : t.lastOk === true ? 'good' : '', text: t.lastResult || '' }));
        if (t.lastRunMs) add(line, ' ', agoSpan(t.lastRunMs));
        add(c2, line);
      }
      if (t.detail) add(c2, h('div', { class: 'muted', text: t.detail }));
      add(out, c2);
    });
    var rs = st.research;
    if (rs && rs.summary) { add(out, section('Research')); add(out, card(h('div', { text: rs.summary }))); }
    return out;
  }

  function viewControls() {
    var st = S.status, out = h('div');
    add(out, h('h1', { text: 'Controls' }));
    if (!st) { add(out, loading()); return out; }

    var run = card(row(h('strong', { text: 'Anvil Aide' }), h('span', { class: 'badge', text: st.running ? 'running' : 'stopped' })));
    add(run, h('div', { class: 'grid2' },
      btn('Start', function () { command('start'); }, 'primary', { disabled: st.running }),
      btn('Stop', function () { ask('Stop Anvil Aide from doing anything?', function () { command('stop'); }); }, 'danger', { disabled: !st.running })));
    add(out, run);

    add(out, section('I am playing'));
    var paused = st.pausedUntilMs && st.pausedUntilMs > now();
    var play = card(h('div', { class: 'muted', text: 'Pauses all automation so the game on your phone is not signed out.' }));
    if (paused) add(play, row(h('span', { text: 'Paused, resumes' }), due(st.pausedUntilMs)));
    add(play, h('div', { class: 'grid3' },
      [30, 60, 120].map(function (m) { return btn(m + ' min', function () { command('pause', { minutes: m }); }); })));
    add(play, btn('Resume now', function () { command('resume'); }, paused ? 'primary' : '', { disabled: !paused }));
    add(out, play);

    add(out, section('Game instance'));
    add(out, card(h('div', { class: 'grid2' },
      btn('Open', function () { command('openInstance'); }, '', { disabled: st.instanceOpen === true }),
      btn('Close', function () { ask('Close the game instance on the PC?', function () { command('closeInstance'); }); }, 'danger', { disabled: st.instanceOpen === false }))));

    add(out, section('Tasks'));
    (st.tasks || []).forEach(function (t) {
      add(out, card(
        row(h('div', null, h('strong', { text: t.name }), h('div', { class: 'muted' }, t.enabled && t.nextDueMs ? due(t.nextDueMs, 'Next ') : (t.enabled ? 'No timer' : 'Off'))),
          h('button', { type: 'button', class: 'toggle', role: 'switch', 'aria-checked': t.enabled ? 'true' : 'false', 'aria-label': t.name + ' enabled', onclick: function () { command('setTaskEnabled', { task: t.id, enabled: !t.enabled }); } })),
        h('div', { class: 'row' }, btn('Run now', function () { command('runNow', { task: t.id }); }, 'small', { disabled: !t.enabled }))));
    });

    add(out, section('Research'));
    add(out, researchCard(st));
    return out;
  }

  function researchCard(st) {
    var rs = st.research || { trees: [] }, trees = rs.trees || [];
    if (!trees.length) return card(empty('No research trees are known yet.'));
    if (!S.draft || !trees.some(function (t) { return t.id === S.draft.tree; })) draftFrom(rs.tree || trees[0].id, trees);
    var d = S.draft, tree = trees.filter(function (t) { return t.id === d.tree; })[0];
    var treeSel = h('select', { 'aria-label': 'Tree', onchange: function (e) { draftFrom(e.target.value, trees); render(true); } },
      trees.map(function (t) { return h('option', { value: t.id, selected: t.id === d.tree, text: t.name + (t.id === rs.tree ? ' (active)' : '') }); }));
    var modes = [['focus', 'Focus node'], ['sweep', 'Level sweep'], ['first', 'First available']];
    var modeSel = h('select', { 'aria-label': 'Mode', onchange: function (e) { d.mode = e.target.value; render(true); } },
      modes.map(function (m) { return h('option', { value: m[0], selected: m[0] === d.mode, text: m[1] }); }));
    var c = card(h('label', { class: 'muted', text: 'Tree' }), treeSel, h('label', { class: 'muted', text: 'Mode' }), modeSel);
    if (d.mode === 'focus') {
      var nodeSel = h('select', { 'aria-label': 'Focus node', onchange: function (e) { d.node = e.target.value; } },
        [h('option', { value: '', text: 'Choose a node...' })].concat((tree.nodes || []).map(function (n) { return h('option', { value: n, selected: n === d.node, text: n }); })));
      add(c, h('label', { class: 'muted', text: 'Node to drive until maxed' }), nodeSel);
    }
    if (tree.progress) add(c, h('div', { class: 'muted', text: tree.progress }));
    add(c, btn('Apply', function () {
      if (d.mode === 'focus' && !d.node) { toast('Pick the node to focus on first.'); return; }
      command('setResearchMode', { tree: d.tree, mode: d.mode, focusNode: d.mode === 'focus' ? d.node : '' }).then(function (r) { if (r && r.ok && r.data && r.data.ok) S.draft = null; });
    }, 'primary'));
    return c;
  }
  function draftFrom(treeId, trees) {
    var t = trees.filter(function (x) { return x.id === treeId; })[0] || trees[0];
    S.draft = { tree: t.id, mode: t.mode || 'sweep', node: t.focusNode || '' };
  }

  function viewPvp() {
    var p = S.pvp, out = h('div');
    add(out, h('h1', { text: 'PvP' }));
    add(out, h('div', { class: 'grid2' },
      btn('Scan now', function () { command('scanPvp').then(function () { setTimeout(pollTab, 1500); }); }, 'primary'),
      btn('Refresh', function () { pollTab(); })));
    if (!p) { add(out, loading()); return out; }
    if (p.scanning) add(out, card(h('span', { text: 'Scanning opponents...' })));
    if (p.own) {
      var o = p.own, c = card(row(h('strong', { text: o.name || 'You' }), h('span', { class: 'muted', text: 'Power ' + big(o.power) })));
      add(c, row(h('span', { text: 'Damage ' + big(o.totalDamage) }), h('span', { text: 'Health ' + big(o.totalHealth) })));
      add(c, h('div', { class: 'muted', text: 'Forge Lv. ' + o.forgeLevel + ', ' + o.skills + ' skills, ' + o.pets + ' pets, ' + (o.mount ? 'mount' : 'no mount') + ', ' + (o.weapon || '').toLowerCase() + (o.fairy ? ', fairy ' + o.fairy : '') }));
      if (o.capturedMs) add(c, h('div', { class: 'muted' }, 'Card read ', agoSpan(o.capturedMs)));
      add(out, c);
    }
    if (!p.hasScan) { add(out, empty('No opponent scan yet. Tap Scan now.')); return out; }
    add(out, section('Opponents'));
    if (p.recommendation) add(out, card(h('span', { class: 'badge rec', text: 'Best pick' }), ' ', h('strong', { text: p.recommendation })));
    var tbl = h('table', null, h('thead', null, h('tr', null, h('th', { text: 'Opponent' }), h('th', { class: 'num', text: 'Win' }), h('th', { class: 'num', text: 'Stars' }), h('th', { class: 'num', text: 'EV' }))), h('tbody'));
    (p.opponents || []).forEach(function (r) {
      var name = h('td', null, h('div', { text: r.name }), h('div', { class: 'muted', text: big(r.power) + (r.recommended ? ' - recommended' : '') }));
      var win = h('td', { class: 'num' }, h('div', { class: r.winProbability >= 0.6 ? 'good' : r.winProbability < 0.4 ? 'bad' : '', text: pct(r.winProbability) }));
      if (r.winLow !== null && r.winLow !== undefined) add(win, h('div', { class: 'muted', text: pct(r.winLow) + '-' + pct(r.winHigh) }));
      tbl.lastChild.appendChild(h('tr', null, name, win, h('td', { class: 'num', text: r.stars }), h('td', { class: 'num', text: trim(r.expectedStars) })));
    });
    add(out, card(tbl));
    if (p.scannedMs) add(out, h('p', { class: 'muted' }, 'Scanned ', agoSpan(p.scannedMs), '. ', p.note || ''));
    return out;
  }

  function viewGear() {
    var g = S.gear, out = h('div');
    add(out, h('h1', { text: 'Gear check' }));
    if (!g) { add(out, loading()); return out; }
    if (!g.hasItem) { add(out, empty('No forged item seen yet. Forge something and it shows up here.')); return out; }
    var c = card(row(h('strong', { text: g.itemName || 'Forged item' }), h('span', { class: 'badge', text: g.verdict || 'unknown' })));
    add(c, h('div', { class: 'muted', text: (g.age || '') + (g.level ? ' Lv. ' + g.level : '') + (g.primaryText ? ' - ' + g.primaryText : '') }));
    add(out, c);
    add(out, h('div', { class: 'grid2' },
      card(h('div', { class: 'muted', text: 'Damage (DPS)' }), h('div', { class: 'big ' + tone(g.dpsChangePercent), text: signed(g.dpsChangePercent, '%') })),
      card(h('div', { class: 'muted', text: 'Survivability' }), h('div', { class: 'big ' + tone(g.survivabilityChangePercent), text: signed(g.survivabilityChangePercent, '%') }))));
    if (g.winChangePercent !== null && g.winChangePercent !== undefined) add(out, card(row(h('span', { text: 'PvP win chance' }), h('strong', { class: tone(g.winChangePercent), text: signed(g.winChangePercent, ' pts') }))));
    if ((g.changes || []).length) {
      var tbl = h('table', null, h('thead', null, h('tr', null, h('th', { text: 'Stat' }), h('th', { class: 'num', text: 'Now' }), h('th', { class: 'num', text: 'New' }))), h('tbody'));
      g.changes.forEach(function (x) { tbl.lastChild.appendChild(h('tr', null, h('td', { text: x.stat }), h('td', { class: 'num', text: trim(x.old) + '%' }), h('td', { class: 'num ' + tone(x['new'] - x.old), text: trim(x['new']) + '%' }))); });
      add(out, card(tbl));
    }
    add(out, h('p', { class: 'muted' }, g.estimate ? 'Estimate. ' : '', g.note || '', g.capturedMs ? [' Seen ', agoSpan(g.capturedMs), '.'] : ''));
    return out;
  }

  function viewStats() {
    var t = S.stats, out = h('div');
    add(out, h('h1', { text: 'Stat roll ranges' }));
    if (!t) { add(out, loading()); return out; }
    var tbl = h('table', null, h('thead', null, h('tr', null, h('th', { text: 'Stat' }), h('th', { class: 'num', text: 'Min' }), h('th', { class: 'num', text: 'Max' }))), h('tbody'));
    (t.rows || []).forEach(function (r) {
      tbl.lastChild.appendChild(h('tr', null, h('td', null, h('div', { text: r.stat }), r.confirmed ? null : h('div', { class: 'warn', text: r.note || 'Not confirmed in-game' })),
        h('td', { class: 'num', text: trim(r.min) + (r.unit || '') }), h('td', { class: 'num', text: trim(r.max) + (r.unit || '') })));
    });
    add(out, card(tbl));
    add(out, h('p', { class: 'muted', text: 'Game data ' + (t.gameDataVersion || '?') + '. Source: ' + (t.source || 'unknown') + '.' }));
    return out;
  }

  function viewClan() {
    var cl = S.clan, out = h('div');
    add(out, h('h1', { text: 'Clan activity' }));
    if (!cl) { add(out, loading()); return out; }
    if (!cl.available) { add(out, empty(cl.note || 'No clan scan yet.')); return out; }
    var only = h('button', { type: 'button', class: 'toggle', role: 'switch', 'aria-checked': S.clanOnly ? 'true' : 'false', 'aria-label': 'Inactive only', onclick: function () { S.clanOnly = !S.clanOnly; render(true); } });
    var days = h('select', { 'aria-label': 'Inactive after', onchange: function (e) { S.clanDays = Number(e.target.value); render(true); } },
      [1, 3, 7, 14].map(function (d) { return h('option', { value: d, selected: d === S.clanDays, text: 'Inactive after ' + d + (d === 1 ? ' day' : ' days') }); }));
    add(out, card(row(h('span', { text: 'Inactive only' }), only), days));
    var rows = (cl.members || []).map(function (m) {
      var d = m.lastActiveMs ? (now() - m.lastActiveMs) / 86400000 : (m.inactiveDays === null || m.inactiveDays === undefined ? null : m.inactiveDays);
      return { m: m, days: d, inactive: d === null ? !!m.inactive : d >= S.clanDays };
    });
    rows.sort(function (a, b) { return (b.days === null ? -1 : b.days) - (a.days === null ? -1 : a.days); });
    var shown = rows.filter(function (r) { return !S.clanOnly || r.inactive; });
    var tbl = h('table', null, h('thead', null, h('tr', null, h('th', { text: 'Member' }), h('th', { class: 'num', text: 'Power' }), h('th', { class: 'num', text: 'Last active' }))), h('tbody'));
    shown.forEach(function (r) {
      tbl.lastChild.appendChild(h('tr', null,
        h('td', null, h('div', { text: r.m.name }), h('div', { class: 'muted', text: r.m.role || '' })),
        h('td', { class: 'num', text: big(r.m.power) }),
        h('td', { class: 'num ' + (r.inactive ? 'bad' : '') }, r.m.lastActiveMs ? agoSpan(r.m.lastActiveMs) : (r.m.lastActiveText || 'unknown'))));
    });
    add(out, card(shown.length ? tbl : empty('Nobody matches.')));
    add(out, h('p', { class: 'muted' }, (cl.clanName || 'Clan') + ': ' + shown.length + ' of ' + rows.length + ' shown. ', cl.scannedMs ? ['Scanned ', agoSpan(cl.scannedMs), '.'] : ''));
    return out;
  }

  function viewLog() {
    var out = h('div');
    add(out, h('h1', { text: 'Log' }));
    if (!S.log.length) { add(out, empty('Nothing logged yet.')); return out; }
    var box = h('div', { class: 'card log' });
    S.log.slice().reverse().forEach(function (e) {
      var d = new Date(e.timeMs);
      box.appendChild(h('div', { class: e.level }, two(d.getHours()) + ':' + two(d.getMinutes()) + ':' + two(d.getSeconds()) + '  ' + e.message));
    });
    add(out, box);
    return out;
  }

  function viewMore() {
    var out = h('div');
    add(out, h('h1', { text: 'More' }));
    MORE_PAGES.forEach(function (p) { add(out, btn(p[1], function () { show(p[0]); }, 'link')); });
    var st = S.status;
    add(out, card(row(h('span', { text: 'Anvil Aide' }), h('span', { class: 'muted', text: st ? 'v' + st.version : '' })), btn('Sign out this phone', function () {
      ask('Sign out this phone? You will need a new PIN to pair again.', function () { api('POST', '/api/unpair', {}).then(function () { lostAuth('Signed out.'); }); });
    }, 'danger')));
    return out;
  }

  function viewDevices() {
    var out = h('div');
    add(out, backLink());
    add(out, h('h1', { text: 'Paired phones' }));
    var d = S.devices;
    if (!d) { add(out, loading()); return out; }
    d.devices.forEach(function (x) {
      add(out, card(row(h('div', null, h('strong', { text: x.name + (x.id === d.current ? ' (this phone)' : '') }), h('div', { class: 'muted' }, 'Last seen ', agoSpan(x.lastSeenMs))),
        btn('Revoke', function () { ask('Revoke ' + x.name + '?', function () { api('POST', '/api/devices/revoke', { id: x.id }).then(function () { if (x.id === d.current) lostAuth('Signed out.'); else pollTab(); }); }); }, 'small danger'))));
    });
    return out;
  }
  function backLink() { return btn('< More', function () { show('more'); }, 'small'); }

  function viewScreen() {
    var out = h('div');
    add(out, h('h1', { text: 'Screen' }));
    var wrap = h('div', { class: 'frame-wrap', id: 'framewrap' });
    var img = h('img', { id: 'frameimg', alt: 'Latest game screen', draggable: 'false' });
    if (S.frameUrl) img.src = S.frameUrl;
    wrap.appendChild(img);
    if (S.tap) { var mk = h('div', { class: 'marker' }); mk.style.left = (S.tap.fx * 100) + '%'; mk.style.top = (S.tap.fy * 100) + '%'; wrap.appendChild(mk); }
    wrap.addEventListener('click', function (e) {
      var r = img.getBoundingClientRect();
      if (S.tap || !S.frameUrl || !r.width || !r.height) return;   // one tap at a time: the next one waits for this one's answer
      var fx = Math.min(1, Math.max(0, (e.clientX - r.left) / r.width)), fy = Math.min(1, Math.max(0, (e.clientY - r.top) / r.height));
      S.tap = { fx: fx, fy: fy, x: Math.min(REF_W - 1, Math.round(fx * REF_W)), y: Math.min(REF_H - 1, Math.round(fy * REF_H)) };
      render(true);
      sendTap();
    });
    add(out, wrap);
    add(out, h('div', { class: 'muted', text: 'Touch the picture to tap the game. Anvil Aide checks every tap first and refuses spots such as the Shop.' }));
    if (S.frameMsg) add(out, empty(S.frameMsg));
    add(out, h('div', { class: 'grid2' }, btn('Refresh', function () { loadFrame(true); }),
      btn(S.frameAuto ? 'Auto refresh: on' : 'Auto refresh: off', function () { S.frameAuto = !S.frameAuto; render(true); })));
    add(out, h('label', { class: 'row muted' }, h('span', { text: 'Full quality (slower)' }),
      h('input', { type: 'checkbox', checked: S.frameFull, onchange: function (e) { S.frameFull = e.target.checked; loadFrame(true); } })));
    return out;
  }
  function sendTap() {
    var t = S.tap; if (!t) return;
    api('POST', '/api/tap', { x: t.x, y: t.y }).then(function (r) {
      if (S.tap === t) S.tap = null;
      if (r.ok && r.data) toast(r.data.message || (r.data.ok ? 'Tapped.' : 'Refused.'));
      else toast((r.data && r.data.message) || (r.offline ? 'Not sent: the PC is unreachable.' : 'The tap failed.'));
      render(true);
      setTimeout(function () { loadFrame(true); }, 1200);
    });
  }
  function loadFrame(force) {
    if (S.tab !== 'screen' || !S.paired) return;
    if (!force && S.tap) return;
    var path = '/api/frame' + (S.frameFull ? '' : '?w=540&fmt=jpg');
    api('GET', path, undefined, true).then(function (r) {
      if (r && r.ok && r.blob) {
        return r.blob().then(function (b) {
          var old = S.frameUrl;
          S.frameUrl = URL.createObjectURL(b); S.frameAt = Date.now(); S.frameMsg = '';
          var img = $('frameimg'); if (img) img.src = S.frameUrl;
          if (old) setTimeout(function () { URL.revokeObjectURL(old); }, 2000);
        });
      }
      if (r && r.status === 404) S.frameMsg = 'No screen capture yet (the game instance may be closed).';
      else if (r && r.offline) S.frameMsg = 'The PC is unreachable.';
      else if (r && r.status !== 401) S.frameMsg = 'Could not load the screen.';
      if (S.tab === 'screen') render(true);
    });
  }

  function viewPair() {
    var pin = h('input', { class: 'pin', id: 'pin', type: 'text', inputmode: 'numeric', pattern: '[0-9]*', maxlength: '6', autocomplete: 'one-time-code', placeholder: '000000', 'aria-label': 'PIN' });
    var name = h('input', { id: 'devname', type: 'text', maxlength: '40', value: store('aa_name') || (/iPhone|iPad|iPod/.test(navigator.userAgent) ? 'iPhone' : 'Phone'), 'aria-label': 'Name for this phone' });
    var msg = h('p', { id: 'pairmsg', class: 'bad', role: 'alert', text: S.pairMsg || S.authMsg });
    var go = h('button', { type: 'button', class: 'primary', id: 'pairgo', text: 'Pair this phone', onclick: function () { doPair(pin.value, name.value); } });
    pin.addEventListener('keydown', function (e) { if (e.key === 'Enter') doPair(pin.value, name.value); });
    if (S.lockUntil > Date.now()) go.disabled = true;
    return h('div', { class: 'pair stack' },
      h('img', { src: 'icon-192.png', width: '96', height: '96', alt: '' }),
      h('h1', { text: 'Anvil Aide' }),
      h('p', { class: 'muted', text: 'On your PC open Anvil Aide, go to Phone access and show a PIN. Type it here. It works once and expires after 5 minutes.' }),
      pin, h('label', { class: 'muted', text: 'Name for this phone' }), name, msg, go);
  }
  function doPair(pin, name) {
    if (S.pairBusy) return;
    pin = (pin || '').replace(/\s+/g, '');
    if (!/^[0-9]{6}$/.test(pin)) { S.pairMsg = 'Enter the 6-digit PIN.'; render(true); return; }
    S.pairBusy = true; S.pairMsg = ''; S.authMsg = '';
    store('aa_name', name);
    api('POST', '/api/pair', { pin: pin, name: name }).then(function (r) {
      S.pairBusy = false;
      if (r.ok && r.data && r.data.token) {
        S.token = r.data.token; store('aa_token', S.token); S.paired = true; S.checked = true; S.pairMsg = ''; S.authMsg = '';
        startPolling(); render(true); return;
      }
      if (r.offline) S.pairMsg = 'Cannot reach Anvil Aide on the PC. Check the address and Wi-Fi.';
      else if (r.status === 429) { var secs = (r.data && r.data.retryAfterSeconds) || Number(r.retryAfter) || 300; S.lockUntil = Date.now() + secs * 1000; S.pairMsg = (r.data && r.data.message) || 'Too many tries. Wait and try again.'; }
      else S.pairMsg = (r.data && r.data.message) || 'Pairing failed.';
      render(true);
    });
  }

  /* ---------- Anvil Aide closed on the PC ---------- */
  // The phone helper answers while the app is closed. Nothing starts by itself: the two buttons start the app, with or without the game.
  function viewStandby() {
    var out = h('div'), busy = S.startAt > 0;
    add(out, h('h1', { text: 'Anvil Aide is closed' }));
    if (!S.paired) { add(out, card(h('p', { class: 'muted', text: 'Anvil Aide is not running on your PC, and this phone is not paired at this address. Open Anvil Aide on the PC, then pair this phone with a PIN.' }))); return out; }
    add(out, card(
      h('p', { class: 'muted', text: 'Anvil Aide is not running on your PC. Nothing starts until you press a button.' }),
      h('div', { class: 'stack' },
        btn('Start Anvil Aide and the game', function () { startApp(true); }, 'primary', { disabled: busy }),
        btn('Start Anvil Aide only', function () { startApp(false); }, '', { disabled: busy })),
      h('p', { class: 'muted', text: 'Opening the game on the PC can sign it out on your phone. Anvil Aide only: it can still open the game later if your round settings say so.' }),
      S.startMsg ? h('p', { class: S.startBad ? 'bad' : '', role: 'alert', text: S.startMsg }) : null));
    return out;
  }
  function startApp(game) {
    if (S.startAt) return;
    S.startAt = Date.now(); S.startBad = false; S.startMsg = 'Asking the PC...'; render(true);
    api('POST', '/api/standby/start', { game: game }).then(function (r) {
      if (r.ok && r.data && r.data.ok) S.startMsg = r.data.message || 'Starting...';
      else { S.startAt = 0; S.startBad = true; S.startMsg = r.offline ? 'Could not reach the PC.' : ((r.data && r.data.message) || 'Could not start Anvil Aide.'); }
      render(true); loop();
    });
  }
  function enterStandby() {
    S.standby = true; S.status = null; S.tap = null; S.startAt = 0; S.startMsg = ''; S.startBad = false;
    render(true);
  }
  // Asks who holds the phone port. When the real app answers, the usual page comes back.
  function pollStandby() {
    return api('GET', '/api/session').then(function (r) {
      var closed = r.offline || (r.data && (r.data.standby || r.data.error === 'standby-unpaired'));
      if (!closed && (r.ok || r.status === 401)) {
        S.standby = false; S.startAt = 0; S.startMsg = '';
        if (r.ok && r.data && r.data.paired) { S.paired = true; S.skew = r.data.serverNowMs - Date.now(); render(true); return pollStatus(); }
        if (S.paired || S.token) lostAuth('Your pairing expired or was revoked. Pair again with a new PIN.'); else render(true);
        return;
      }
      if (S.startAt && Date.now() - S.startAt > 120000) { S.startAt = 0; S.startBad = true; S.startMsg = 'Anvil Aide did not answer within 2 minutes. Check the PC.'; render(true); }
      else updateChrome();
    });
  }

  /* ---------- rendering ---------- */
  var PAGES = { status: viewStatus, controls: viewControls, pvp: viewPvp, screen: viewScreen, more: viewMore, gear: viewGear, stats: viewStats, clan: viewClan, log: viewLog, devices: viewDevices };
  function withBack(node, tab) {
    if (['gear', 'stats', 'clan', 'log'].indexOf(tab) < 0) return node;
    var wrap = h('div'); wrap.appendChild(backLink()); wrap.appendChild(node); return wrap;
  }
  function render(force) {
    updateChrome();
    var root = $('view');
    if (!S.checked) { clear(root); root.appendChild(h('p', { class: 'muted', text: 'Connecting...' })); return; }
    if (S.standby) { clear(root); root.appendChild(viewStandby()); return; }
    if (!S.paired) { var keep = document.activeElement && document.activeElement.id === 'pin' ? $('pin').value : ''; clear(root); root.appendChild(viewPair()); if (keep) $('pin').value = keep; return; }
    var active = document.activeElement;
    if (!force && active && root.contains(active) && (active.tagName === 'SELECT' || active.tagName === 'INPUT')) return;
    var y = window.pageYOffset;
    clear(root);
    root.appendChild(withBack(PAGES[S.tab](), S.tab));
    window.scrollTo(0, y);
  }
  function show(tab) {
    S.tab = tab; S.tap = null;
    if (tab === 'controls') S.draft = null;
    render(true); window.scrollTo(0, 0);
    pollTab(); if (tab === 'screen') loadFrame(true);
  }

  /* ---------- polling ---------- */
  var timer = 0, inflight = false, frameTimer = 0;
  function pollStatus() {
    return api('GET', '/api/status').then(function (r) {
      if (r.ok && r.data) {
        var before = JSON.stringify(sigStatus(S.status));
        S.status = r.data; S.skew = r.data.serverNowMs - Date.now(); S.lastOk = Date.now();
        if (before !== JSON.stringify(sigStatus(S.status)) || S.tab === 'status') render(false); else updateChrome();
      } else if (r.status === 503 && r.data && r.data.error === 'standby') enterStandby();
      else if (r.status >= 500) { S.toast = 'Anvil Aide had an internal error. Retrying...'; updateChrome(); }
      else updateChrome();
    });
  }
  function sigStatus(s) { if (!s) return null; var c = {}; Object.keys(s).forEach(function (k) { if (k !== 'serverNowMs' && k !== 'frameMs') c[k] = s[k]; }); return c; }
  function pollTab() {
    if (!S.paired || S.standby) return;
    var t = S.tab, path = { pvp: '/api/pvp', gear: '/api/gear', stats: '/api/stats', clan: '/api/clan', devices: '/api/devices' }[t];
    if (t === 'log') {
      api('GET', '/api/log?since=' + S.logLast).then(function (r) {
        if (!r.ok || !r.data) return;
        if (r.data.lastId < S.logLast) { S.log = []; S.logLast = 0; }
        var entries = r.data.entries || [];
        if (entries.length) { S.log = S.log.concat(entries).slice(-300); S.logLast = r.data.lastId; if (S.tab === 'log') render(false); }
      });
    } else if (path) {
      api('GET', path).then(function (r) {
        if (!r.ok || !r.data) return;
        var key = t === 'devices' ? 'devices' : t, text = JSON.stringify(r.data);
        if (S.sig[key] === text) return;
        S.sig[key] = text; S[key] = r.data;
        if (S.tab === t) render(false);
      });
    }
  }
  function loop() {
    clearTimeout(timer);
    if (!S.paired && !S.standby) return;
    if (document.hidden) { timer = setTimeout(loop, 3000); return; }
    if (inflight) { timer = setTimeout(loop, 1000); return; }
    inflight = true;
    (S.standby ? pollStandby() : pollStatus()).then(function () { pollTab(); }).then(function () { inflight = false; }, function () { inflight = false; });
    timer = setTimeout(loop, S.standby ? 2500 : S.offline ? 8000 : (S.tab === 'pvp' || S.tab === 'clan' ? 5000 : 3000));
  }
  function startPolling() { clearInterval(frameTimer); loop(); frameTimer = setInterval(function () { if (S.tab === 'screen' && !S.standby && S.frameAuto && !document.hidden) loadFrame(false); }, 4000); }

  /* ---------- start ---------- */
  function start() {
    S.token = store('aa_token');
    Array.prototype.forEach.call($('tabs').querySelectorAll('button'), function (b) { b.addEventListener('click', function () { show(b.getAttribute('data-tab')); }); });
    document.addEventListener('visibilitychange', function () { if (!document.hidden && (S.paired || S.standby)) loop(); });
    setInterval(tickCountdowns, 1000);
    setInterval(function () { if (S.offline) updateChrome(); }, 5000);
    render(true);
    api('GET', '/api/session').then(function (r) {
      S.checked = true;
      if (r.status === 401 && r.data && r.data.error === 'standby-unpaired') { S.standby = true; startPolling(); }
      else if (r.ok && r.data && r.data.paired) { S.paired = true; S.standby = r.data.standby === true; S.skew = r.data.serverNowMs - Date.now(); startPolling(); }
      else if (r.offline) { S.paired = !!S.token; S.offline = true; if (S.paired) startPolling(); }
      else { S.paired = false; if (S.token && r.status === 401) S.authMsg = 'Your pairing expired or was revoked. Pair again with a new PIN.'; S.token = null; store('aa_token', null); }
      render(true);
    });
  }
  start();
})();
