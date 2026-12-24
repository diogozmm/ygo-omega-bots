(() => {
  const $ = id => document.getElementById(id);
  const dialog = $('lists');
  const zones = {main:'Main', extra:'Extra', side:'Side'};
  let cards, deck, data, draft, selected, review, zone, dirty, editing, serial = 0, lastDeck, busy = false;
  const api = (path, body) => fetchJson('/api/decks/' + path,
    body === undefined ? {} : {method:'POST', body:JSON.stringify(body)});
  let pendingCards;
  async function loadCards() {
    if (cards) return;
    pendingCards ??= api('cards').then(items => new Map(items.map(c => [c.id,c])));
    try { cards = await pendingCards; }
    finally { pendingCards = null; }
  }
  const card = id => cards.get(id) ?? {id, original:id, name:'Carta #' + id, zone:'unknown'};
  const cost = c => data.points?.overrides[c.original] ?? data.points?.values[c.original] ?? 0;
  const known = c => data.known.includes(c.original);
  const all = () => Object.keys(zones).flatMap(k => draft[k]);
  function node(tag, text, cls) {
    const n = document.createElement(tag);
    if (text !== undefined) n.textContent = text;
    if (cls) n.className = cls;
    return n;
  }
  function notice(message='', error=false) {
    $('listNotice').textContent = message;
    $('listNotice').className = error ? 'error' : '';
  }
  function action(fn) {
    return async event => {
      if (busy) return;
      try { await fn(event); } catch (e) { notice(e.message, true); }
    };
  }
  function button(title, fn, label=title) {
    const b = node('button', title);
    b.type = 'button';
    b.setAttribute('aria-label', label);
    b.onclick = action(fn);
    return b;
  }
  function pane(id) {
    for (const b of $('tools').children) {
      b.setAttribute('aria-pressed', b.dataset.pane === id);
      $(b.dataset.pane).hidden = b.dataset.pane !== id;
    }
    $('tools').parentElement.scrollTop = 0;
  }
  function updateLabel(id, state) {
    if (id !== deckSelect.value) return;
    const active = state.versions.find(v => v.id === state.active);
    let score = '';
    if (state.genesys && cards) {
      const pts = state.points;
      const total = Object.keys(zones).flatMap(k => active.list[k]).reduce((sum,id) => {
        const key = card(id).original;
        return sum + (pts.overrides[key] ?? pts.values[key] ?? 0);
      },0);
      score = ' · ' + total + ' / 100 pt';
    }
    $('activeVersion').textContent = 'Versão ativa · ' + active.name + score;
  }
  function syncLabel() {
    const id = deckSelect.value;
    if (lastDeck === id || !id) return;
    lastDeck = id;
    $('activeVersion').textContent = '';
    api(id).then(async state => {
      if (state.genesys) await loadCards();
      updateLabel(id, state);
    }).catch(() => { lastDeck = null; });
  }
  document.addEventListener("deck-selection", syncLabel);
  deckSelect.addEventListener('change', syncLabel);
  syncLabel();
  function controls() {
    $('activate').disabled = busy || dirty || !review || selected === data.active || review.errors.length > 0;
    $('activate').textContent = dirty ? 'Rascunho' : selected === data.active ? 'Versão ativa' : 'Usar no próximo duelo';
    $('saveList').disabled = busy || !review || !all().length;
    $('versions').disabled = busy;
    $('ydke').disabled = $('omega').disabled = !review;
  }
  function renderHistory() {
    $('versions').replaceChildren(...data.versions.map(v => {
      const date = v.id === 'original' ? '' : ' · ' + new Date(v.created).toLocaleString('pt-BR');
      return new Option((data.active === v.id ? '✓ ' : '') + v.name + date, v.id);
    }));
    $('versions').value = selected;
    updateLabel(deck, data);
  }
  async function load(id) {
    selected = id;
    draft = structuredClone(data.versions.find(v => v.id === id).list);
    dirty = false;
    zone = 'main';
    $('versionName').value = '';
    $('query').value = '';
    $('rows').scrollTop = 0;
    $('query').placeholder = data.formatId === 'RushDuel' ? 'Código Omega de 9 dígitos' : 'Nome em inglês ou código da carta';
    $('importCode').value = '';
    $('adjust').hidden = true;
    renderHistory();
    pane('catalog');
    await refresh();
  }
  function label(c, flag) {
    const span = node('span', c.name);
    span.append(node('small', '#' + c.id + (flag && !known(c) ? ' · Sem regra identificada' : ''), flag && !known(c) ? 'flag' : ''));
    return span;
  }
  function change(id, adding) {
    if (adding) draft[zone].push(id);
    else draft[zone].splice(draft[zone].indexOf(id), 1);
    dirty = true;
    return refresh();
  }
  function plus(c) {
    const b = button('+', () => change(c.id, true), 'Adicionar ' + c.name);
    b.disabled = all().filter(id => card(id).original === c.original).length >= 3 || all().length >= 120;
    return b;
  }
  function search() {
    const q = $('query').value.trim().toLowerCase();
    const out = $('results');
    out.replaceChildren();
    if (!q) {
      if (data.formatId === 'RushDuel') {
        out.append(node('p','No Rush, use o código numérico do Omega. O código Omega agrupa Main e Extra. Para manter as seções separadas, use YDKE.'));
        return;
      }
      out.append(node('p','Busque uma carta pelo nome ou código. Para mover uma cópia, remova da seção atual e adicione na outra.'));
      return;
    }
    const rush = data.formatId === 'RushDuel';
    const items = rush && /^120\d{6}$/.test(q) ? [card(Number(q))] :
      [...cards.values()].filter(c => !rush && (c.id.toString() === q || c.name.toLowerCase().includes(q)))
        .sort((a,b) => Number(b.name.toLowerCase() === q) - Number(a.name.toLowerCase() === q) || a.name.localeCompare(b.name));
    if (!items.length) out.append(node('p',rush ? 'Informe o código Omega de 9 dígitos da carta Rush.' : 'Nenhuma carta encontrada.'));
    for (const c of items.slice(0,40)) {
      const row = node('div',undefined,'row');
      const add = plus(c);
      const mismatch = zone !== 'side' && c.zone !== 'unknown' && c.extra !== (zone === 'extra');
      const restricted = data.genesys && c.restricted || c.zone === 'skill' && data.formatId !== 'SpeedDuel';
      if (mismatch || restricted) {
        add.disabled = true;
        add.textContent = restricted ? 'Restrita' : c.extra ? 'Extra' : 'Main';
      }
      row.append(label(c,true));
      if (data.genesys) row.append(node('small',cost(c) + ' pt'));
      row.append(add);
      out.append(row);
    }
    if (items.length > 40) out.append(node('p','Refine a busca para ver outras cartas.'));
  }
  function scoring() {
    $('source').replaceChildren();
    const a = node('a','Konami');
    a.href = 'https://www.yugioh-card.com/en/genesys/';
    a.target = '_blank'; a.rel = 'noopener';
    $('source').append('Fonte · ', a, ' · ' + data.points.date.split('-').reverse().join('/') + ' · ' + Object.keys(data.points.values).length + ' cartas pontuadas');
    $('overrides').replaceChildren();
    for (const [id, points] of Object.entries(data.points.overrides)) {
      const row = node('div',undefined,'row');
      row.append(node('span', card(Number(id)).name + ' · ' + points + ' pt'),button('Restaurar', () => adjust(Number(id),null)));
      $('overrides').append(row);
    }
  }
  function editPoints(c) {
    pane('scoring');
    editing = c.id;
    $('adjust').hidden = false;
    $('pointName').textContent = c.name + ' · Konami ' + (data.points.values[c.original] ?? 0) + ' pt';
    $('pointCost').value = cost(c);
    $('pointCost').focus();
  }
  function render() {
    $('zones').replaceChildren(...Object.entries(zones).map(([key,name]) => {
      const ids = draft[key];
      const title = name + ' · ' + ids.length + (data.genesys ? ' (' + ids.reduce((n,id) => n+cost(card(id)),0) + ' pt)' : '');
      const b = button(title, () => { zone=key; render(); $('rows').scrollTop=0; });
      b.setAttribute('aria-pressed', zone === key);
      return b;
    }));
    const ids = draft[zone];
    $('rows').replaceChildren();
    if (!ids.length) $('rows').append(node('p','Seção vazia. Adicione cartas pela busca.'));
    for (const id of new Set(ids)) {
      const c = card(id);
      const row = node('div',undefined,'row');
      row.append(label(c,true));
      if (data.genesys) {
        const b = button(cost(c) + ' pt' + (c.original in data.points.overrides ? '*' : ''), () => editPoints(c), 'Ajustar pontos de ' + c.name);
        b.className = 'cost'; b.title = 'Pontos por cópia';
        row.append(b);
      }
      const count = node('div',undefined,'counter');
      count.append(button('−', () => change(id,false), 'Remover ' + c.name),node('span',ids.filter(i => i===id).length),plus(c));
      row.append(count);
      $('rows').append(row);
    }
    $('ruleCoverage').replaceChildren(...Object.entries(zones).map(([key, name]) => {
      const ids = draft[key];
      const count = ids.filter(id => known(card(id))).length;
      const ratio = ids.length ? Math.round(100 * count / ids.length) : 0;
      const item = node('span', ids.length ? name + ' · ' + ratio + '% (' + count + '/' + ids.length + ')' : name + ' · vazio');
      if (ids.length) {
        const meter = node('meter');
        meter.max = ids.length;
        meter.value = count;
        meter.setAttribute('aria-label', 'Cópias reconhecidas no ' + name);
        item.append(meter);
      }
      return item;
    }));
    const unknown = [...new Set(all().map(card).filter(c => !known(c)).map(c => c.name))];
    $('warnings').hidden = !unknown.length;
    $('warnings').querySelector('summary').textContent = unknown.length + ' carta(s) sem regra identificada';
    $('warnings').querySelector('p').textContent = 'Sem identificação específica no bot, o uso pode ser genérico ou incompleto. ' + unknown.join(' · ');
    $('total').hidden = !data.genesys;
    $('tools').lastElementChild.hidden = !data.genesys;
    if (data.genesys) {
      const n = all().reduce((s,id) => s+cost(card(id)),0);
      $('total').textContent = n + ' / 100 pt' + (all().some(i => card(i).original in data.points.overrides) ? ' *' : '');
      $('total').classList.toggle('over',n>100);
      scoring();
      updateLabel(deck, data);
    }
    search();
    controls();
  }
  async function refresh() {
    const seq = ++serial;
    notice();
    review = null;
    $('issues').textContent = '';
    render();
    const result = await api(deck + '/preview',{list:draft});
    if (seq !== serial) return;
    review = result;
    $('issues').textContent = result.errors.join(' ') + (result.errors.length ? ' É possível salvar como rascunho.' : '');
    controls();
  }
  async function transaction(fn) {
    busy = true;
    controls();
    try { await fn(); } finally { busy = false; controls(); }
  }
  async function adjust(id,points) {
    await transaction(async () => {
      data.points = await api('points/override',{id,points});
      $('adjust').hidden = true;
      await refresh();
      notice('Pontuação atualizada para todas as listas Genesys.');
    });
  }
  $('adjust').onsubmit = ev => { ev.preventDefault(); if (!busy) adjust(editing,$('pointCost').valueAsNumber).catch(e => notice(e.message,true)); };
  $('refreshPoints').onclick = action(() => transaction(async () => {
    notice('Consultando a Konami…');
    data.points = await api('points/refresh',{});
    $('adjust').hidden = true;
    await refresh();
    notice('Tabela atualizada. Ajustes locais preservados.');
  }));
  $('query').oninput = search;
  for (const b of $('tools').children) b.onclick = () => pane(b.dataset.pane);
  const discard = () => !dirty || confirm('Descartar as alterações não salvas?');
  $('versions').onchange = action(() => {
    if (!discard()) { $('versions').value = selected; return; }
    return load($('versions').value);
  });
  $('importList').onclick = action(() => transaction(async () => {
    const result = await api(deck + '/preview',{code:$('importCode').value});
    if (!discard()) return;
    draft = result.list;
    dirty = true;
    zone = 'main';
    pane('catalog');
    await refresh();
    notice('Importação concluída. Confira as seções e salve uma nova versão.');
  }));
  for (const id of ['ydke','omega']) $(id).onclick = action(async () => {
    $('importCode').value = review[id];
    $('importCode').select();
    try { await navigator.clipboard.writeText(review[id]); notice('Código copiado.'); }
    catch { notice('Código selecionado. Use ⌘C ou Ctrl+C para copiar.'); }
  });
  $('saveList').onclick = action(() => transaction(async () => {
    data = await api(deck + '/save',{name:$('versionName').value,list:draft});
    await load(data.versions[1].id);
    notice('Versão salva. Para ativá-la, escolha “Usar no próximo duelo”.');
  }));
  $('activate').onclick = action(() => transaction(async () => {
    data = await api(deck + '/activate',{version:selected});
    renderHistory();
    notice('Versão ativada para os próximos duelos deste bot.');
  }));
  $('editLists').onclick = action(async () => {
    deck = deckSelect.value;
    dirty = false;
    $('workspace').hidden = true;
    data = null;
    $('listTitle').textContent = 'Carregando…';
    notice();
    dialog.showModal();
    busy = true;
    try {
      await loadCards();
      data = await api(deck);
      $('listTitle').textContent = data.deckName;
      await load(data.active);
      $('workspace').hidden = false;
    } finally { busy = false; if (data) controls(); }
  });
  $('closeLists').onclick = () => { if (!busy && discard()) dialog.close(); };
  dialog.oncancel = e => { if (busy || !discard()) e.preventDefault(); };
})();
