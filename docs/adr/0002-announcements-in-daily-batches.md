# 2. Announcements sent in daily batches instead of a bigger mail plan

Status: proposed

## Context

The app sends mail through Mailgun on a plan limited to about 100 emails a day (1000 a month), and the client will not upgrade it. An announcement such as the postponed event's new date goes to every participant: up to 104 addresses for 52 teams, plus the activation link that participant 1 of each pending team still needs. Sign-ups and password resets share the same daily limit.

## Decision

An announcement is stored once, its text locked after the first send, and emailed in announcement batches of teams (20 by default, in registration order): the first batch when the admin starts it, then one every 24 hours, run by the backend on a schedule saved in the database. Delivery is recorded per email address, so failed addresses are retried first in the next batch and nobody gets the same announcement twice. Participant 1 of a pending account gets one combined email, the announcement plus their activation link, to save one email per team. This replaces the one-click "send to everyone" announcement.

## Considered options

- **Upgrade the Mailgun plan for the month and send everything at once.** Simplest, no code change; rejected by the client on cost.
- **Admin clicks "send next batch" each day.** Less code, but relies on the admin remembering; the client preferred an automatic daily send with pause and resume.
- **Separate announcement and activation emails.** Reuses existing templates, but costs one more email per pending team.

## Consequences

- An announcement takes several days to reach everyone; organisers must plan sends ahead of any deadline.
- The backend runs a scheduled job, so a restart must catch up a late batch without sending two batches in one day.
- Only one announcement can be in progress at a time.
- If the mail plan is ever raised, the batch size can be set high enough to send in one go; the batching itself stays.
