---
status: built
release: 0.1.0
from: the design
---

# Templates live in a Razor class library, and its build reaches no further

Built: MAIL009 refuses a template in a Web SDK project, and the package's props and targets are in `build/`, never
`buildTransitive/`.

**Why:** a templates project turns Blazor's CSS isolation off and reads every `.css` as an email's. A site needs the
opposite, of the same file names. Flowing the build to whoever references the templates would break its pages.
