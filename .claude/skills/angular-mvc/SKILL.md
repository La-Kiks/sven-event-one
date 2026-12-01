---
name: angular-mvc
description: Conventions for the sven-event-one Angular 19 front-end (ui/). Use when creating or changing components, pages, routes, guards, services or runtime config.
---

- Standalone components, no NgModules. Shared building blocks in `components/ui/*`, route-level components in `pages/*`.
- Role-gated routes use `AuthGuard` with `data: { role: 'Admin' | 'User' }`. A logged-in user with the wrong role is sent to their own home (`/teams` or `/mon-equipe`), not `/login`, to avoid a redirect loop.
- The JWT lives in **sessionStorage**, not localStorage; no refresh flow. `AuthInterceptor` logs out on any 401.
- Runtime config (`apiUrl`, `stripePublishableKey`, `EVENT_DATE_LABEL`) is injected at container start into `env.js` (`ui/public/env.template.js` + `envsubst`). App code reads `app/core/runtime-env.ts`. To change a value per environment, edit `.env`, not `environment.ts`, and don't rebuild.
- No runnable front-end tests (the `*.spec.ts` are CLI boilerplate). Check changes manually with `docs/manual-testing-guide.md`.
- UI copy and route names are in French.

<!-- Add a rule here each time a review comment repeats itself. -->
