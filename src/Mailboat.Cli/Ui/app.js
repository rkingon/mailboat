const $ = id => document.getElementById(id);
const clip = 102 * 1024;
const choices = { view: 'preview', width: 'full', scheme: 'light' };

let state = { revision: 0, building: true, errors: [], templates: [] };
let shown = '';
let asked = 0;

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

async function show(again = false) {
  list();
  for (const [name, value] of Object.entries(choices)) {
    for (const button of $(name).querySelectorAll('button')) button.setAttribute('aria-pressed', button.dataset.value === value);
  }
  const current = selected();
  $('bar').hidden = !current;
  $('empty').hidden = !!current;
  if (!current) {
    $('empty').textContent = state.building ? 'Building…' : state.errors.length ? '' : 'No templates yet: a .razor file with @inherits EmailTemplate<YourEmail, YourModel>.';
    $('frame').hidden = $('source').hidden = $('findings').hidden = true;
    return;
  }
  const query = new URLSearchParams({ ...current, revision: state.revision });
  if (!again && shown === query.toString()) return;
  shown = query.toString();

  const number = ++asked;
  const response = await fetch('/_mailboat/email?' + query);
  const email = await response.json();
  if (number !== asked) return;

  const findings = email.error ? [email.error] : email.findings;
  $('subject').textContent = email.subject ?? 'This email can’t be sent';
  $('size').textContent = email.error ? '' : `${(email.bytes / 1024).toFixed(1)} KB of the ${clip / 1024} KB Gmail shows`;
  $('findings').hidden = findings.length === 0;
  $('findings').replaceChildren(element('h2', email.error ? 'It doesn’t render' : 'A mail client would break this'), ...findings.map(f => element('p', f)));
  document.title = `${email.subject ?? 'Error'} · Mailboat`;

  const preview = choices.view === 'preview';
  $('width').hidden = $('scheme').hidden = !preview;
  $('frame').hidden = !preview || !!email.error;
  $('source').hidden = preview || !!email.error;
  $('source').textContent = choices.view === 'text' ? email.text : email.html;
  $('frame').dataset.width = choices.width;
  const source = `/_mailboat/frame?${query}&scheme=${choices.scheme}`;
  if (preview && !email.error && $('frame').getAttribute('src') !== source) {
    // Replaced, not navigated: each edit would be a step for the back button.
    const frame = $('frame').cloneNode();
    frame.setAttribute('src', source);
    $('frame').replaceWith(frame);
  }
}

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
