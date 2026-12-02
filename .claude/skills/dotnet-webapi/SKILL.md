---
name: dotnet-webapi
description: Conventions for the sven-event-one ASP.NET Core backend (backend/SportsReservationAPI) and its tests. Use when changing controllers, services, models, migrations, auth, mail, rate limiting or backend tests.
---

## Running

- Docker Compose only. The one allowed command is the test suite: `docker compose run --rm --build tests` (keep `--build`: the image copies source at build time). One class: append `--filter "FullyQualifiedName~PasswordResetTests"`.
- UI and API ports bind to `127.0.0.1` only (Caddy is in front in prod). Never publish the API on all interfaces: `X-Forwarded-For` could then be forged to bypass the per-IP password-reset limit.

## Code

- Controllers are thin; business logic lives in `Services/*Service.cs`, registered as scoped. Singleton only for stateless or process-wide services: the in-memory rate limiters and `UnsubscribeLinkService` (the HMAC signer).
- Every new endpoint picks a role: `[Authorize(Roles = UserRoles.Admin)]`, `[Authorize(Roles = UserRoles.User)]`, or public with an explicit `[AllowAnonymous]`. Never a bare `[Authorize]`. There is no fallback policy, so a missing attribute silently means public.
- Participant endpoints resolve the team from the JWT (`NameIdentifier` → `User.TeamId`). Never trust a team id sent by the client.
- "Participant 1" of an existing team is `team.Participant1()` (lowest player `Id`; needs `Players` included). Never `Players[0]`: EF list order isn't stable.
- The registration cap is the `MaxTeams` constant in `TeamsController`, not config.
- A GET must never write (mail scanners prefetch links): that is why unsubscribe is a confirm-button POST.
- Mailing "next editions": exclude an address if ANY of its player rows has `AcceptMails = false` (unsubscribe clears all rows, the mon-equipe checkbox only re-subscribes participant 1's row).
- Error contract: every error body is `{ error: "<French message>" }`. Validation failures get that shape centrally from `ValidationErrorResponse` (the `InvalidModelStateResponseFactory`), so write FluentValidation messages in French with `.WithMessage(...)` and let auto-validation reject the request: actions never check `ModelState.IsValid`.
- Mail config is deliberately not validated at startup: activation mail is best-effort and must never block registration.
- The login rate limiter is per-username on purpose (per-IP would lock out the shared test suite). In-memory: `docker compose restart backend` clears an admin lockout.
- Stripe code is legacy, see `docs/adr/0001-external-ticketing-instead-of-stripe.md`.

## Migrations

Hand-written (nobody runs `dotnet ef`). When adding one, update the migration `.cs` + `.Designer.cs` pair **and** `Migrations/ReservationContextModelSnapshot.cs` together, using existing files as a template. They apply automatically on startup.

## Tests

- Test-first for backend changes: failing test, see it fail for the expected reason, implement, run the full suite.
- xUnit integration tests share one `[Collection("Api")]` fixture and one ephemeral DB that is never reset between tests: don't assume empty tables or exact counts.
- Budgets shared across the whole suite: at most 5 calls to `/api/auth/forgot-password`, and teams registered well under `MaxTeams = 52` (reuse a team per test; loop bad inputs inside one `[Fact]` rather than a `[Theory]` that registers a team per case).
- A test that must exhaust a singleton rate limiter builds its own host inside the test (`IsolatedRateLimitWebApplicationFactory`, or a `CustomWebApplicationFactory` subclass swapping the limiter): same database, fresh singletons.

<!-- Add a rule here each time a review comment repeats itself. -->
