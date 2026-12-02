# Manual testing guide

Walks through the full participant lifecycle against the running dev stack (`docker compose up --build`). Assumes `.env` has `ENVIRONMENT=Development` and `ADMIN_USERNAME`/`ADMIN_PASSWORD` set (the admin account is auto-seeded on startup — see `CLAUDE.md`).

## 1. Register a team

1. Open `http://localhost:<UI_PORT>/inscription` and fill in the 3-step form for two players.
2. On step 3, confirm there are two separate consent checkboxes: "J'ai pris connaissance de la politique de confidentialité" (required — the form won't advance without it; its link opens `/politique-de-confidentialite` in a new tab) and "Nous souhaitons (les deux participants) recevoir des emails pour les prochaines éditions" (optional, unchecked by default). Leave the optional one unchecked.
3. Submit. Expect a success modal mentioning an activation email.

## 2. Check the privacy policy page and the consent split

1. From `/`, scroll to the footer and click "Politique de confidentialité". Expect to land on `/politique-de-confidentialite` with both the "Mentions légales" and "Politique de confidentialité" sections, showing the correct contact details (Sven Barberat, svenbarberat@orange.fr, 06 48 73 50 15).
2. Query the database and confirm `AcceptMails` is `0`/`false` for both players of the team registered in step 1 (left the optional box unchecked):

```bash
MSYS_NO_PATHCONV=1 docker exec sports-reservation-db /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P '<your DB_PASSWORD from .env>' -d SportsReservationDB -C \
  -Q "SELECT FirstName, LastName, AcceptMails FROM Players ORDER BY Id DESC"
```

3. Register a second team, this time checking "Nous souhaitons (les deux participants) recevoir des emails pour les prochaines éditions". Re-run the query above and confirm `AcceptMails` is `1`/`true` for both of that team's players.

## 3. Find the activation link

If `MAILGUN_API_KEY`/`MAILGUN_DOMAIN` are set in `.env` and the participant's email is an authorized recipient on your Mailgun sandbox, check that inbox directly and skip to step 4.

Otherwise, fetch the token from the database:

```bash
MSYS_NO_PATHCONV=1 docker exec sports-reservation-db /opt/mssql-tools18/bin/sqlcmd \
  -S localhost -U sa -P '<your DB_PASSWORD from .env>' -d SportsReservationDB -C \
  -Q "SELECT Username, VerificationToken FROM Users WHERE VerificationToken IS NOT NULL"
```

Build the URL yourself: `http://localhost:<UI_PORT>/activer-compte?token=<VerificationToken>`.

## 4. Activate

1. Open the URL from step 3.
2. Set a password (8+ characters) and submit.
3. Expect a redirect to `/mon-equipe` showing the team you just registered.

## 5. Reset a forgotten password

1. Log out, go to `/login`, click "Mot de passe oublié ?".
2. Submit the email from step 1. Expect the same generic confirmation message every time, whether or not the email exists.
3. Fetch the new `VerificationToken` from the DB (same query as step 3), open `/activer-compte?token=<token>`, set a new password.
4. Log in with the new password. Confirm the old password no longer works.

## 6. Edit your team

1. Change a field (e.g. team name, a player's category).
2. Save. Expect a success message and the change to persist on refresh.
3. Confirm the payment status badge is present but not clickable (participants can't toggle it).

## 7. Check the admin view

1. Log out (top bar).
2. Log in at `/login` with your `ADMIN_USERNAME`/`ADMIN_PASSWORD`.
3. Expect a redirect to `/teams` (not `/mon-equipe`).
4. Find the team from step 1, open its detail panel, confirm your step 6 edit is reflected and the account shows as "Activé".
5. Toggle the payment badge, confirm it updates.

## 8. Confirm role gating

1. While still logged in as admin, navigate directly to `/mon-equipe`. Expect a redirect back to `/teams` (not `/login` — wrong role, not logged out).
2. Log out, log back in with the participant credentials from step 4.
3. Navigate directly to `/teams`. Expect a redirect back to `/mon-equipe`.

## 9. Send an announcement

1. Log in as admin, click **Annonce** in the top bar.
2. Fill **Objet** and **Message** (two paragraphs separated by a blank line, plus a `https://` link).
3. **Envoyer un test** to your own address. Check the email: "Bonjour," greeting, two paragraphs, a clickable link, the "Vous recevez cet email…" footer. With **Inclure le lien d'activation pour les comptes en attente** ticked (the default), a sample block « Activez le compte de votre équipe » with an « Activer mon compte » link comes before the footer; the link opens `/activer-compte` without a token and activates nothing. Untick it and send another test: no block. With Mailgun unconfigured, a red error shows instead.
4. Change **Équipes par lot** (default 20): the line below updates the teams, distinct addresses, batches and days, and with the activation link ticked, the number of teams with a pending account. 0 or 101 shows an error and disables the start button.
5. **Démarrer l'annonce**: the confirm box shows teams, addresses and days, and whether the activation link is included (with the number of pending accounts). In dev only (seeded `@example.com` players), use a small batch size, confirm, and check that the page switches to the progress view: "En cours d'envoi" badge, "Lot 1 sur n", teams reached out of the total, "Lien d'activation : Inclus" or "Non inclus", "Prochain lot le …" 24 hours after the first batch (Paris time), start time, failed addresses, and the locked text. Reload: the progress view stays.
6. **Mettre en pause**: the badge reads "En pause", the next-batch line says no batch goes out during the pause, and the button becomes **Reprendre l'envoi**. **Reprendre l'envoi**: back to "En cours d'envoi" with the same next send time (or "dans la minute" if it is already past).
7. **Annuler l'annonce** shows a red confirm box with the number of teams not yet reached. **Continuer l'envoi** closes it and changes nothing. **Confirmer l'annulation**: the composer comes back, with a "Dernière annonce" summary (badge "Annulée", teams reached, failed addresses) above it; a new announcement can be started. The summary also shows (badge "Terminée") once every team has been reached.
   Participant 1 of a team with a pending account gets one email: the announcement, then « Activez le compte de votre équipe » with its activation link (a new link: the previous one stops working), then the unsubscribe footer. Participant 2 and activated accounts get the plain announcement.
8. The next batches are sent by the backend about every minute once 24 hours have passed since the last one (`AnnouncementScheduler`); there is nothing to click. To see one in dev without waiting, set `LastBatchAt` back by a day in the dev database (`UPDATE Announcements SET LastBatchAt = DATEADD(day, -1, LastBatchAt) WHERE Status = 'Sending'`) and reload the page a minute later: "Lot 2 sur n".
9. As a participant, open `/annonce`: you're sent to `/mon-equipe`.

## 10. Login lockout and event date

1. Log in 10 times with a wrong password for one participant account, then with the right one: the banner says "Trop de tentatives de connexion. Réessayez dans 15 minutes."
2. With `EVENT_DATE_LABEL` unset, the landing hero, landing sign-up section, `/mon-equipe` and the 404 page show "Date à confirmer". Set it in `.env`, run `docker compose up -d frontend`, reload: the new text shows in all four places.
3. If the admin is locked out, run `docker compose restart backend` to clear the in-memory counter (and use a non-guessable `ADMIN_USERNAME` in prod).

## 11. Unsubscribe link

1. Send a test announcement from `/annonce` to your own address (needs Mailgun configured). Below the footer, the email contains "Vous ne souhaitez plus recevoir d'emails sur nos prochaines éditions ?" and a "Se désabonner" link.
2. Open the link. The page shows your address under "Se désabonner". Re-run the `sqlcmd` query from section 2: `AcceptMails` is unchanged (nothing is sent before the click).
3. Click **Confirmer le désabonnement**. The page shows "C'est noté" and the success text; re-run the query: `AcceptMails = 0` for every row with that address.
4. Reopen the same link and confirm again: still the success page (idempotent).
5. Change one character of `sig` in the URL and confirm: a red banner shows the invalid-link message with the organizer email link, and the button is gone.
6. Remove `sig` (or `email`) from the URL: the "Lien invalide" card shows.
7. Register a player with the email `a+b@example.com` (needs Mailgun to receive the link, or build it with the signature of the normalized address), open their unsubscribe link and confirm: it works and only that address's rows change.
8. `/mon-equipe`: the email opt-in checkbox is shown for participant 1 only. Unchecking it and saving sets participant 1's `AcceptMails = 0`; participant 2's row is untouched.
