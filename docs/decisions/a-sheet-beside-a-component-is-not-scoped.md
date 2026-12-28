---
status: built
release: 0.1.0
from: the design
---

# `Card.razor.css` comes with `Card`, and is not isolated to it

Built: a component's sheet is part of an email when the component was created in its render. Its rules then reach the
whole email. Blazor's own CSS isolation is off in a templates project.

**Why:** Blazor isolates by an attribute on the elements a component writes itself. A `<Section class="card">` in it is
another component's element, so the attribute never reaches it, and with email nearly everything is a primitive. What
isolation is wanted for, a component that brings its CSS and only when used, holds without it. MAIL001 refuses the
dependency that would break: a class only another component's sheet has.
