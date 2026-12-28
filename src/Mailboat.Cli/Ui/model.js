// A form over a sample's model, made from its JSON Schema. Numbers are strings here, as the app sends and reads them.

function element(name, attributes = {}, ...children) {
  const made = document.createElement(name);
  for (const [key, value] of Object.entries(attributes)) made[key] = value;
  made.append(...children);
  return made;
}

/** Fills `into` with the form; `changed` is given the whole model at each edit that can be read. */
export function modelForm(into, schema, model, changed) {
  let value = model;
  const root = resolved(schema);
  const send = next => {
    value = next;
    changed(value);
  };
  into.replaceChildren(root.type && types(root).includes('object') && root.properties && value !== null
    ? fields(root, value, () => send(value))
    : field('Model', root, value, send));

  /** A schema with its `$ref` followed. */
  function resolved(part) {
    if (typeof part !== 'object') return {};
    if (!part.$ref) return part;
    return part.$ref.split('/').slice(1).reduce((at, key) => at[decodeURIComponent(key).replaceAll('~1', '/').replaceAll('~0', '~')], schema);
  }

  function types(part) {
    return [part.type ?? []].flat();
  }

  function nullable(part) {
    return types(part).includes('null') || part.enum?.includes(null);
  }

  function fields(part, object, edited) {
    return element('div', { className: 'fields' }, ...Object.entries(part.properties).map(([name, property]) =>
      field(name, resolved(property), object[name] ?? null, next => {
        object[name] = next;
        edited();
      })));
  }

  function field(name, part, current, set) {
    const made = element('div', { className: 'field' });
    draw(current);
    return made;

    function draw(now) {
      const optional = nullable(part);
      const label = element('span', { className: 'name', textContent: name });
      const update = next => {
        now = next;
        set(next);
      };
      const head = element('label', { className: 'head' }, label);
      if (optional) {
        const given = element('input', { type: 'checkbox', checked: now !== null, title: 'Unticked, it is null' });
        given.addEventListener('change', () => {
          update(given.checked ? blank(part) : null);
          draw(now);
        });
        head.prepend(given);
      }
      made.replaceChildren(head, ...(now === null && optional ? [] : [control(part, now, update, name)]));
    }
  }

  function control(part, now, set, name) {
    const kinds = types(part);
    if (part.enum) {
      const select = element('select', { ariaLabel: name }, ...part.enum.filter(v => v !== null).map(v => element('option', { value: v, textContent: v, selected: v === now })));
      select.addEventListener('change', () => set(select.value));
      return select;
    }
    if (kinds.includes('boolean')) {
      const box = element('input', { type: 'checkbox', checked: now, ariaLabel: name });
      box.addEventListener('change', () => set(box.checked));
      return box;
    }
    if (kinds.includes('object') && part.properties) return fields(part, now ?? blank(part), () => set(now));
    if (kinds.includes('array') && part.items) return list(part, now ?? [], set, name);
    if (kinds.includes('string') || kinds.includes('number') || kinds.includes('integer')) {
      const number = kinds.includes('number') || kinds.includes('integer');
      const long = !number && !part.format && (now?.length > 60 || now?.includes('\n'));
      const input = element(long ? 'textarea' : 'input', { value: now ?? '', ariaLabel: name, spellcheck: false });
      if (!long && part.format === 'date') input.type = 'date';
      if (number) input.inputMode = 'decimal';
      input.addEventListener('input', () => set(input.value));
      return input;
    }
    // A shape no field here fits: a dictionary, a type with subtypes.
    const json = element('textarea', { value: JSON.stringify(now, null, 2), ariaLabel: `${name}, as JSON`, spellcheck: false });
    json.addEventListener('input', () => {
      let read;
      try {
        read = JSON.parse(json.value);
      } catch {
        json.ariaInvalid = 'true';
        return;
      }
      json.ariaInvalid = null;
      set(read);
    });
    return json;
  }

  function list(part, items, set, name) {
    const made = element('div', { className: 'list' });
    draw();
    return made;

    function draw() {
      const item = resolved(part.items);
      const change = () => {
        set(items);
        draw();
      };
      made.replaceChildren(
        ...items.map((value, i) => {
          const remove = element('button', { type: 'button', textContent: 'Remove', ariaLabel: `Remove ${name} ${i + 1}` });
          remove.addEventListener('click', () => {
            items.splice(i, 1);
            change();
          });
          return element('div', { className: 'item' }, field(`${i + 1}`, item, value, next => {
            items[i] = next;
            set(items);
          }), remove);
        }),
        (() => {
          const add = element('button', { type: 'button', textContent: 'Add', ariaLabel: `Add to ${name}` });
          add.addEventListener('click', () => {
            items.push(items.length ? structuredClone(items.at(-1)) : blank(item));
            change();
          });
          return add;
        })());
    }
  }

  /** Something of a schema's type, to start from. */
  function blank(part) {
    const kinds = types(part);
    if (part.enum) return part.enum.find(v => v !== null);
    if (kinds.includes('boolean')) return false;
    if (kinds.includes('number') || kinds.includes('integer')) return '0';
    if (kinds.includes('string')) {
      return { date: '2026-01-01', 'date-time': '2026-01-01T09:00:00Z', time: '09:00:00', uuid: '00000000-0000-0000-0000-000000000000', uri: 'https://app.example/' }[part.format] ?? '';
    }
    if (kinds.includes('array')) return [];
    return Object.fromEntries(Object.entries(part.properties ?? {}).map(([name, property]) => {
      const inner = resolved(property);
      return [name, nullable(inner) ? null : blank(inner)];
    }));
  }
}
