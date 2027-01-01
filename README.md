# TracePulse

**Checks websites from outside, follows requests through services, and shows which service caused an incident.**

<a href="https://tracepulse-9h8c.onrender.com"><img src="docs/live.svg" alt="Open the live site" width="330"></a>

*The free server sleeps when nobody uses it, so the first page can need up to a minute to load. After that it is fast. No e-mail needed.*

![The start page of TracePulse](docs/images/start.webp)

When a payment fails, the order fails, and then the page fails. A usual monitor tells you that the page is down. TracePulse reads the traces that your services send, looks for the first failed step with no failed step below it, and opens one incident there.

![An incident that begins in the service payments](docs/images/incident.webp)

## What it does

**Look inside**
- Takes **traces and logs of OpenTelemetry** directly, in the binary form and as JSON
- **Map of the services**: who calls whom, how often it fails and how long it takes
- **Trace explorer** with a timeline, the steps that decided the time, and hints such as "this query ran 9 times in a row"
- Requests, error rate and the times that 50, 95 and 99 of 100 requests stay under
- **Goals**: for example "99% of the payments go through in 30 days", with the errors that are still allowed

**Check from outside**
- Websites and APIs, **certificates**, **DNS** entries, and jobs that report by themselves
- **API tests** with values that are passed on, secrets that stay hidden, and an **import from OpenAPI**
- One look at any public address on the start page, without an account

**When something breaks**
- Incidents with a history, a person who takes care, notes, and releases that came shortly before
- Alerts to Discord, Slack, a webhook or by email, saved first and tried again
- Planned work, so nobody is woken up for it
- Public status pages and a badge for a README
- Teams with the roles Viewer, Responder and Owner, and a list of what was changed by whom

<details><summary><b>Pictures: overview, map, trace, service</b></summary><br>

![Every service and monitor is a lighthouse on the coast](docs/images/overview.webp)
![The map of the services](docs/images/map.webp)
![The timeline of one request](docs/images/trace.webp)
![The numbers of one service](docs/images/service.webp)

</details>
<details><summary><b>Pictures: goals, API tests, status page, phone</b></summary><br>

![Goals and what is left of them](docs/images/goals.webp)
![A run of API tests](docs/images/tests.webp)
![What customers see](docs/images/status.webp)
![Three pages on a phone](docs/images/phone.webp)

</details>

The pictures show the demo. Its shop does not exist, and its history is made up.

## Send your first trace

Create a key on the page **Connect a service**, and start your program with these settings:

```bash
export OTEL_SERVICE_NAME=my-service
export OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf
export OTEL_EXPORTER_OTLP_ENDPOINT=https://tracepulse-9h8c.onrender.com
export OTEL_EXPORTER_OTLP_HEADERS=x-tracepulse-key=YOUR_KEY
```

The page has examples for Node.js, Python, .NET and Java.

## How it works

```mermaid
flowchart LR
  services[Your services<br/>OpenTelemetry] -->|traces, logs| intake
  browser[Browser<br/>React] --> api
  subgraph app[One ASP.NET Core program]
    intake[Intake]
    api[API]
    watch[Service watcher]
    checks[Check worker]
    alerts[Alert worker]
  end
  intake --> db[(PostgreSQL)]
  api --> db
  watch --> db
  checks --> db
  alerts --> db
  checks --> sites[Websites, certificates, DNS]
  alerts --> targets[Discord, Slack,<br/>webhook, email]
```

How the cause is found:

```mermaid
flowchart TD
  a[Last 5 minutes of each service] --> b{At least 10 requests, and<br/>too many failed or slow?}
  b -->|no| c[Nothing happens]
  b -->|yes| d[Read up to 50 failed traces]
  d --> e[In each one: the failed step<br/>with no failed step below]
  e --> f[The service that is named most often]
  f --> g[One incident there]
```

The rules are fixed, so the same traces always give the same answer. A new release is shown next to an incident as a place to look, not as a proof.

| Decision | Why |
|---|---|
| API, intake and workers are one program | Simple to run. `FOR UPDATE SKIP LOCKED` keeps several copies from doing the same check |
| Alerts are stored with the incident | A crash between "it is down" and "tell somebody" can't lose the message |
| At most one open incident for each service or monitor, enforced by the database | Two checks at the same moment can't open two |
| Hours are counted while spans arrive | Goals stay fast after the single spans are deleted |
| A small reader for the binary form instead of generated code | Only two messages are needed, and a test sends to it with the real OpenTelemetry exporter |

## Security

- People choose the addresses that the server calls. **Private and local networks are refused** at the moment of the connection, also after a redirect or when a name points there.
- Every query is limited to the team of the signed-in person. Tests try to reach the data of another team.
- Keys are saved as a hash. Secrets of API tests are encrypted, and hidden in every result.
- Attributes of spans whose name sounds like a password or a token are not saved, and addresses lose their query.
- Passwords are hashed, sessions are in an HttpOnly cookie, and sign-in and intake have limits.

## Limits

- **On a free server that sleeps, nothing is checked while it sleeps.** That time is shown as "no checks", not as working.
- Single spans and logs stay for 3 days, single checks for 30 days, and hourly numbers for 90 days.
- A team can send 20,000 spans and logs a day. The database of the demo is small.
- It takes traces and logs, but no metrics of OpenTelemetry, and only over HTTP, not gRPC.
- An alert goes to one place for each team. There is no plan of who is on duty.
- Checks come from one place in the world.

## Built with

C#, .NET 10, ASP.NET Core, Entity Framework Core, PostgreSQL, React, TypeScript, Tailwind CSS, xUnit, Vitest, Playwright, axe, Docker, GitHub Actions

| Folder | Content |
|---|---|
| `src/TracePulse.Api` | `Telemetry` reads traces and finds causes, `Monitoring` checks, `ApiTests` runs requests, `Features` is the API |
| `web` | The web app with its own tests, and the tests in a real browser |
| `tests` | Tests of the rules, the checks and the API with a real database |

## Run it

```bash
docker compose up --build
```

Open http://localhost:5080. The description of the API is at `/openapi/v1.json`.

To work on the code, with .NET 10 and Node.js 22:

```bash
docker compose up -d db
dotnet run --project src/TracePulse.Api
npm --prefix web install && npm --prefix web run dev
```

Tests: `dotnet test`, `npm --prefix web test`, and `npm --prefix web run e2e` while the app runs with `Monitoring__AllowPrivateAddresses=true`.

| Setting | What it is for |
|---|---|
| `ConnectionStrings__Database` | The address of the database, as `postgresql://…` or `Host=…` |
| `App__Url` | The public address, for links in alerts |
| `App__BehindProxy` | `true` behind one proxy, for example on Render |
| `Telemetry__MostPerDay` | Spans and logs that a team can send in a day |
| `Mail__Host`, `Mail__Port`, `Mail__User`, `Mail__Password`, `Mail__From` | Sends emails. Without them, alerts use webhooks |

Photos: Durant Weston, SNappa2006, yphnrh and Daryl Brennan, [CC BY 2.0](https://creativecommons.org/licenses/by/2.0/). The links are on the page Photos of the app.

---

Created by [Arlind Hyseni](https://arlindhyseni.online)

[MIT License](LICENSE). The photos keep their own licence, CC BY 2.0.
