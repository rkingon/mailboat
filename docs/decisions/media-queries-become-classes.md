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

Two media queries that hold at once are settled as the cascade would: where both set one property of an element, the
stronger rule's class is in a later block, even if that writes a query twice. One approximation: a value is worked out
under one query at a time, so a rule in one query doesn't see a variable that another changes.
