/*
 * La page de la tablette. Aucun texte recu n'est jamais interprete comme du HTML : les noms de
 * boutiques et d'articles viennent de joueurs, ceux des macros du pilote.
 */
'use strict';

const el = (id) => document.getElementById(id);
const body = document.body;

let t = {};
let events = null;
let toastTimer = 0;

/** Les boutons a l'ecran, par commande. */
const keys = new Map();

function make(tag, text, className) {
  const node = document.createElement(tag);
  if (text !== undefined) node.textContent = text;
  if (className) node.className = className;
  return node;
}

function toast(text) {
  el('toast').textContent = text;
  clearTimeout(toastTimer);
  if (text) toastTimer = setTimeout(() => toast(''), 5000);
}

function post(path, data) {
  return fetch(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(data),
  });
}

async function load(path) {
  const answer = await fetch(path);
  if (answer.status === 401) show('pair');
  if (!answer.ok) throw new Error(answer.status);
  return answer.json();
}

function show(view) {
  body.dataset.view = view;
  if (view === 'pair') {
    if (events) events.close();
    events = null;
    el('mode').textContent = '';
    el('code').focus();
  }
}

// ---------------------------------------------------------------- l'etat, en direct

function follow() {
  if (events) events.close();
  events = new EventSource('/events');

  events.onmessage = (message) => paint(JSON.parse(message.data));

  events.onerror = () => {
    el('mode').textContent = t.Lost || '';
    keys.forEach((key) => key.classList.remove('on'));
    el('readings').replaceChildren();
    el('ship-note').textContent = '';

    // Le navigateur retente seul une ligne coupee, mais abandonne sur un refus : PC redemarre,
    // ou tablette oubliee. Relire les boutons dit lequel des deux.
    if (events && events.readyState === EventSource.CLOSED) {
      events = null;
      setTimeout(start, 3000);
    }
  };
}

function paint(state) {
  el('mode').textContent = state.kill_switch ? t.Stopped : state.simulation ? t.Simulation : '';
  el('stop').classList.toggle('on', state.kill_switch);

  const ship = state.ship;
  body.dataset.ship = ship ? 'yes' : 'no';
  if (!ship && body.dataset.tab === 'ship') open('buttons');

  const states = (ship && ship.states) || {};
  keys.forEach((key, command) => key.classList.toggle('on', states[command] === true));

  if (!ship) return;
  el('ship-name').textContent = ship.name || t.TabShip;
  el('ship-note').textContent = ship.note || '';
  el('readings').replaceChildren(...ship.readings.map((reading) => {
    const cell = make('div');
    cell.append(make('span', reading.label), make('b', reading.value, reading.tone));
    return cell;
  }));
}

// ---------------------------------------------------------------- les boutons

async function loadButtons() {
  const { groups } = await load('/buttons');
  keys.clear();
  const parts = [];

  groups.forEach((group) => {
    const grid = make('div', undefined, 'grid');
    group.buttons.forEach((button) => {
      const key = make('button', button.name);
      key.type = 'button';
      key.addEventListener('click', () => press(key, button.id));
      keys.set(button.id, key);
      grid.append(key);
    });
    parts.push(make('h2', group.name), grid);
  });

  el('buttons').replaceChildren(...(parts.length ? parts : [make('p', t.NoButton, 'muted')]));
}

async function press(key, command) {
  key.classList.remove('done', 'refused');
  key.classList.add('busy');
  let refusal = t.Refused;

  try {
    const answer = await post('/press', { command });
    if (answer.status === 401) { show('pair'); return; }
    if (answer.ok) refusal = (await answer.json()).refusal;
  } catch (error) {
    refusal = t.Lost;
  }

  key.classList.remove('busy');
  key.classList.add(refusal ? 'refused' : 'done');
  setTimeout(() => key.classList.remove('done', 'refused'), 1200);
  if (refusal) toast(refusal);
}

el('stop').addEventListener('click', () => post('/stop', {}).then(
  (answer) => { if (!answer.ok) toast(t.Refused); }, () => toast(t.Lost)));

// ---------------------------------------------------------------- les favoris

async function loadShop() {
  const { favorites } = await load('/favorites');
  const price = (value) => (value === null ? '\u2014' : value.toLocaleString(document.documentElement.lang));

  el('shop').replaceChildren(...(favorites.length ? favorites.map((article) => {
    const box = make('details');
    const head = make('summary');
    const label = make('div', article.name);
    const first = article.offers[0];
    label.append(make('small', first ? first.place : t.NotSold));
    head.append(label, make('b', price(first ? first.price : null)));

    const list = make('ul');
    article.offers.forEach((offer) => {
      const line = make('li');
      const where = make('div', offer.place);
      where.append(make('span', offer.shop), make('span', offer.age, offer.old ? 'old' : ''));
      line.append(where, make('b', price(offer.price)));
      list.append(line);
    });

    box.append(head, list);
    return box;
  }) : [make('p', t.NoFavorite, 'muted')]));
}

// ---------------------------------------------------------------- navigation

function open(tab) {
  body.dataset.tab = tab;
  document.querySelectorAll('nav button').forEach((button) =>
    button.classList.toggle('on', button.dataset.open === tab));
  if (tab === 'shop') loadShop().catch(() => toast(t.Lost));
  if (tab === 'buttons') loadButtons().catch(() => toast(t.Lost));
}

document.querySelectorAll('nav button').forEach((button) =>
  button.addEventListener('click', () => open(button.dataset.open)));

el('pair-form').addEventListener('submit', async (event) => {
  event.preventDefault();
  el('pair-error').textContent = '';

  try {
    const answer = await post('/pair', { code: el('code').value });
    if (!answer.ok) { el('pair-error').textContent = t.PairWrong; return; }
    el('code').value = '';
    await start();
  } catch (error) {
    el('pair-error').textContent = t.Lost;
  }
});

async function start() {
  try {
    t = await load('/texts');
    document.documentElement.lang = t.Language;
    document.querySelectorAll('[data-t]').forEach((node) => { node.textContent = t[node.dataset.t]; });
    await loadButtons();
    show('panel');
    open(body.dataset.tab);
    follow();
  } catch (error) {
    // Pas appairee : la page de code est deja la. Sinon le PC ne repond pas : on reessaie.
    if (body.dataset.view !== 'pair') {
      el('mode').textContent = t.Lost || '\u2026';
      setTimeout(start, 3000);
    }
  }
}

start();
