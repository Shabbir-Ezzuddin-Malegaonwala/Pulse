# Pulse

This project is an MVP website availability monitoring system built for an evaluation exercise.
The implementation intentionally focuses on clear operational behaviour and maintainable
architecture rather than production-scale optimizations. Historical reporting is demonstrated
using clearly identified seed data; all monitoring activity after application startup is live.

## What it does

Pulse watches HTTP endpoints and TCP ports on a fixed schedule and records every probe result.
A failure only becomes an outage once it repeats often enough to cross the check's confirmation
threshold, so a single blip does not page anyone. When an outage opens or closes, everyone in
the owning organisation is emailed. The dashboard answers one question first - do you need to
worry right now - and each check has a detail page with duration-based uptime, its outage
history and its recent observations. Every organisation is a tenant, and a tenant can only ever
see its own data.

## Running it

Prerequisites: Docker and the .NET 10 SDK. Nothing else is needed - no SMTP server, no cloud
account, no seed script.

```
docker compose up -d
dotnet run --project src/Pulse.Web
```

Then open http://localhost:5080.

The database schema is migrated and the demo tenant is seeded automatically on startup in
Development.

## The two doors

- **http://localhost:5080/demo** - a read-only public demo. It monitors this application's own
  endpoints under `/demo/*`, which fail on a fixed schedule (`/demo/flaky` fails on even UTC
  minutes), so the failure story reproduces on every visit instead of waiting for the public
  internet to break. Its history is seeded and labelled as such.
- **http://localhost:5080/Identity/Account/Register** - register your own organisation. You get
  an empty tenant, and everything you add from there is live monitoring of your own targets.

## Verifying alerting without SMTP

Alert email is delivered by one of two senders, chosen once at startup from configuration and
logged so it is never a mystery which one ran:

```
info: Pulse.Web[0] Alerts are delivered by FileEmailSender.
```

When `Email:Host` is not set - the default - `FileEmailSender` writes each message as a `.eml`
file into `src/Pulse.Web/App_Data/sent-mail` and logs the path. A reviewer can clone the
repository and watch alerting work end to end without being given SMTP credentials, and the
message on disk is the same message SMTP would have carried.

To switch to real delivery, set the SMTP settings in `appsettings.json`. No code changes:

```json
"Email": {
  "Host": "smtp.example.com",
  "Port": 587,
  "EnableSsl": true,
  "User": "pulse",
  "Password": "secret",
  "FromAddress": "pulse@example.com",
  "BaseUrl": "https://pulse.example.com"
}
```

`BaseUrl` is used only to build the link back to the check inside the message.

## Architecture

```
  Controllers / Razor views        parse input, render decided state
            |
  Services                         every decision lives here
  (Management, Dashboard, Checking, Notifications)
            |
  EF Core + tenant query filter    fail-closed isolation on every read
            |
  PostgreSQL 18
```

```
  CheckSchedulerService --> ICheckRunner --> ICheckProbe          performs the network operation
                                         -> ICheckStateMachine   turns an outcome into a transition
                                         -> IObservationRecorder appends to history
                                         -> IIncidentService     opens and closes outages
                                         -> INotificationService emails the tenant's users
                                                                 through IEmailSender
```

The scheduler decides only *when* a check runs; it does not know how one is executed or what
results from it. That is why the check detail page's "Run now" button can call `ICheckRunner`
directly with the current instant as its slot, reusing the whole execution path without
duplicating any of it - and a structural test fails the build if the scheduler ever learns
about probes, incidents or statuses.

Two further boundaries are enforced structurally rather than by convention: every tenant-scoped
entity gets a query filter automatically and background code must opt out with an explicit
`IgnoreQueryFilters()`, and no Razor view may reference the database or a domain entity.

Uptime is duration-based and honest. An observation vouches for the interval slot it opens and
nothing beyond it, so a stretch nobody measured is unknown rather than downtime and leaves the
denominator entirely. The check detail page shows the coverage next to the percentage - "90%
over 1 hour of data" - so a figure built on thin evidence says so.

## Deliberately not built

- **Distributed or multi-region probing.** `CheckResult.ObservedFrom` exists so history can
  distinguish origins, but every probe runs in-process. A second origin is a deployment
  concern, not a modelling one.
- **Parallel check execution.** Execution is sequential on purpose; it keeps failure handling
  and ordering obvious at this scale. The trigger for changing it is recorded in the migration
  plan rather than guessed at now.
- **Public status pages.** `Check.IsPublic` is captured, but publishing is a separate product
  surface with its own caching and abuse questions.
- **Webhooks, Slack, PagerDuty, escalation and on-call rotas.** Email proves the notification
  seam; further transports are more `IEmailSender` implementations, not new architecture.
- **Maintenance windows.** The state machine already refuses to alert in `Maintenance`, but
  scheduling those windows is a feature of its own.
- **Team management, roles and invitations.** Registration creates one user per organisation,
  which is enough to prove tenant isolation.
- **Email confirmation, password reset and billing.** All three need a real mail service and a
  payment provider to be anything other than a stub.
- **Retention, downsampling and SLA exports.** Observations accumulate forever here; a real
  deployment would roll them up, which changes the uptime query and deserves its own slice.

## Tests

```
dotnet test Pulse.sln
```

Tests use Testcontainers, so Docker must be running. The suite starts its own PostgreSQL
container and applies the real migrations rather than mocking the database.

The notable ones prove the things that are expensive to get wrong:

- **Tenant isolation** (`TenantIsolationTests`, `TenantQueryFilterCoverageTests`) - reads are
  scoped, direct access by id across tenants returns nothing, an unresolved tenant sees nothing
  rather than everything, a client cannot choose its own `TenantId`, and every tenant-scoped
  entity is proven to have a filter so a new one cannot be added without it.
- **SSRF** (`EndpointValidatorTests`, `EmbeddedIPv4AddressTests`) - a host that looks public but
  resolves privately is blocked, a host answering publicly then privately is caught because
  every execution resolves again, addresses embedding IPv4 are unwrapped before any rule runs,
  and every rejection carries the same uniform reason so the error cannot be used to map the
  internal network.
- **Scheduler drift** (`NextRunCalculatorTests`) - a late run advances from its original slot,
  never from now. Drifting the grid would silently change the sampling interval that every
  uptime figure is built on.
- **Uptime maths** (`UptimeTests`) - a window with a gap excludes the gap from the denominator
  instead of counting it as downtime, and a window predating the check reports no data rather
  than 100%.
- **Alerting** (`AlertMailTests`) - an outage opening sends exactly one message, further
  failures while it is open send none, recovery states the total outage duration, and a mail
  server that refuses the message is logged rather than thrown back into the scheduler loop.

## Copyright

Copyright (c) 2026 Shabbir Ezzuddin Malegaonwala. All rights reserved. See [LICENSE](LICENSE).
