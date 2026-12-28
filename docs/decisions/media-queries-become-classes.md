---
status: built
release: 0.1.0
from: the design
---

# What can't be inlined is written as generated classes, per element

Built: for each media query and state, each element's difference from how it looks without them is one generated class
(`.m1`), shared by elements that differ alike. The author's own classes are gone from the markup.

**Why:** a rule copied to the head as written would need `!important` to beat the inlined style, and then beats rules the
cascade says are stronger. Computing the winner per element keeps the author's specificity. A value equal to the base is
still written, so a narrower query can undo a wider one.

One approximation: two media queries that hold at once are settled by source order, not specificity, since which hold
together isn't known until the email is open.
