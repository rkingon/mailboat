---
status: declined
release: 0.1.0
from: the design
---

# Tailwind's classes

Declined for now: the CSS is the project's own.

**Why:** its output rests on what MAIL002 refuses (`oklch`, `calc`, `@layer`, `@property`, nested rules), so carrying it
means a compiler of its own and a Node or a standalone binary in the build. Utility classes an app wants are a few lines
of `emails.css`.
