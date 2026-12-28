import { modelForm } from '/_mailboat/model.js';

const $ = id => document.getElementById(id);
const clip = 102 * 1024;
const choices = { view: 'preview', width: 'full', scheme: 'light' };

let state = { revision: 0, building: true, errors: [], templates: [] };
let shown = '';
let asked = 0;
let formed = '';
let waiting = 0;

/** Each sample's model as it was edited, for as long as the page is open. */
const edits = new Map();

for (const name of Object.keys(choices)) {
  choices[name] = sessionStorage.getItem(name) ?? choices[name];
  $(name).addEventListener('click', event => {
    const value = event.target.closest('button')?.dataset.value;
    if (!value) return;
    choices[name] = value;
    sessionStorage.setItem(name, value);
    show(true);
  });
}

function selected() {
  const query = new URLSearchParams(location.hash.slice(1));
  const template = state.templates.find(t => t.fullName === query.get('template') && t.samples.length > 0)
    ?? state.templates.find(t => t.samples.length > 0);
  if (!template) return null;
  const sample = template.samples.includes(query.get('sample')) ? query.get('sample') : template.samples[0];
  return { template: template.fullName, sample };
}

function element(name, text, attributes = {}) {
  const made = document.createElement(name);
  made.textContent = text;
  for (const [key, value] of Object.entries(attributes)) made.setAttribute(key, value);
  return made;
}

function list() {
  const current = selected();
  $('templates').replaceChildren(...state.templates.flatMap(template => [
    element('h2', template.name, { title: template.fullName }),
    ...template.samples.map(sample => element('a', sample, {
      href: '#' + new URLSearchParams({ template: template.fullName, sample }),
      ...(current?.template === template.fullName && current.sample === sample ? { 'aria-current': 'page' } : {}),
    })),
    ...(template.problem ? [element('p', template.problem)] : []),
  ]));
  $('status').textContent = state.building ? 'Building…' : state.errors.length ? 'Not built' : '';
  $('status').className = !state.building && state.errors.length ? 'bad' : '';
  $('errors').hidden = state.errors.length === 0;
  $('errors').replaceChildren(
    element('h2', state.templates.length ? 'This build failed, so the last one that worked is shown' : 'The build failed'),
    ...state.errors.map(error => element('pre', error)));
}

function key({ template, sample }) {
  return JSON.stringify([template, sample]);
}

async function show(again = false) {
  list();
  for (const [name, value] of Object.entries(choices)) {
    for (const button of $(name).querySelectorAll('button')) button.setAttribute('aria-pressed', button.dataset.value === value);
  }
  const current = selected();
  if (!current) {
    asked++;
    shown = '';
    $('empty').textContent = state.building ? 'Building…' : state.errors.length ? '' : 'No templates yet: a .razor file with @inherits EmailTemplate<YourEmail, YourModel>.';
    $('empty').hidden = false;
    $('bar').hidden = $('frame').hidden = $('source').hidden = $('findings').hidden = $('model').hidden = true;
    return;
  }
  const now = key(current) + state.revision;
  if (!again && shown === now) return;
  if (!shown.startsWith(key(current))) {
    // Another sample: nothing on the page is of it yet.
    $('frame').hidden = $('source').hidden = $('findings').hidden = $('model').hidden = true;
    $('subject').textContent = $('size').textContent = '';
    $('empty').textContent = 'Rendering…';
    $('empty').hidden = false;
  }
  shown = now;

  const number = ++asked;
  const edited = edits.get(key(current));
  let answer;
  try {
    const response = await fetch('/_mailboat/email', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ ...current, model: edited }),
    });
    answer = await response.json();
  } catch {
    answer = { error: 'The preview server didn’t answer. Is dotnet mailboat dev still running?' };
  }
  if (number !== asked) return;

  const { email, error } = answer;
  const findings = error ? [error] : email.findings;
  $('bar').hidden = false;
  $('subject').textContent = email?.subject ?? 'This email can’t be sent';
  $('size').textContent = error ? '' : `${(email.bytes / 1024).toFixed(1)} KB of the ${clip / 1024} KB Gmail shows`;
  $('findings').hidden = findings.length === 0;
  $('findings').replaceChildren(element('h2', error ? 'It doesn’t render' : 'A mail client would break this'), ...findings.map(f => element('p', f)));
  document.title = `${email?.subject ?? 'Error'} · Mailboat`;
  model(current, email?.model);

  const preview = choices.view === 'preview';
  $('width').hidden = $('scheme').hidden = !preview;
  $('source').hidden = preview || !!error;
  $('source').textContent = error ? '' : choices.view === 'text' ? email.text : email.html;
  if (!preview || error) {
    $('frame').hidden = $('empty').hidden = true;
    return;
  }
  await load(`/_mailboat/frame?render=${answer.frame}&scheme=${choices.scheme}`, number);
}

/** The next email in place of the last once it has loaded, so an edit never blinks, and at the same place in it. */
async function load(source, number) {
  const last = $('frame');
  const next = last.cloneNode();
  next.removeAttribute('id');
  next.hidden = true;
  next.dataset.width = choices.width;
  next.setAttribute('src', source);
  const loaded = new Promise(resolve => next.addEventListener('load', resolve, { once: true }));
  last.after(next);
  await loaded;
  if (number !== asked) {
    next.remove();
    return;
  }
  const top = last.hidden ? 0 : last.contentWindow.scrollY;
  last.remove();
  next.id = 'frame';
  next.hidden = false;
  $('empty').hidden = true;
  next.contentWindow.scrollTo(0, top);
}

/** The form for a sample's model, made again only when it's of something else: a person may be typing in it. */
function model(current, given) {
  const edited = edits.get(key(current));
  const of = key(current) + JSON.stringify(given);
  $('model').hidden = !given && !edited;
  $('reset').hidden = !edited;
  if (!given) {
    // An edit that doesn't render keeps its form, to be put right; one with no form of its own has Reset.
    if (!formed.startsWith(key(current))) {
      formed = '';
      $('form').replaceChildren();
      $('uneditable').hidden = true;
    }
    return;
  }
  if (formed === of) return;
  formed = of;
  $('uneditable').hidden = !given.problem;
  $('uneditable').textContent = given.problem ?? '';
  if (given.problem) {
    $('form').replaceChildren();
    return;
  }
  modelForm($('form'), given.schema, structuredClone(edited ?? given.values ?? null), next => {
    edits.set(key(current), next);
    $('reset').hidden = false;
    clearTimeout(waiting);
    waiting = setTimeout(() => show(true), 150);
  });
}

$('form').addEventListener('submit', event => event.preventDefault());
$('reset').addEventListener('click', () => {
  edits.delete(key(selected()));
  clearTimeout(waiting);
  formed = '';
  show(true);
});

addEventListener('hashchange', () => show());

const events = new EventSource('/_mailboat/events');
events.onmessage = event => {
  state = JSON.parse(event.data);
  show();
};
events.onerror = () => {
  $('status').textContent = 'Disconnected';
  $('status').className = 'bad';
};
