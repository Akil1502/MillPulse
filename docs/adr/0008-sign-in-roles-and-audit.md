# 8. Sign-in with roles, permissions from one table, and an audit trail

Date: 2026-12-18 · Status: accepted

## Context

Until phase 6, anyone who could reach MillPulse could acknowledge alerts, confirm stop reasons, complete work
orders and run the demo scenarios. A mill has people with different jobs: operators on the floor, fitters and
electricians, shift supervisors and managers. Each may do different things, and when something goes wrong
someone asks who did what. The design also had to fit what was already built:

- several API instances behind a load balancer;
- a SignalR hub that browsers connect to directly over WebSockets;
- an operator page used on phones, in Tamil or English;
- a public demo that visitors should be able to try without an account.

## Decision

**ASP.NET Core Identity, with a session cookie.** Accounts are stored in PostgreSQL. Passwords are hashed
with PBKDF2, and an account locks for five minutes after five wrong passwords. The session is a cookie that is:

- **HttpOnly**, so page scripts cannot read it, unlike a token kept in the browser;
- **SameSite=Strict**, so the browser does not send it on requests started by another site, which rules out
  cross-site request forgery without separate tokens;
- **a session cookie**, which ends when the browser closes and lasts at most 12 hours (a shift and some
  overlap).

The browser sends it with REST calls and with the hub's WebSocket handshake alike, so the hub needs nothing
extra. There is no sign-up: managers create accounts.

**Secure by default.** A fallback policy requires a signed-in user on every endpoint that does not say
otherwise. Only four endpoints are open: the sign-in config, sign-in, demo sign-in and sign-out. A test lists
every endpoint and fails if any other is open.

**Permissions come from one table.** Each user has one role. `MillPulse.Core.Users.Permissions` maps roles to
permissions:

| Permission | Operator | Maintenance | Supervisor | Manager |
|---|:-:|:-:|:-:|:-:|
| See the floor, reports, replays and maintenance | ✓ | ✓ | ✓ | ✓ |
| Confirm stop reasons | ✓ | | ✓ | ✓ |
| Acknowledge and escalate alerts, raise work orders | ✓ | ✓ | ✓ | ✓ |
| Start and complete work orders | | ✓ | ✓ | ✓ |
| Run demo scenarios | | | ✓ | ✓ |
| See the audit log | | | ✓ | ✓ |
| Manage accounts; see diagnostics | | | | ✓ |

The API builds one authorization policy per permission from this table. `/api/auth/me` also sends the user's
permissions to the browser, which shows only the actions they may take. The API checks every request anyway.

**Changes take effect within a minute.** Changing someone's role or deactivating them changes their security
stamp, and every session checks its stamp at least once a minute. So a fitter who leaves loses access the same
minute, not when their cookie expires. Accounts are deactivated, never deleted, so the audit trail always has a
name to show.

**Cookies work on every instance.** The keys that protect the cookie are stored in PostgreSQL. A cookie issued
by one instance works on all the others. The first key is created at startup under the start-up lock, so
instances starting together cannot each make their own key and reject each other's cookies. The load test
signs in once on one instance and connects its dashboards to both.

**The simulator is a service, not a person.** It reads the machine list with a shared key in the
`X-Gateway-Key` header, compared in constant time. The AppHost makes a new random key on every run.

**An audit trail, written with the change it records.** Each action adds an audit entry to the same
database transaction as the change itself, so the log and the data never disagree. Entries are never edited.
The log records:

- sign-ins: successful, refused (for existing accounts only) and sign-outs;
- scenario runs;
- stop reasons confirmed;
- alerts acknowledged, escalated, and escalated by themselves;
- work orders raised, started and completed;
- account changes.

Alerts, work orders and stops also record who acted, and the pages show it, for example "Acknowledged by
Kavitha".

**No hints to an attacker.** Unknown usernames, wrong passwords, locked accounts and deactivated accounts all
get the same message. An unknown username still checks a dummy password hash, so it takes as long to refuse as
a wrong password. Sign-in is limited to 10 attempts a minute per address, on top of the per-account lockout. The
return address after signing in must be a path inside the app.

**Demo accounts for the public demo.** With `Auth:Demo` on, one account per role is seeded: Kavitha, Murugan,
Senthil and Lakshmi. The sign-in page signs in as any of them with one click. Their passwords are random and
never shown, they cannot sign in with a password, and nobody can change or deactivate them. For a real
deployment, `Auth:Demo` stays off and `Auth:Bootstrap` creates the first manager.

**Compression stays on.** Decision record 6 asked for this to be checked once sign-in arrived. Compressing
HTTPS responses can leak a secret that sits in a response body next to text an attacker controls (BREACH). The
session travels in a cookie header, which is not compressed, and no response body carries a token, so there is
nothing to leak.

## Consequences

- A visitor to the demo picks a role and sees the app as that person would: an operator gets no scenario
  controls, and maintenance staff cannot confirm stop reasons.
- Every API test signs in. The test host signs a request in as the demo account of the role named in a header,
  and a separate set of tests covers the real cookie flow.
- Not done yet:
  - The cookie's Secure flag follows the request's scheme. Behind a TLS-terminating proxy the app must trust
    forwarded headers, or the flag would not be set. Done in phase 7: see decision record 9.
  - Users cannot change their own password; a manager sets it.
  - An open hub connection outlives a deactivation until it reconnects. Its data is read-only.
  - The MQTT broker has no authentication. In a plant it would sit on the machine network with its own
    credentials.
