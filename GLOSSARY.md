# Sven Event One

Registration and team management for a two-person team sports event aimed at uniformed services. Teams register online, pay on an external ticketing site, and each team gets one account to manage its registration; organisers administer teams and email participants.

## Language

### Registration

**Team**:
A registration for the event: a name, a version, an administration and exactly two participants. Its category is derived from its participants.
_Avoid_: Reservation, entry

**Participant**:
One of the two people registered in a team, with their contact details, category and mail opt-in. The client's word, used in the UI; the code calls the entity `Player`.
_Avoid_: Player (outside the code), member, competitor

**Participant 1**:
The team's first-registered participant (the earliest-created player record). Their email is the team's login, so it cannot be changed from the team page once the account exists.
_Avoid_: Captain, team leader, "first participant in the list"

**Category**:
For a participant, `man`, `woman` or `mixt`: the category they choose to compete in, so a single participant may choose « Mixte ». For a team, derived from its two participants: their shared category if they match, otherwise `mixt`.
_Avoid_: Gender, division

**Version**:
The race format a team signs up for: `short` ("Courte") or `long` ("Longue"). The short version has lighter targets at each stage (less running, less weight); the exact targets are set on the day of the event.
_Avoid_: Format, distance, course

**Administration**:
The uniformed service a team belongs to: gendarmerie, militaire, penitancier, police municipale, police nationale, pompier, or `none` ("Autre").
_Avoid_: Service, corps, organisation

**Team cap**:
The maximum number of teams that can register (52). Every registered team counts, paid or not; once reached, registration is closed.
_Avoid_: Quota, max teams, capacity

### Payment

**External ticketing**:
Payment for a registration happens on Yurplan, the partner ticketing site, not in the app (ADR 0001). The app never learns about the payment by itself.
_Avoid_: Checkout, Stripe payment

**Paid**:
A team's payment status, set by hand by an admin after checking the external ticketing.
_Avoid_: Confirmed, validated

**Refund**:
Giving a paid team its money back when it withdraws, at the request of the participant who paid. The admin checks each request with the organising association, which pays back by bank transfer; the team is then deleted. Handled case by case, outside the app, with no deadline.
_Avoid_: Reimbursement, cancellation

### Accounts

**Account**:
The single login of a team, identified by participant 1's email. An account is **pending** until it is activated, then **activated**.
_Avoid_: User (except for the role name in code), profile, login

**Admin**:
An organiser's account, not tied to any team, which manages all teams, payment status, account activation and announcements.
_Avoid_: Organiser account, staff, superuser

**Account activation**:
Participant 1 proves they own the login email by following an activation link and choosing a password; this also logs them in.
_Avoid_: Verification, confirmation, sign-up

**Activation link**:
A single-use link carrying a verification token, valid for 7 days, that leads to the page where the account password is set. Used both for account activation and for password reset.
_Avoid_: Magic link, confirmation link

**Verification token**:
The secret in an activation link. Issuing a new one invalidates the previous one; using it consumes it.
_Avoid_: Activation code, reset token

**Password reset**:
Self-service request that emails a fresh activation link to an account's login email, so the participant can set a new password.
_Avoid_: Password recovery, forgot-password token

**Bulk activation**:
An admin action that sends an activation link to every team without an activated account, creating the account first for teams that have none.
_Avoid_: Mass invite, backfill

### Mailing

**Announcement**:
A message an admin composes once and emails, in announcement batches, to every distinct participant email address of the teams registered when it starts, for news about the current event (such as a new date). Unless the admin opts out, participant 1 of a team whose account is pending gets their activation link in the same email. Every announcement carries an unsubscribe link. Only one announcement is in progress at a time; the admin can pause, resume or cancel it, and its text cannot change once the first batch is sent.
_Avoid_: Newsletter, broadcast, campaign

**Announcement batch**:
The group of teams an announcement reaches on one day, taken in registration order. The first batch goes out when the admin starts the announcement, then one batch every 24 hours; emails that failed are retried first in the next batch. Batches exist to stay under the mail provider's daily sending limit.
_Avoid_: Wave, chunk, round

**Mail opt-in**:
A participant's consent to receive emails about future editions of the event, given at registration. Participant 1 can change their own from the team page; any participant can withdraw it with an unsubscribe link.
_Avoid_: Newsletter subscription, marketing consent

**Unsubscribe link**:
A signed link, specific to one email address, that withdraws the mail opt-in of every participant using that address after the participant confirms on the page it opens.
_Avoid_: Opt-out link

## Flagged ambiguities

- **Activation link vs password reset**: both use the same verification token and the same page, so the "activation link" also serves resets. A password reset requested for a pending account works as a new activation link.
- **Announcements ignore the mail opt-in (by design)**: they are service messages about the current registration and go to every participant; the unsubscribe link they carry only withdraws consent for future editions, as the unsubscribe page and privacy policy say. Decided in `docs/superpowers/specs/2026-11-25-unsubscribe-design.md`. Listed here because the link's placement can surprise a reader.
- **Mail opt-in has no consumer in the app**: nothing in the app sends future-edition emails yet; the opt-in is only stored and shown.
