---
status: built
release: 0.1.0
from: the design
---

# `dev` builds the project and renders in a process per build

Built: a change runs `dotnet build`, and a new worker loads its output; the last one ends once the next answers.

**Why:** `dotnet watch`'s hot reload applies some edits and asks for a restart on others, and a new `.css` file is among
the others. A collectible load context leaks whatever a template's statics hold. A process per build has neither, and an
incremental build of a templates project takes about a second. The worker runs the project's own Mailboat, over a versioned
line protocol, so what's previewed is what's sent.
