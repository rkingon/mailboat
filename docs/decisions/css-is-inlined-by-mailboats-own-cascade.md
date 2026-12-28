---
status: built
release: 0.1.0
from: the design
---

# Inline CSS with a cascade of our own, over AngleSharp, not PreMailer.Net

Built: `src/Shared/Css.cs` reads a sheet, `Rendering/Cascade.cs` decides what each element carries, and AngleSharp parses
the HTML and matches selectors.

**Why:** PreMailer.Net resolves no `var()`, so neither themes nor dark mode through variables would work, and it drops
nothing it can't inline into a form a client reads. The build's rules also need to read the same CSS the render does: one
source compiled into both means a sheet the build accepts is a sheet a send can inline.
