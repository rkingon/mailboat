---
status: built
release: 0.1.0
from: a consumer
---

# Edit a sample's values in `dev`, not only pick among samples

Built: `dev` shows a form made from the model's JSON Schema. An edit renders at once, lasts while the page is open, and is
never written to the template.

**Why:** a long name, a missing value or a tenth line is a question asked while looking at the email, and a sample written
for each is code nobody keeps. The model's own type already says every field, so nothing is declared for the form.

The app's own Mailboat makes the schema and reads the edit, since only its process has the type. Numbers cross as strings:
a browser would round a `long` or drop a `decimal`'s last zero. A model that wouldn't come back from JSON whole isn't
editable and says why, rather than rendering with something missing: that covers what JSON leaves out (`[JsonIgnore]`, a
subclass's own properties) and a number in a `JsonElement`, which has no type to cross as.
