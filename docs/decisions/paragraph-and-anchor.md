---
status: built
release: 0.1.0
from: the design
---

# `<Paragraph>` and `<Anchor>`, not `<Text>` and `<Link>`

Built under those names.

**Why:** Razor takes `<Text>` directly inside `@if` as its own `<text>` and drops the element with its class, silently, and
`<Link>` as HTML's `link`, which has no content.
