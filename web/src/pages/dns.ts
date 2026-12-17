import { $, closeModals, confirmBox, del, esc, fail, flag, get, icon, openModal, patch, post, put, short, start, toast } from '../common';

interface Port { proto: string; from: number | ''; to?: number | '' }
interface Learned { name: string; group_id: number; clients: number; since: number; via_group: boolean; asks?: number; probe?: string }
interface Group {
  id: number; name: string; enabled: boolean; position: number; domains: string[]; geosite: string[]; layer: string;
  node_id: number; exit_node_ids: number[]; exit_mode: string; pool_ip: string; pool_auto: boolean; ports: Port[]; queries_24h: number;
}
interface Node { id: number; name: string; local: boolean; enabled: boolean; l7: boolean; l4: boolean; pool: string[]; cc: string; joined: boolean }
interface Clash { row: number; mine: Port; theirs: Port; group: string; pool: string }
interface Check { ok: boolean; error?: string; pool?: string; pools: { ip: string; groups: number; clashes: Clash[] | null }[]; alt: Record<string, string>; invalid?: number[] }

const PNAME: Record<string, string> = { tcp: 'TCP', udp: 'UDP', both: 'TCP+UDP' };
const portText = (r: Port) => PNAME[r.proto] + ' ' + r.from + (r.to && r.to !== r.from ? '-' + r.to : '');
const portOk = (r: Port) => { const a = +r.from, b = r.to ? +r.to : a; return a >= 1 && a <= 65535 && b >= a && b <= 65535; };
const kind = (d: string) => d.indexOf('regexp:') === 0 ? 're' : d.indexOf('*') > -1 ? 'wild' : 'exact';

start(async () => {
  let groups: Group[] = [], nodes: Node[] = [], sites: { name: string; rules: number }[] = [];
  const nodeOf = (id: number) => nodes.find(n => n.id === id);

  function fwdHtml(g: Group): string {
    const n = nodeOf(g.node_id);
    let h = '<span class="fwd">' + (n && !n.local && n.cc ? flag(n.cc) : icon('i-server', 'icon-14" style="color:var(--text-3)')) + esc(n ? (n.local ? 'This server' : n.name) : '?') + '</span>';
    if (g.layer === 'L4') h += '<div class="fwd-sub" title="' + esc(g.ports.map(portText).join(', ')) + '"><b>' + esc(g.pool_ip) + '</b> · ' + g.ports.slice(0, 2).map(portText).join(', ') + (g.ports.length > 2 ? ' +' + (g.ports.length - 2) : '') + '</div>';
    else if (g.exit_node_ids && g.exit_node_ids.length) {
      const names = g.exit_node_ids.map(id => { const x = nodeOf(id); return x ? (x.local ? 'this server' : x.name) : '#' + id; });
      h += '<div class="fwd-sub">via ' + esc(names.join(', ')) + ' · ' + esc(g.exit_mode || 'rr') + '</div>';
    }
    return h;
  }
  function chipsHtml(g: Group): string {
    const all = g.geosite.map(x => '<span class="dtag sm geo">geosite:' + esc(x) + '</span>').concat(g.domains.map(d => '<span class="dtag sm ' + kind(d) + '">' + esc(d) + '</span>'));
    return '<div class="chips">' + all.slice(0, 4).join('') + (all.length > 4 ? '<span class="more">+' + (all.length - 4) + '</span>' : '') + '</div>';
  }
  function draw() {
    const q = $<HTMLInputElement>('q').value.trim().toLowerCase();
    const list = groups.map((g, i) => [g, i] as [Group, number]).filter(([g]) => !q || g.name.toLowerCase().includes(q) || g.domains.some(d => d.includes(q)) || g.geosite.some(d => d.includes(q)));
    $('rows').innerHTML = list.length ? list.map(([g, i]) => '<tr class="' + (g.enabled ? '' : 'off') + '"><td><label class="switch"><input type="checkbox" data-toggle="' + g.id + '" ' + (g.enabled ? 'checked' : '') + ' aria-label="Enable ' + esc(g.name) + '"><i></i></label></td>'
      + '<td style="white-space:nowrap"><b style="font-weight:600">' + esc(g.name) + '</b></td>'
      + '<td>' + chipsHtml(g) + '</td>'
      + '<td><span class="tag ' + (g.layer === 'L7' ? 'tag--l7' : 'tag--l4') + '">' + g.layer + '</span></td>'
      + '<td>' + fwdHtml(g) + '</td>'
      + '<td class="r mono">' + short(g.queries_24h) + '</td>'
      + '<td class="r"><button class="icon-btn" data-edit="' + i + '" aria-label="Edit">' + icon('i-edit', 'icon-16') + '</button><button class="icon-btn danger" data-del="' + i + '" aria-label="Delete">' + icon('i-trash', 'icon-16') + '</button></td></tr>').join('')
      : '<tr><td colspan="7" class="empty">' + (groups.length ? 'No group matches' : 'No DNS groups yet. Add one with the domains that need a foreign address.') + '</td></tr>';
  }
  // ---- learned domains ----
  let learned: Learned[] = [];
  // the last probe as a short tag: green when the name opens, amber when the filter cuts it
  function probeHtml(l: Learned): string {
    if (!l.probe) return '<span class="muted" style="font-size:calc(11.5px*var(--fs))">not probed yet</span>';
    const cls = l.probe === 'opens' ? 'ptag ok' : l.probe === 'no DNS answer' ? 'ptag' : 'ptag bad';
    return '<span class="' + cls + '" title="The last probe of this name from this server"><i></i>' + esc(l.probe) + '</span>';
  }
  function drawLearned() {
    $('lrows').innerHTML = learned.length ? learned.map(l => {
      const src = l.via_group ? '<span class="tag tag--dns">' + esc(gname(l.group_id)) + '</span>' : '<span class="tag" title="No group domain came just before it">repeated</span>';
      return '<tr><td class="nm">' + esc(l.name) + '</td><td>' + src + '</td><td>' + probeHtml(l) + '</td>'
        + '<td class="act"><b>' + l.clients + '</b> client' + (l.clients === 1 ? '' : 's') + ' · <b>' + (l.asks || 0) + '</b> ask' + ((l.asks || 0) === 1 ? '' : 's') + '</td>'
        		+ '<td class="r"><button class="btn btn--ghost" data-ltest="' + esc(l.name) + '">Test</button> <button class="btn btn--ghost" data-lok="' + esc(l.name) + '">Accept</button> <button class="btn btn--ghost" data-lno="' + esc(l.name) + '">Reject</button></td></tr>';
    }).join('') : '<tr><td colspan="5" class="empty">Nothing proposed yet. Names show up here once several clients ask for them and no group covers them.</td></tr>';
  }
  async function loadLearned() {
    try { learned = await get<Learned[]>('dns/learned'); drawLearned(); } catch (er) { fail(er); }
  }
  const gname = (id: number) => (groups.find(g => g.id === id) || { name: 'no group' }).name;

  async function load() {
    [groups, nodes] = await Promise.all([get<Group[]>('groups'), get<Node[]>('nodes')]);
    draw();
    drawLearnL4(learnL4);
    await loadLearned();
  }
  // the chosen Layer 4 group, kept so the picker can be rebuilt after every save or delete
  let learnL4 = 0;
  await load();
  // the learner's two switches: off-switches are sent as they stand, so an old install is unchanged
  	get<{ dns: { learn_off: boolean; auto_off: boolean; sanction_hosts?: string[]; learn_l4_group?: number } }>('settings').then(s => {
		($<HTMLInputElement>('learn-on')).checked = !s.dns.learn_off;
		($<HTMLInputElement>('learn-auto')).checked = !s.dns.auto_off;
		($<HTMLTextAreaElement>('sanction-hosts')).value = (s.dns.sanction_hosts || []).join('\n');
		learnL4 = s.dns.learn_l4_group || 0;
		drawLearnL4(learnL4);
	}).catch(fail);
	// names with no group can go to a Layer 4 group: its ports are probed, and the learned group copies them
	function drawLearnL4(cur: number) {
		const l4 = groups.filter(g => g.layer === 'L4' && g.name.indexOf('یادگیری خودکار: ') !== 0);
		$('learn-l4').innerHTML = '<option value="0">None: use the Layer 7 relay</option>'
			+ l4.map(g => '<option value="' + g.id + '">' + esc(g.name) + ' · ' + esc(g.ports.map(portText).join(', ')) + '</option>').join('');
		$<HTMLSelectElement>('learn-l4').value = String(cur && l4.some(g => g.id === cur) ? cur : 0);
	}
	$('learn-l4').addEventListener('change', async () => {
		const id = +$<HTMLSelectElement>('learn-l4').value;
		try { await put('settings/learn', { learn_l4_group: id }); learnL4 = id; toast(id ? 'Names with no group go to Layer 4' : 'Saved'); } catch (er) { fail(er); drawLearnL4(learnL4); }
	});
	$('sanction-save').addEventListener('click', async () => {
		const list = ($<HTMLTextAreaElement>('sanction-hosts')).value.split(/[\n,]+/).map(x => x.trim().toLowerCase()).filter(Boolean);
		try {
			await put('settings/learn', { sanction_hosts: list });
			$('sanction-state').textContent = list.length ? 'Saved ' + list.length + ' domains' : 'Saved; the built-in list is used';
			toast('Saved');
		} catch (er) { fail(er); }
	});
  const saveLearn = () => put('settings/learn', { learn_off: !$<HTMLInputElement>('learn-on').checked, auto_off: !$<HTMLInputElement>('learn-auto').checked })
    .then(() => toast('Saved')).catch(fail);
  $('learn-on').addEventListener('change', saveLearn);
  $('learn-auto').addEventListener('change', saveLearn);
  get<{ sites: { name: string; rules: number }[] }>('geo/sites').then(r => { sites = r.sites; }).catch(fail);
  $('q').addEventListener('input', draw);

  // ---- editor ----
  let self: Group | null = null, geo: string[] = [], doms: string[] = [], ports: Port[] = [], layer = 'L7', poolPick = 'auto', exits: number[] = [], exitMode = 'rr';
  const sel = (id: string) => $<HTMLSelectElement>(id);

  function drawExits() {
    const entry = +sel('f-fwd').value;
    sel('f-exits').innerHTML = nodes.filter(n => n.enabled && n.l7 && n.id !== entry)
      .map(n => '<option value="' + n.id + '"' + (exits.indexOf(n.id) > -1 ? ' selected' : '') + '>' + esc(n.local ? 'This server' : n.name) + '</option>').join('');
    pruneExits();
    sel('f-exitmode').value = exitMode;
  }
  sel('f-exits').addEventListener('change', () => { exits = Array.from(sel('f-exits').selectedOptions).map(o => +o.value); });
  // the list shows only the usable exits: drop any id the list no longer offers (a node turned off,
  // or the entry server picked as an exit), so the save does not send a hidden choice
  function pruneExits() {
    const shown = Array.from(sel('f-exits').options).map(o => +o.value);
    exits = exits.filter(id => shown.indexOf(id) > -1);
  }
  sel('f-exitmode').addEventListener('change', () => { exitMode = sel('f-exitmode').value; });

  function tagInput(input: HTMLInputElement, redraw: () => void) {
    function commit(t: string) {
      t.split(/[\s,]+/).map(s => s.trim()).filter(Boolean).forEach(v => {
        if (/^geosite:/i.test(v)) { const c = v.slice(8).toLowerCase(); if (c && geo.indexOf(c) < 0) geo.push(c); drawGeo(); return; }
        if (!/^regexp:/.test(v)) v = v.toLowerCase();
        if (doms.indexOf(v) < 0) doms.push(v);
      });
      redraw();
    }
    input.addEventListener('keydown', e => {
      if (e.key === ' ' || e.key === 'Enter' || e.key === ',') { e.preventDefault(); commit(input.value); input.value = ''; }
      else if (e.key === 'Backspace' && !input.value && doms.length) { doms.pop(); redraw(); }
    });
    input.addEventListener('paste', e => { e.preventDefault(); commit((e.clipboardData || (window as any).clipboardData).getData('text')); });
    input.addEventListener('blur', () => { if (input.value.trim()) { commit(input.value); input.value = ''; } });
  }
  function drawDoms() { $('f-doms').innerHTML = doms.map((d, i) => '<span class="dtag ' + kind(d) + '">' + esc(d) + '<button type="button" data-rmd="' + i + '" aria-label="Remove">' + icon('i-x', 'icon-14') + '</button></span>').join(''); }
  tagInput($<HTMLInputElement>('f-dom-q'), drawDoms);
  $('dombox').addEventListener('click', e => { if (!(e.target as HTMLElement).closest('button')) $('f-dom-q').focus(); });

  function drawGeo() { $('f-geo').innerHTML = geo.map(g => '<span class="dtag geo">geosite:' + esc(g) + '<button type="button" data-rm="' + esc(g) + '" aria-label="Remove">' + icon('i-x', 'icon-14') + '</button></span>').join(''); }
  function drawList() {
    const q = $<HTMLInputElement>('f-geo-q').value.trim().toLowerCase().replace(/^geosite:/, '');
    const hits = sites.filter(c => geo.indexOf(c.name) < 0 && (!q || c.name.indexOf(q) > -1));
    if (q) hits.sort((a, b) => (+(b.name.indexOf(q) === 0) - +(a.name.indexOf(q) === 0)) || a.name.localeCompare(b.name));
    const shown = hits.slice(0, 80);
    $('f-geo-list').innerHTML = '<div class="ph">geosite.dat · ' + (q ? hits.length.toLocaleString('en-US') + ' of ' : '') + sites.length.toLocaleString('en-US') + ' categories</div>'
      + (shown.length ? shown.map(c => { const n = q ? esc(c.name).replace(esc(q), '<mark>' + esc(q) + '</mark>') : esc(c.name); return '<div data-add="' + esc(c.name) + '"><span>' + n + '</span><small>' + c.rules.toLocaleString('en-US') + (c.rules === 1 ? ' rule' : ' rules') + '</small></div>'; }).join('') : '<div class="ph" style="text-transform:none;letter-spacing:0">' + (sites.length ? 'No category matches' : 'Loading…') + '</div>');
  }

  function drawLayer() {
    $('f-layer').querySelectorAll('button').forEach(b => b.classList.toggle('on', b.getAttribute('data-v') === layer));
    $('i-l7').hidden = layer !== 'L7'; $('i-l4').hidden = layer !== 'L4';
    $('r-ports').hidden = layer !== 'L4'; $('r-pool').hidden = layer !== 'L4';
    $('r-exits').hidden = layer !== 'L7';
    const cur = +sel('f-fwd').value;
    const usable = (n: Node) => n.enabled && (layer === 'L7' ? n.l7 : n.l4 && n.pool.length > 0);
    sel('f-fwd').innerHTML = nodes.map(n => {
      const serves = layer === 'L7' ? n.l7 : n.l4;
      const why = !n.enabled ? ' (off)' : !serves ? ' (no ' + layer + ')' : layer === 'L4' ? (n.pool.length ? ' · ' + n.pool.length + ' pool IP' + (n.pool.length > 1 ? 's' : '') : ' (no pool IPs)') : '';
      return '<option value="' + n.id + '"' + (usable(n) ? '' : ' disabled') + '>' + esc(n.local ? 'Direct (this server)' : n.name) + why + '</option>';
    }).join('');
    const c = nodeOf(cur);
    if (c && usable(c)) sel('f-fwd').value = String(cur);
    else { const f = nodes.find(usable); if (f) sel('f-fwd').value = String(f.id); }
    drawExits();
    checkL4();
  }
  function drawPorts(bad: Record<number, string> = {}) {
    // a check answer must not rebuild the inputs the user is typing in: that drops the focus and
    // whatever was typed but not yet committed. Clash marks are updated in place instead.
    const typing = (document.activeElement as HTMLElement | null);
    const rows = $('f-ports').querySelectorAll('.prow').length;
    // rows added or removed (or a first render) always rebuild, so the list matches the model
    if (rows === ports.length && typing && typing.closest && typing.closest('#f-ports') && typing.tagName === 'INPUT') {
      $('f-ports').querySelectorAll<HTMLElement>('.prow').forEach(row => {
        const i = +row.getAttribute('data-i')!;
        row.classList.toggle('clash', !!bad[i]);
        const note = row.querySelector<HTMLElement>('.note');
        if (bad[i]) { if (note) note.textContent = bad[i]; else row.insertAdjacentHTML('beforeend', '<div class="note">' + esc(bad[i]) + '</div>'); }
        else if (note) note.remove();
      });
      return;
    }
    $('f-ports').innerHTML = ports.map((r, i) => {
      const ok = portOk(r), fromBad = !(+r.from >= 1 && +r.from <= 65535), toBad = r.to !== '' && r.to != null && !ok && !fromBad;
      return '<div class="prow' + (bad[i] ? ' clash' : '') + '" data-i="' + i + '">'
        + '<div class="radios">' + ['tcp', 'udp', 'both'].map(p => '<button type="button" data-proto="' + p + '"' + (r.proto === p ? ' class="on"' : '') + '>' + (p === 'both' ? 'Both' : p.toUpperCase()) + '</button>').join('') + '</div>'
        + '<input class="input mono' + (fromBad && r.from !== '' ? ' bad' : '') + '" type="number" min="1" max="65535" placeholder="Port" value="' + (r.from ?? '') + '" data-f="from" aria-label="Port">'
        + '<span class="dash">to</span>'
        + '<input class="input mono' + (toBad ? ' bad' : '') + '" type="number" min="1" max="65535" placeholder="optional" value="' + (r.to ?? '') + '" data-f="to" aria-label="Up to port">'
        + '<button type="button" class="icon-btn danger" data-rmp="' + i + '" aria-label="Remove port">' + icon('i-x', 'icon-14') + '</button>'
        + (bad[i] ? '<div class="note">' + esc(bad[i]) + '</div>' : '')
        + '</div>';
    }).join('');
  }
  $('f-ports').addEventListener('click', e => {
    const b = (e.target as HTMLElement).closest('[data-proto]'); if (!b) return;
    ports[+b.closest('.prow')!.getAttribute('data-i')!].proto = b.getAttribute('data-proto')!; checkL4();
  });
  $('f-ports').addEventListener('change', e => {
    const t = e.target as HTMLInputElement, f = t.getAttribute('data-f'); if (!f) return;
    (ports[+t.closest('.prow')!.getAttribute('data-i')!] as any)[f] = t.value === '' ? '' : +t.value; checkL4();
  });
  $('f-port-add').addEventListener('click', () => { ports.push({ proto: 'udp', from: '', to: '' }); checkL4(); const ins = $('f-ports').querySelectorAll<HTMLInputElement>('[data-f="from"]'); ins[ins.length - 1].focus(); });

  let checkSeq = 0;
  async function checkL4() {
    const save = $<HTMLButtonElement>('f-save');
    if (layer !== 'L4') { save.disabled = false; $('f-check').innerHTML = ''; return; }
    const n = nodeOf(+sel('f-fwd').value);
    if (!n) { save.disabled = true; drawPorts(); $('f-check').innerHTML = '<div class="check err">' + icon('i-alert', 'icon-16') + '<div>No server forwards Layer 4 yet. Turn on Layer 4 and add a pool IP on the <a href="nodes">Nodes</a> page.</div></div>'; return; }
    const valid = ports.filter(portOk);
    const seq = ++checkSeq;
    let c: Check;
    try {
      c = await post<Check>('groups/check', { id: self ? self.id : 0, layer: 'L4', node_id: n.id, pool_auto: poolPick === 'auto', pool_ip: poolPick === 'auto' ? '' : poolPick, ports: ports.map(p => ({ proto: p.proto, from: +p.from || 0, to: +(p.to || 0) })) });
    } catch (er) { fail(er); return; }
    if (seq !== checkSeq) return;
    const auto = c.ok && poolPick === 'auto' ? c.pool : (c.pools.find(p => !(p.clashes && p.clashes.length)) || { ip: '' }).ip;
    if (poolPick !== 'auto' && n.pool.indexOf(poolPick) < 0) poolPick = 'auto';
    sel('f-pool').innerHTML = '<option value="auto">Auto' + (auto ? ' (' + esc(auto) + ')' : '') + '</option>' + c.pools.map(p => {
      const cl = p.clashes || [];
      return '<option value="' + esc(p.ip) + '"' + (cl.length ? ' disabled' : '') + '>' + esc(p.ip) + (cl.length ? ' · ' + portText(cl[0].theirs) + ' used by ' + esc(cl[0].group) : ' · free') + '</option>';
    }).join('');
    sel('f-pool').value = poolPick;
    let html: string;
    if (!valid.length || (c.invalid && c.invalid.length)) {
      drawPorts();
      html = '<div class="check err">' + icon('i-alert', 'icon-16') + '<div>' + esc(c.error || 'Enter a port between 1 and 65535.') + '</div></div>';
    } else if (c.ok) {
      drawPorts();
      html = '<div class="check ok">' + icon('i-check', 'icon-16') + '<div>No collisions. Clients will get <span class="mono"><b>' + esc(c.pool || '') + '</b></span> for ' + valid.map(portText).join(', ') + '.</div></div>';
    } else if (c.pools.some(p => p.clashes && p.clashes.length)) {
      const bad: Record<number, string> = {};
      c.pools.forEach(p => (p.clashes || []).forEach(x => { if (!bad[x.row]) bad[x.row] = 'Used by ' + x.group + ' (' + portText(x.theirs) + ') on ' + p.ip; }));
      drawPorts(bad);
      const alt = Object.keys(c.alt).map(id => { const x = nodeOf(+id)!; return '<a data-alt="' + id + '">' + esc(x.local ? 'this server' : x.name) + '</a> (<span class="mono">' + esc(c.alt[id]) + '</span> is free)'; });
      const name = n.local ? 'this server' : n.name;
      html = '<div class="check err">' + icon('i-alert', 'icon-16') + '<div><b>Port collision.</b> ' + (poolPick === 'auto' ? 'Every pool IP of ' + esc(name) + ' already has the marked port. ' : 'The chosen pool IP already has the marked port. ')
        + 'Add a pool IP to ' + esc(name) + ' on the <a href="nodes">Nodes</a> page' + (alt.length ? ', or forward to ' + alt.join(' or ') : '') + '.</div></div>';
    } else {
      drawPorts();
      html = '<div class="check err">' + icon('i-alert', 'icon-16') + '<div>' + esc(c.error || 'Cannot use these ports.') + (n.pool.length ? '' : ' <a href="nodes">Add a pool IP</a>.') + '</div></div>';
    }
    $('f-check').innerHTML = html;
    save.disabled = !c.ok;
  }
  sel('f-fwd').addEventListener('change', () => { poolPick = 'auto'; drawExits(); checkL4(); });
  sel('f-pool').addEventListener('change', () => { poolPick = sel('f-pool').value; checkL4(); });

  function fill(g: Group | null) {
    self = g;
    $('m-title').textContent = g ? 'Edit group' : 'New group';
    $<HTMLInputElement>('f-on').checked = g ? g.enabled : true;
    $<HTMLInputElement>('f-name').value = g ? g.name : '';
    doms = g ? g.domains.slice() : []; geo = g ? g.geosite.slice() : [];
    ports = g && g.ports.length ? g.ports.map(r => ({ proto: r.proto, from: r.from, to: r.to || '' })) : [{ proto: 'udp', from: '', to: '' }];
    layer = g ? g.layer : 'L7';
    exits = g ? g.exit_node_ids.slice() : []; exitMode = g ? g.exit_mode || 'rr' : 'rr';
    poolPick = g && g.layer === 'L4' && !g.pool_auto && g.pool_ip ? g.pool_ip : 'auto';
    $<HTMLInputElement>('f-geo-q').value = ''; $<HTMLInputElement>('f-dom-q').value = '';
    sel('f-fwd').innerHTML = g ? '<option value="' + g.node_id + '"></option>' : '';
    if (g) sel('f-fwd').value = String(g.node_id);
    drawDoms(); drawGeo(); drawPorts();
    drawLayer();
  }
  $('f-save').addEventListener('click', async () => {
    const pend = $<HTMLInputElement>('f-dom-q'); if (pend.value.trim()) pend.dispatchEvent(new Event('blur'));
    const body = {
      name: $<HTMLInputElement>('f-name').value, enabled: $<HTMLInputElement>('f-on').checked, domains: doms, geosite: geo, layer,
      node_id: +sel('f-fwd').value, pool_auto: poolPick === 'auto', pool_ip: poolPick === 'auto' ? '' : poolPick,
      exit_node_ids: layer === 'L7' ? exits : [], exit_mode: layer === 'L7' ? exitMode : 'rr',
      ports: layer === 'L4' ? ports.filter(portOk).map(p => ({ proto: p.proto, from: +p.from, to: +(p.to || 0) })) : [],
    };
    try {
      await (self ? put('groups/' + self.id, body) : post('groups', body));
      closeModals(); toast(body.name + ' saved'); await load();
    } catch (er) { fail(er); }
  });

  document.addEventListener('click', async e => {
    const t = e.target as HTMLElement;
    const lok = t.closest('[data-lok]');
    if (lok) {
      const name = lok.getAttribute('data-lok')!;
      try { await post('dns/learned/accept', { name }); toast(name + ' accepted'); await load(); } catch (er) { fail(er); }
      return;
    }
    		const lt = t.closest('[data-ltest]');
		if (lt) {
			const name = lt.getAttribute('data-ltest')!;
			lt.textContent = 'Testing…';
			try {
				const res = await get<{ dns: string[]; doh: string; direct: string; relay: string; group?: string }>('dns/test?name=' + encodeURIComponent(name));
				const cell = lt.closest('tr')!.querySelectorAll('td')[2];
				const line = (k: string, v: string) => '<div class="muted mono" style="font-size:calc(11px*var(--fs))">' + k + ': ' + esc(v) + '</div>';
				cell.insertAdjacentHTML('beforeend', line('relay', res.relay) + line('real IP', res.doh) + line('here', res.direct || '-') + line('DNS', (res.dns || []).join(', ') || '-'));
			} catch (er) { fail(er); }
			lt.textContent = 'Test';
			return;
		}
		const lno = t.closest('[data-lno]');
    if (lno) {
      const name = lno.getAttribute('data-lno')!;
      if (await confirmBox('Reject ' + name + '?', 'It is not proposed again, across restarts.')) {
        try { await post('dns/learned/reject', { name }); toast(name + ' rejected'); await loadLearned(); } catch (er) { fail(er); }
      }
      return;
    }
    const ed = t.closest('[data-edit]'); if (ed) { fill(groups[+ed.getAttribute('data-edit')!]); openModal('m-group'); return; }
    const dl = t.closest('[data-del]');
    if (dl) {
      const g = groups[+dl.getAttribute('data-del')!];
      if (await confirmBox('Delete ' + g.name + '?', 'Its domains go back to normal answers from the upstream servers.')) {
        try { await del('groups/' + g.id); toast(g.name + ' deleted'); await load(); } catch (er) { fail(er); }
      }
      return;
    }
    if (t.closest('[data-new]')) fill(null);
    const add = t.closest('[data-add]'); if (add) { geo.push(add.getAttribute('data-add')!); $<HTMLInputElement>('f-geo-q').value = ''; drawGeo(); drawList(); $('f-geo-q').focus(); return; }
    const rm = t.closest('[data-rm]'); if (rm) { geo.splice(geo.indexOf(rm.getAttribute('data-rm')!), 1); drawGeo(); return; }
    const rmd = t.closest('[data-rmd]'); if (rmd) { doms.splice(+rmd.getAttribute('data-rmd')!, 1); drawDoms(); return; }
    const rmp = t.closest('[data-rmp]'); if (rmp) { ports.splice(+rmp.getAttribute('data-rmp')!, 1); checkL4(); return; }
    const alt = t.closest('[data-alt]'); if (alt) { sel('f-fwd').value = alt.getAttribute('data-alt')!; poolPick = 'auto'; checkL4(); return; }
    const lb = t.closest('#f-layer button'); if (lb) { layer = lb.getAttribute('data-v')!; drawLayer(); return; }
    if (!t.closest('#picker')) $('f-geo-list').hidden = true;
  });
  document.addEventListener('change', async e => {
    const t = e.target as HTMLInputElement, id = t.getAttribute('data-toggle'); if (!id) return;
    try { await patch('groups/' + id, { enabled: t.checked }); await load(); } catch (er) { fail(er); t.checked = !t.checked; }
  });
  $('f-geo-q').addEventListener('focus', () => { drawList(); $('f-geo-list').hidden = false; });
  $('f-geo-q').addEventListener('input', () => { drawList(); $('f-geo-list').hidden = false; });
  $('f-geo-q').addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); const f = $('f-geo-list').querySelector<HTMLElement>('[data-add]'); if (f) f.click(); } });
});
