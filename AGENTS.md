# Working on Mailboat

[README.md](README.md) has what it is; [docs/contributing.md](docs/contributing.md) how to build, test and change it;
[docs/decisions](docs/decisions) why it's this way.

- It renders. It never sends, and references nothing of Levee's or any other app framework's.
- People author with CSS. A feature that needs a style as a C# parameter is the wrong shape.
- A rule belongs here only if leaving it out lets an email that breaks compile. What only looks plainer in a client isn't
  a rule. What the build can't see is a finding of the render, which `dev`, `check` and snapshots report.
- A message is the instructions: what's wrong, then `Fix:` and the shape to write. Its section in `docs/rules.md` has why.
- Every rule has a test that proves it fires and one that proves it doesn't.
- The CSS the build accepts is the CSS a render reads: `src/Shared/Css.cs` is compiled into both.
- `src/Shared/PreviewProtocol.cs` is spoken between two releases of Mailboat. A change an earlier side can't read moves its
  version.
- Internal by default, and public API is tracked. All packages ship in lockstep.
- A decision, built or declined, is a file in `docs/decisions` with its reason, `release: next` until a release stamps it.
- Every change adds its notes as `.keybump/<slug>.md`, never an edit to `CHANGELOG.md`.
- Comments say why, never what.
