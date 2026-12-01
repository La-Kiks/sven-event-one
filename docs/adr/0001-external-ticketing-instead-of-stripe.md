# 1. External ticketing (Yurplan) instead of the built-in Stripe checkout

Status: accepted

## Context

The app ships a working Stripe integration (checkout session, `checkout.session.completed` webhook marking a team as paid, `/payment-success` and `/payment-cancel` pages). The client did not want to set up a Stripe account.

## Decision

Payment happens on an external Yurplan ticketing link, hardcoded in `inscription-form.component.ts`. Nothing in the live registration flow calls `create-checkout-session`. The Stripe code stays in place and working, marked "LEGACY / UNUSED IN PRODUCTION", as a fallback if Yurplan is ever dropped.

## Consequences

- Payment status is not set automatically; the admin marks teams as paid.
- Stripe code must keep compiling and passing tests, but new features should not build on it.
- Read the legacy comments before touching Stripe files.
