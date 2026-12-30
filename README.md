# TracePulse

**Checks websites and APIs, shows how fast they answer, and tells you when one goes down.**

Add an address, and TracePulse calls it up to once a minute. When two checks in a row fail, it opens an incident and sends an alert to Discord, Slack, your own webhook or by email. A public status page shows your customers what works.

![The start page of TracePulse](docs/images/start.webp)

## What it does

- **Checks** with an expected status, a text that has to be in the answer, a time limit, and the end date of the certificate
- **Response times** for a day, a week or a month: average, 95th percentile and a chart with a table behind it
- **Incidents** with their cause and duration. One failed check is only a warning sign, so it looks again after 30 seconds
- **Alerts** that are saved first and tried again when the receiver is not reachable
- **Status pages** for customers, without addresses or technical causes
- **A demo account** with example history, without signing up

<details><summary><b>Show picture: monitors</b></summary><br>

![Three monitors with their last 90 days](docs/images/monitors.webp)

</details>
<details><summary><b>Show picture: response times</b></summary><br>

![The chart of one monitor](docs/images/monitor.webp)

</details>
<details><summary><b>Show picture: a public status page</b></summary><br>

![What customers see](docs/images/status-page.webp)

</details>

The pictures show the demo, whose history is made up.

## How it works

```mermaid
flowchart LR
  browser[Browser<br/>React] --> api[API<br/>ASP.NET Core]
  api --> db[(PostgreSQL)]
  checks[Check worker] --> db
  checks --> sites[Websites and APIs]
  alerts[Alert worker] --> db
  alerts --> targets[Discord, Slack,<br/>webhook, email]
```

1. The **check worker** takes the monitors whose time has come. It claims them with `FOR UPDATE SKIP LOCKED`, so several servers could share the work and none would check the same one twice.
2. It calls each address on a new connection and decides whether the answer is the expected one.
3. The result, the state, the incident and the alert are saved in **one transaction**.
4. The **alert worker** sends what is waiting. After a failure it tries again after 1, 5, 30 and 120 minutes.

| Decision | Why |
|---|---|
| The API and the workers are one program | Simple to run, and the database already keeps several copies from getting in each other's way |
| Alerts are stored with the incident | A crash between "it is down" and "tell somebody" can't lose the message |
| At most one open incident, enforced by the database | Two checks at the same moment can't open two |
| One row for each day besides the single checks | 90 days stay fast to read, and single checks can be deleted after 30 days |

## Security

- People choose the addresses that the server calls. **Private and local networks are refused** at the moment of the connection, also after a redirect or when a name points there.
- Every query is limited to the signed-in person. A test tries to reach the data of somebody else.
- Passwords are hashed, sessions are in an HttpOnly cookie that other websites can't use, and a new password ends the old sessions.
- Sign-in has a limit of attempts, and its answers don't say who has an account.
- Emails go only to a confirmed address.

## Built with

C#, .NET 10, ASP.NET Core, Entity Framework Core, PostgreSQL, React, TypeScript, Tailwind CSS, xUnit, Playwright, axe, Docker, GitHub Actions

| Folder | Content |
|---|---|
| `src/TracePulse.Api` | API, workers and database |
| `web` | The web app and its browser tests |
| `tests` | Tests of the rules, the requests and the API |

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

Tests: `dotnet test`, and `npm --prefix web run e2e` while the app runs with `Monitoring__AllowPrivateAddresses=true`.

| Setting | What it is for |
|---|---|
| `ConnectionStrings__Database` | The address of the database, as `postgresql://…` or `Host=…` |
| `App__Url` | The public address, for links in emails |
| `App__BehindProxy` | `true` behind one proxy, for example on Render |
| `Mail__Host`, `Mail__Port`, `Mail__User`, `Mail__Password`, `Mail__From` | Sends emails. Without them, alerts use webhooks |

A server that sleeps can't check anything. On a free plan that stops without visitors, the time in between is shown as "no checks" and not as working.

---

Created by [Arlind Hyseni](https://arlindhyseni.online)
