# 9. Delivery: CI on the real images, and a public demo that sleeps

Date: 2026-12-18 · Status: accepted

## Context

Phase 7 makes MillPulse something people can try, not only read about. It needed three things:

- continuous integration that runs every test on each change, including the full system in a real browser;
- container images, so it runs anywhere with one command;
- a public demo on Azure that a visitor can open from the README.

The constraints:

- **No Docker on the development machine.** Decision record 3 kept local development free of Docker, and that
  stays.
- **Cost.** A demo that runs all the time pays for idle machines every hour.
- **Exposure.** Anyone on the internet can sign in to the public demo as a manager.

## Decision

**Images built by the .NET SDK, without Dockerfiles.** `dotnet publish -t:PublishContainer` builds the API,
broker and simulator images. It needs no Docker on Windows; locally it can write an image archive instead.
The images:

- use Ubuntu "chiseled" bases, which have no shell or package manager and run as a non-root user;
- use the "extra" variant of those bases, which adds the time-zone data that plant time (Asia/Kolkata) needs;
- are 70 to 80 MB each, compressed.

A published API carries the Angular build in `wwwroot` and serves it, so the page, the API and the SignalR hub
share one origin. The session cookie stays `SameSite=Strict` and nothing needs CORS.

**The page is locked down.** The API sends a content security policy with the page:

- scripts only from the site itself, and no inline scripts;
- styles may be inline, because Angular adds component styles while it runs;
- connections only to the same origin;
- no framing by other sites.

Angular's critical-CSS step added the only inline script, to load a 0.9 kB stylesheet late, so that step is
off. Every response also forbids content-type guessing and framing. Bundles, whose names carry a hash of their
content, are cached for a year; everything else is checked on each visit.

**CI tests the images it publishes.** One GitHub Actions workflow runs on every push and pull request:

1. The .NET tests, with PostgreSQL 18 as a service container.
2. The Angular tests and production build.
3. A compile and lint of the Azure templates.
4. When those pass, the image builds. CI starts them with the same `compose.yaml` that anyone can run, and
   runs Playwright end-to-end tests in Chromium against them. The tests cover sign-in, the live floor over
   MQTT and SignalR, roles, a work order passed between two people in two browsers, the audit log, and the
   operator page on a phone in Tamil.
5. On `main`, CI pushes those exact images to GitHub's container registry, tagged `sha-<commit>` and `latest`.

**One container app, asleep when nobody is looking.** The demo runs on Azure Container Apps as one app of three
containers: the API, the broker and the simulator. They share localhost, so they start, run and stop together.
It scales to zero five minutes after the last request and starts again on the next one. While it is asleep
nothing runs, so the floor simply pauses. Earlier phases built for exactly this: machines show as offline until
their first reading, and a new leader picks up where the last one stopped. The first page after a sleep takes
longer while the containers start. At most one replica runs, so there is one leader without an election to
win.

**What it costs** (Azure's price list, Central India, December 2026):

| Part | Price | A month |
|---|---|---|
| Container app while awake: 1 vCPU and 2 GiB | $0.000024 per vCPU-second, $0.000003 per GiB-second | First 50 awake hours free (Azure's monthly allowance), then about $0.11 an hour |
| PostgreSQL, Burstable B1ms, 32 GB | $0.0245 an hour, $0.131 per GB-month | About $22 |
| Logs | Capped at 0.1 GB a day | Inside the 5 GB free each month |

Running the containers around the clock would add about $55 a month. A new Azure free account may cover the
database for its first year.

**Infrastructure as code with `azd`.** `azure.yaml` and the Bicep in `infra/` describe the environment:
`azd up` creates it, and `azd down` deletes it. Nothing is built during deployment: the container app pulls the
images CI already tested, by tag (`MILLPULSE_IMAGE_TAG`).

**Secrets.** The database password and the gateway key are generated at each deployment and kept as container
app secrets. They never appear in the repository or in azd's parameter file.

**Behind the proxy.** Azure's ingress ends TLS. With `Proxy:TrustForwardedHeaders` on, the app believes the
proxy's `X-Forwarded-Proto` and `X-Forwarded-For` headers. This does two things:

- the session cookie gets its `Secure` flag (the gap decision record 8 left open) and HSTS is sent;
- rate limits count each visitor's own address rather than the proxy's.

It is off by default, because an app that clients can reach directly would believe whatever they put in those
headers. A test checks both cases.

**A public demo has its own rules.** With `Auth:PublicDemo` on, demo sessions can do everything their role
allows, with two exceptions:

- They cannot change accounts. The users page shows the accounts but offers no changes. Otherwise anyone could
  create a manager with a password of their own.
- They cannot write text that other visitors would see. A work order they raise is called "Check RA-07", and
  completion notes are not kept.

Real accounts are not limited. The API enforces both rules, and the pages simply do not offer what would be
refused.

**Health checks answer everywhere.** The platform probes `/alive` to see whether the app has started and is
still running, and `/health` to see whether it is ready (database reached, broker connected). Both answer one
word, with no details, in every environment.

## Consequences

- Anyone can run the whole system with `docker compose up`, or try it in a browser, without installing .NET or
  Node.
- The demo's history has gaps where it slept, and the first visit after a quiet spell waits for the containers
  to start. Shift reports and replays show the gaps as offline time, as they would for a real outage.
- The images run only after CI has tested them, so the demo and `compose.yaml` run what CI tested.
- CI can only build images on GitHub's runners. Locally, the image build is checked by writing archives.
- Not done:
  - PostgreSQL is reached over the internet, from Azure services only, with a password and TLS. A private
    network and Entra ID sign-in through a managed identity would remove the password, at the cost of a bigger
    environment.
  - There is no budget alert, because it needs an email address to send to. Set one in the Azure portal after
    deploying.
  - The demo uses the default `*.azurecontainerapps.io` address rather than a custom domain.
