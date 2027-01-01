<div align="center">

<img src="assets/icon.svg" width="88" height="88" alt="Contabot logo">

# Contabot

**Your household finances — accounts, cards, loans, budgets and net worth — on your own server.**

Self-hosted · no subscriptions · your data never leaves your machine

[![Latest release](https://img.shields.io/github/v/release/wxberroa/contabot?style=flat-square&color=5eead4&labelColor=12171d)](https://github.com/wxberroa/contabot/releases/latest)
[![.NET 11](https://img.shields.io/badge/.NET-11-512bd4?style=flat-square&labelColor=12171d)](https://dotnet.microsoft.com/)
[![PostgreSQL](https://img.shields.io/badge/PostgreSQL-4169e1?style=flat-square&logo=postgresql&logoColor=white&labelColor=12171d)](https://www.postgresql.org/)
[![Docker](https://img.shields.io/badge/Docker-amd64%20%7C%20arm64-2496ed?style=flat-square&logo=docker&logoColor=white&labelColor=12171d)](https://github.com/wxberroa/contabot/pkgs/container/contabot)
[![Android](https://img.shields.io/badge/Android-native%20app-3ddc84?style=flat-square&logo=android&logoColor=white&labelColor=12171d)](https://github.com/wxberroa/contabot/releases/latest)

<br>

<img src="docs/images/web-tour.gif" alt="Contabot web app: dashboard and statistics" width="860">

</div>

---

## What is Contabot?

Contabot is a **personal and family finance manager that you host yourself**. You record what you earn and spend, and it tells you what you really own: it keeps **assets** (checking, savings, cash, investments) apart from **debts** (credit cards, loans, mortgages) and shows your **net worth** — what you have, what you owe, and what is left every month.

It is built for people who want a clear picture of their money without handing it to a third party: a household with a few bank accounts, one or two credit cards and a loan, who wants to know *where the money goes*, *when each card is due*, *whether the budget holds* and *how net worth evolves over time*.

Three ideas shape the whole product:

- **Debts are negative balances.** A credit card is an account with a negative balance and a credit limit; a loan is one with a monthly payment and a term. Net worth is simply *assets − debts*.
- **Paying a debt is a transfer, not an expense.** Paying the card or amortising the loan moves money between your own accounts, so it is **never counted twice** as spending.
- **You own the data.** One .NET app + PostgreSQL on your server (the Docker image bundles PostgreSQL, so there is no separate database to set up), an installer for Debian/Ubuntu and Proxmox, a Docker image, and a native Android app that talks to *your* server only.

> The interface is available in **Spanish and English** (you pick the language when you first open the app, and can switch any time); the screenshots below show the Spanish one. The API, the code and this documentation are in English.

Inspired by the data model of [Firefly III](https://github.com/firefly-iii/firefly-iii) (see [CREDITS.md](CREDITS.md)).

## Screenshots

### Web

<table>
  <tr>
    <td width="50%"><img src="docs/images/web-dashboard.png" alt="Dashboard: net worth, monthly income and expenses, cards and debts"><br><sub><b>Dashboard</b> — net worth, month summary, cards and debts at a glance</sub></td>
    <td width="50%"><img src="docs/images/web-stats.png" alt="Statistics: income vs. expenses, net worth, categories and micro-spending"><br><sub><b>Statistics</b> — savings rate, trends, categories and “ant” micro-spending</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/images/web-accounts.png" alt="Accounts split into assets and debts"><br><sub><b>Accounts</b> — what you have, apart from what you owe</sub></td>
    <td width="50%"><img src="docs/images/web-transactions.png" alt="Transactions list with filters and search"><br><sub><b>Transactions</b> — search, filters, receipts and quick capture</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/images/web-card.png" alt="Credit card detail with statement date and due date"><br><sub><b>Credit cards</b> — statement day, payment deadline and credit used</sub></td>
    <td width="50%"><img src="docs/images/web-budgets.png" alt="Monthly budgets per category"><br><sub><b>Budgets</b> — a monthly limit per category, with progress</sub></td>
  </tr>
</table>

### Android app

A native app (Jetpack Compose, no WebView) that follows the same visual language as the web: same colours, Inter typography, cards and gradients, in dark and light themes.

<table>
  <tr>
    <td align="center"><img src="docs/images/app-home.png" width="190" alt="Home"><br><sub>Home</sub></td>
    <td align="center"><img src="docs/images/app-accounts.png" width="190" alt="Accounts"><br><sub>Accounts</sub></td>
    <td align="center"><img src="docs/images/app-transactions.png" width="190" alt="Transactions"><br><sub>Transactions</sub></td>
    <td align="center"><img src="docs/images/app-stats.png" width="190" alt="Statistics"><br><sub>Statistics</sub></td>
    <td align="center"><img src="docs/images/app-light.png" width="190" alt="Light theme"><br><sub>Light theme</sub></td>
  </tr>
</table>

## Features

### Accounts and debts

- **Accounts separated by nature**: *what you have* (checking, savings, cash, investment) and *what you owe* (credit card, loan, mortgage).
- **Credit card statement**: for each card, the balance at the last cut, what you have paid since, the **amount to pay for the cycle** and the due date (flagged when overdue). Spending after the cut belongs to the next cycle.
- **Credit cards** keep the **statement day** and the **grace days** your bank gives you (issuers set their own payment deadline), and Contabot computes each month's due date (“statement on the 15th · pay before 04/01”). Only the **last 4 digits** are ever stored, never the full number.
- **Loans** with monthly payment, term and rate, and a “% paid” progress bar.
- **Opening balance with a date**: every account records when and with how much it starts; earlier movements are rejected and the history of a filtered account ends with an “Opening balance” line.
- Edit what you created, **close** an account (it leaves the dashboard and forms, history is kept) and reopen it. Optional account number / IBAN.
- **Categories you control**: create, rename, recolor and delete them from *Settings → Categories* (with how many transactions, budgets and rules use each), or on the spot with “+ New category” while adding a transaction, a recurring item or a rule. Deleting one leaves its transactions uncategorized. The same is available in the Android app and through the API (`categories:write`).
- **Financial institutions** (banks, card issuers, lenders) assigned to accounts; renaming one updates all its accounts.
- **Multi-currency**, each currency written the way it is written at home (`1.234,56 €`, `RD$1,234.56`, `US$20.00`). No conversion between currencies: the dashboard works in one currency at a time.

### Transactions

- **Expense, income and transfer**, with quick capture (press <kbd>N</kbd>), payees created on first use, categories, filters and search. **Bulk edit**: select several transactions to change their category or delete them in one go. Deleted transactions go to the **trash** first: they stop counting in balances and reports, and you can restore them for 30 days (or empty the trash yourself).
- **Receipts**: attach a photo or PDF to an expense (up to 5, 10 MB each; on a phone “Take a photo” opens the camera). The type is checked by the file's content, not its extension.
- **Transfers between currencies** (e.g. paying a USD credit card from a peso account): you give the rate as “1 USD = 69.20 DOP” (the left currency is always 1; the household default currency goes on the right) or the exact amount the bank charged; Contabot stores both amounts, as Firefly III does with its foreign amount, and each account moves by its own. Exported and imported through `foreign_amount` / `foreign_currency_code`, and exposed in the API as `destinationAmount`.
- **Recurring transactions** (rent, subscriptions, salary…): weekly, monthly or yearly, with an optional end date. A background job creates them on the due day and catches up on missed ones. You can **skip just the next occurrence**, and when editing choose whether the change applies to **this one and the following ones** or to **all of them, including those already created**. Contabot also **detects recurring payments you never registered** (same payee, similar amount, regular interval) and offers to turn them into recurring items; the dashboard shows **upcoming payments** and how much in fixed expenses is left this month.
- **Category rules**: “if the description contains X, use category Y” (accent- and case-insensitive, longest pattern wins), applied on import and on demand to uncategorised transactions.
- **CSV and OFX import** with a preview: OFX/QFX bank statements (SGML or XML) and CSV. Category rules are applied to new rows. CSV understands the **Firefly III** export (accounts, payees and categories are created as needed) and generic bank/spreadsheet CSVs, with ready-made column mappings for exports from **YNAB**, **Mint** and **Actual Budget** (detected from the columns) or your own mapping (date, amount or outflow/inflow, debit/credit, description, payee, category; month/day/year dates). All-or-nothing and **idempotent** (re-importing skips what already exists). Up to 5 MB / 20,000 rows.

### Budgets, statistics and alerts

- **Budgets**: a monthly limit per category and currency, with progress, “over by / left” and previous months. A month can have its own limit (“only for December”), **rollover** carries what is left over (or overspent) into the next month, and **Copy from last month** makes this month's limits match the previous one.
- **Annual plan**: the whole year at a glance — planned vs. actual income, expenses and savings — by **month, quarter or year**, built from your budgets (including per-month limits) and your recurring items, with a per-category breakdown.
- **Loans**: original amount, start date, term or end date, annual rate, installment and payment day; amortization table, a comparison with what the original schedule expected, and a “what if I pay X extra each month?” simulator (months and interest saved).
- **Financial health**: a 0–100 score from five things you already record — savings rate (20 % of income is the target), emergency fund (months of spending covered by checking, savings and cash), debt burden (installments over income), budgets kept this month and net-worth trend — with a tip for each one that falls short. A rough guide, not financial advice.
- **Debt strategy**: with your cards, loans and mortgages, Contabot simulates paying them with the **snowball** (smallest first) and the **avalanche** (highest rate first) methods, with optional extra money each month, and shows when you would be debt-free and how much interest each way saves compared with paying only the installments. With AI enabled, **Evaluate with AI** gives a short recommendation that weighs each debt's rate, amount and term (the model only receives type, balance, rate and installment as “Debt 1, 2…”, never account names).
- **Cash-flow forecast**: your available money (checking, savings, cash) projected day by day for 30–180 days from recurring items, card due dates and loan installments, with an alert when it would go below zero. It is a floor, not a prediction: day-to-day spending is not included.
- **Savings goals**: a target amount and optional date, measured by an account balance or by contributions you log, with the monthly amount to set aside.
- **Settings** (one entry in the sidebar): account and security, users, notifications, artificial intelligence, data, categories, currencies and financial institutions.
- **Full backup and restore** (admins): one `.ctbk` file with *everything* — accounts, transactions, recurring items, budgets, goals, rules, currencies, institutions, receipts, notification channels (secrets included), users with their password hashes and roles, and API tokens. It is encrypted (AES-256-GCM, key from your passphrase via PBKDF2), so without the passphrase nobody can read it. Restoring replaces everything in one transaction (all or nothing) and works with a backup from the same or an older Contabot version (new columns take their defaults; a backup from a newer version is rejected). A new table is picked up automatically. Transactions can also be exported on their own as a Firefly-III-style CSV.
- **Annual report** (*Planning → Annual report*): income and spending by category and month for a year and currency, with a CSV download for your tax return or accountant (transfers do not count).
- **Spending calendar** (*Statistics → Spending calendar*): a month heat map, day by day, in any currency, with the daily average and the priciest day.
- **Cash-flow Sankey** in the annual report: where the year's money came from and went (income → spending categories → savings, or the previous savings and debts that covered an overspend), drawn as pure SVG.
- **Account holder**: each own account can have a holder (one of your users), shown next to the account and in the API (`holderId`, `holder`). It is informational — everyone still sees everything according to their role.
- **Customizable home**: *Customize* on the Summary lets each person drag (or move up/down) and hide its blocks; the order is remembered per user.
- **Statistics** for 3, 6 or 12 months: average savings, savings rate, change versus the previous period, income vs. expenses, net savings per month, net worth, category breakdown with sparklines, plain-language readings (“What your numbers say”) and a **micro-spending** section (“ant spending”) with automatic or custom threshold, yearly projection, repeat-merchant ranking and day-of-week distribution. Charts are pure SVG, with no charting library.
- **Notifications** (admins): e-mail (SMTP, or a trusted relay), Telegram, signed webhooks (HMAC-SHA256) and an **Android app channel** that pushes alerts to your phone in real time over SignalR (no Google services). Each alert has its own switch: payment reminders for recurring items, **card due dates** (5, 3, 1 days before and the same day), **budgets** at 80 % and 100 %, and a **weekly summary**. Secrets are stored encrypted.

### Integrations

- A **token-based REST API** with fine-grained scopes, idempotency, rate limits and paging — made to feed **n8n**, Home Assistant, iOS Shortcuts or your own scripts.
- **Artificial intelligence** (admins, optional, off by default): choose Claude, OpenAI, Gemini or any OpenAI-compatible server (Ollama, LM Studio… for a fully local model) and paste your own API key. The key is stored encrypted and the call is made from the server, never from the browser or the phone. A *Test connection* button sends a fixed sentence and no data of yours. An optional **chat** (*Questions* in the sidebar) answers natural-language questions using only your Contabot data. The model works like an agent with read-only tools: it asks Contabot for totals over any date range, searches your whole history, reads balances, budgets and upcoming payments, and can ask for a chart of any range — every figure comes from a real query, never from the model's memory, and only what each question needs is sent to the provider (never account numbers). Models without tool support (for example `gemma3` in Ollama) fall back to a fixed summary of your data. It is a separate permission from AI itself, off by default, and with a local model nothing leaves your network. The model can be changed per conversation from a list the provider offers, and charts are drawn by Contabot itself from your real figures; the Android app has the same chat (the new *Ask the AI* permission, `ai:chat`, is proposed when linking; apps linked before need linking again). The same chat can also **propose a transaction** from a sentence ("spent 450 at the supermarket") — a confirmation card appears and nothing is saved until you accept. **Categorize with AI** (*Rules* on the web, *Transactions → Categorize with AI* on Android) groups your uncategorized transactions by merchant and suggests one of your categories for each; you accept or dismiss every suggestion and can leave a rule behind (only the merchant texts and category names are sent, never amounts or accounts). **Receipt scanning**: when adding an expense, attach a photo of the receipt and press *Fill in with AI* — the model (with vision) reads the merchant, date, total, currency and a category from your own list, fills the form and you check it before saving (only that photo and your category names are sent, and only when you press the button).
- An **MCP server** (`POST /mcp`): connect Claude, Cursor or any MCP client with the same API token and ask about your accounts, transactions, budgets and statistics, or have it log an expense. It offers only the tools your token's scopes allow (a read-only token cannot create anything), so least privilege applies exactly as in the REST API. Example: `claude mcp add --transport http contabot https://your-contabot/mcp --header "Authorization: Bearer ctb_…"`.
- **Sign in with your identity provider** (OpenID Connect: Authentik, Keycloak, Authelia, Google…): set `OIDC_AUTHORITY`, `OIDC_CLIENT_ID` and `OIDC_CLIENT_SECRET` (and register `https://your-domain/signin-oidc` as the redirect URI) and the login page gets a *Sign in with …* button. It only **signs in** people who already have a Contabot user with the same, provider-verified e-mail: it never creates accounts or changes roles, and locked-out users stay locked out. Password login keeps working.
- A **native Android app** that reads your payment notifications and logs them for you (see below).

## Android app

The app connects to **your** server — there is no fixed backend, like Home Assistant. It does two jobs:

1. **A full client** (with optional **local alerts** for budgets at 80 %/100 % and upcoming payments, off by default): Home, Accounts, Transactions and Statistics, with create/edit/delete of transactions, light/dark/system theme and its own settings screen. Every screen respects the permissions of the device token; if one is missing it says “No permission” instead of failing.
2. **A payment reader**: a notification listener that reads **only the apps you choose** (Google Wallet by default), understands the notice (amount, merchant, last 4 digits of the card, refunds) and sends it to `POST /api/v1/ingest`. Anything it does not understand is *not* guessed: it lands in “Unparsed” or “Review” with the reason.

**Real-time alerts, no Google.** Turn on *Settings → Real time* and the app keeps a SignalR connection to *your* server (a discreet foreground-service notice, as Android requires). Create an *Android app* channel in the web's Notifications and every alert arrives instantly, with a **Snooze 1 h** button and a tap that opens the right screen; whatever was sent while the phone was offline is replayed on reconnect (the server keeps 24 h). A payment read from Wallet also raises a *Payment recorded* notice with a **Categorize** shortcut.

**Offline-safe.** If the phone cannot reach the server, the payment waits in a persistent queue on the device (it survives reboots and process kills) and is re-sent on first contact: when the network returns, when you open the app, with every new notice and, as a safety net, every 15 minutes. A resent notice never duplicates the payment (idempotency key). **Transactions you add by hand work offline too**: without a connection the new transaction is kept on the phone, shown at the top of *Transactions* as “not sent” (with retry and discard) and sent automatically when the server is reachable, once and only once.

**Privacy.** *Settings → Privacy*: **hide balances** (every amount shows as “••••”) and a **PIN lock** (4–8 digits, stored only as a salted PBKDF2 hash encrypted with the Android Keystore; fingerprint or face optional on top; asked on open and when you come back after 30 s away; escalating waits after 5 wrong attempts; the screen is hidden from recent apps and cannot be captured; removing the PIN requires knowing it).

**Home-screen widget.** Add the *Contabot* widget for your net worth and this month's spending, refreshed every 30 minutes and whenever you open the app, with a **＋** button that opens a new transaction. It never shows figures on the home screen while *Hide balances* or the PIN lock is on.

**Pairing in 10 seconds.** In Contabot go to **My profile → Mobile app → Generate pairing code**: it creates a device-only token with the permissions *you* tick (never more than your role allows) and shows it once as a QR code. Scan it in the app, or open the `contabot://connect…` link. The token is stored encrypted with the Android Keystore.

```bash
cd android
export JAVA_HOME=/opt/homebrew/opt/openjdk@17      # JDK 17
./gradlew :app:testDebugUnitTest                   # parser, pairing, card cycle, formatting
./gradlew :app:assembleDebug                       # app/build/outputs/apk/debug/app-debug.apk
adb install -r app/build/outputs/apk/debug/app-debug.apk
```

Signed APKs are attached to every [release](https://github.com/wxberroa/contabot/releases/latest). After installing, **grant notification access** (if the APK does not come from a store, Android first asks you to “Allow restricted settings” in *Settings → Apps → Contabot → ⋮*) and store each card's **last 4 digits** so payments are matched automatically. On iOS no app is needed: a Shortcuts “Transaction” automation + `POST /api/v1/ingest`.

The app allows plain `http` because some servers live only at home (it warns you when connecting). To use it away from home, expose Contabot over HTTPS (Cloudflare Tunnel, Tailscale, Caddy…). Behind a reverse proxy set `Hosting__ForwardedHeaders=true` **only if Contabot is reachable exclusively through the proxy**, otherwise anyone could spoof their IP. QR codes are generated on the server (QRCoder, SVG), with no external service.

## Getting started

Requirements: Docker (and the .NET 11 SDK to develop).

```bash
# Development: database in Docker, app with dotnet run
cp .env.example .env            # and change the password
docker compose -f docker-compose.dev.yml up -d db
# The dev connection string uses the password 'contabot_dev'. Align .env or use user-secrets:
dotnet user-secrets set "ConnectionStrings:Contabot" "Host=localhost;Database=contabot;Username=contabot;Password=<your password>" --project src/Contabot.Web
dotnet run --project src/Contabot.Web

# Deployment: a single container (pulls the published image; add --build to build it from source)
docker compose up -d            # http://localhost:8080
```

On first run migrations are applied and base currencies are created (disable with `Database:MigrateOnStartup=false`). Opening the app with no users leads to a one-time setup screen, then a short guided welcome: pick your language and default currency and add your first accounts. When the welcome finishes, a starter set of categories is created **in the language you picked**; they are yours to edit.

### Install on a server

Every published version (`vX.Y.Z`) ships everything you need. On a Debian/Ubuntu server a single command installs the latest release; running it again (or `contabot-update`) updates it, taking a database backup first:

```bash
bash -c "$(curl -fsSL https://github.com/wxberroa/contabot/releases/latest/download/install.sh)"
```

On **Proxmox VE**, from the host, create an LXC container with Contabot already installed (optional variables: `CTID`, `CORES`, `RAM`, `DISK`, `STORAGE`, `BRIDGE`):

```bash
bash -c "$(curl -fsSL https://github.com/wxberroa/contabot/releases/latest/download/proxmox-lxc.sh)"
CTID=105 bash -c "$(curl -fsSL https://github.com/wxberroa/contabot/releases/latest/download/proxmox-lxc.sh)" update   # update
```

With **Docker**: the image bundles PostgreSQL, so one container is all you need. Data, database and session keys live in the `/data` volume.

```bash
docker run -d --name contabot -p 8080:8080 -v contabot:/data ghcr.io/wxberroa/contabot:latest
```

Or with **Docker Compose** (save as `docker-compose.yml` and run `docker compose up -d`; then open `http://localhost:8080` and follow the one-time setup):

```yaml
services:
  contabot:
    image: ghcr.io/wxberroa/contabot:latest
    restart: unless-stopped
    ports:
      - "8080:8080"
    environment:
      TZ: UTC                                  # e.g. America/Santo_Domingo
      # Hosting__ForwardedHeaders: "true"      # only behind a reverse proxy (Traefik, Nginx, Caddy…)
      # ConnectionStrings__Contabot: "Host=db;Database=contabot;Username=contabot;Password=…"   # external PostgreSQL instead of the bundled one
    volumes:
      - contabot-data:/data

volumes:
  contabot-data:
```

The repository's [`docker-compose.yml`](docker-compose.yml) is the same with every option documented (reverse proxy, OpenID Connect, log levels…); copy [`.env.example`](.env.example) to `.env` to change them. Pin a version with `ghcr.io/wxberroa/contabot:0.1.0` instead of `latest`.

## API and automation

Create a token in **My profile → API tokens → New token** and use it like this:

```bash
curl -H "Authorization: Bearer ctb_…" http://localhost:8080/api/v1/accounts
```

| Endpoint | Scope | Description |
|---|---|---|
| `GET /api/v1/server-info` | public | `{"app":"contabot","apiVersion":1}`: lets a client check that an address is a Contabot before sending credentials |
| `GET /api/v1/token` | any token | Name and current scopes of the calling token (the app uses it to know what to show) |
| `GET /api/v1/updates` | any token | Installed server version and the latest published ones (server and Android APK), so the app can tell you there is a new version |
| `GET /api/v1/currencies` | `accounts:read` | Currencies with symbol and decimals |
| `GET /api/v1/accounts` · `/{id}` | `accounts:read` | Accounts and balances (debts negative) with their terms (limit, statement day, payment…) |
| `POST /api/v1/accounts` | `accounts:write` | Create an account (`checking`, `savings`, `cash`, `investment`, `creditCard`, `loan`, `mortgage`) |
| `PATCH /api/v1/accounts/{id}` | `accounts:write` | Correct an account; omitted fields keep their value |
| `PUT /api/v1/accounts/{id}/active` | `accounts:write` | Close (`{"active":false}`) or reopen an account; history is kept |
| `GET /api/v1/categories` | `categories:read` | Categories |
| `POST /api/v1/categories` | `categories:write` | Create a category (`name`, optional `color` as `#RRGGBB`); 409 if the name already exists |
| `PATCH /api/v1/categories/{id}` | `categories:write` | Rename or recolor a category; omitted fields keep their value |
| `DELETE /api/v1/categories/{id}` | `categories:write` | Delete a category: its transactions become uncategorized and its budget and rules are removed |
| `GET /api/v1/transactions` · `/{id}` | `transactions:read` | Transactions (`from`, `to`, `accountId`, `categoryId`, `search`, `take`, `skip`) — paged; fewer than `take` results means there are no more |
| `POST /api/v1/transactions` | `transactions:write` | Create a transaction (`expense`, `income` or `transfer`) |
| `PATCH /api/v1/transactions/{id}` | `transactions:update` | Correct a transaction; omitted fields keep their value |
| `DELETE /api/v1/transactions/{id}` | `transactions:delete` | Delete a transaction (cannot be undone) |
| `POST /api/v1/ingest` | `transactions:write` | Payment detected on the phone: amount + merchant + (`cardLast4` or `accountId`). **Requires `Idempotency-Key`** |
| `GET /api/v1/summary` | `summary:read` | Month summary (`month=YYYY-MM`, `currency`): assets, debts, net worth, income, expenses, spending by category |
| `GET /api/v1/budgets` | `summary:read` | Budgets of the month with spent, remaining and percentage (`month`, `currency`) |
| `GET /api/v1/upcoming` | `summary:read` | Upcoming payments (`days`) and fixed expenses left this month |
| `GET /api/v1/stats` | `stats:read` | Statistics (`months` 1–24, or `days` for the last N days, or `monthToDate=true`; `currency`, `microThreshold`): income, expenses, savings, net worth, categories and micro-spending |

Full OpenAPI documentation is served at `/api/openapi.json` (signed in).

```bash
# Create an expense, safe against retries
curl -X POST http://localhost:8080/api/v1/transactions \
  -H "Authorization: Bearer ctb_…" -H "Content-Type: application/json" \
  -H "Idempotency-Key: my-import-2026-12-11-0001" \
  -d '{"type":"expense","date":"2026-12-11","amount":12.5,"accountId":"<id>","payee":"Corner shop"}'
```

- **Ingest (`/ingest`)** is for Google Wallet / bank notifications (Android app) and iOS Shortcuts. The client sends `{"amount":4.5,"merchant":"Café Sol","cardLast4":"4321","occurredAt":"2026-12-12T09:14:00+01:00"}`; the server looks among your active accounts for the one that **ends in** those digits. No match → `404`, several → `409` (it never guesses; the client may retry with `accountId`); a currency different from the account's → `400`. `direction: "income"` records refunds. Errors carry a `code` (`not_found`, `conflict`, `validation`…).
- **Tokens** look like `ctb_<id>_<secret>`; the 256-bit secret is shown **once** and only its SHA-256 hash is stored.
- **Least privilege**: a token carries only the scopes you give it; nothing is implied (writing does not imply reading, editing or deleting). Deleting transactions and managing accounts are separate scopes. When pairing a phone by QR the app proposes the scopes it needs (read everything; create, edit and delete transactions) and you can untick any. A token can never do more than its owner's role: *Read-only* users only get read scopes.
- **Expiry**: 90 days by default (30 days, 1 year, or none with a warning). Revoke instantly from the UI.
- **Idempotency**: with `Idempotency-Key`, repeating a request returns the same transaction (`200` + `Idempotent-Replayed: true`) instead of duplicating it. The same key with different data gives `409`.
- **Isolation**: the session cookie does not work on the API, and a token does not open the UI.
- **Limits**: 60 requests/min per token and 120/min per IP, on `/api` only (`429` when exceeded). Max 25 active tokens per user.
- **Errors**: `401` (no valid credential, always the same message), `403` (missing scope), `400`, `404`, `409`.

### Automating with n8n

Use the **HTTP Request** node and reuse one credential across nodes:

- **Authentication**: *Generic Credential Type → Header Auth*, `Name = Authorization`, `Value = Bearer ctb_…`.
- **Automatic expenses**: `POST {your-contabot}/api/v1/transactions`, JSON body, and an `Idempotency-Key` header with a unique value from the event (the e-mail or notification id) so an n8n retry never duplicates the expense.
- **Recommended token profile**: *Automation (read and create)*. Add `transactions:update` / `transactions:delete` only if the flow corrects or deletes, and `stats:read` / `summary:read` for reports.
- **Reports**: `GET /api/v1/summary?month=2026-12` and `GET /api/v1/stats?months=6` return JSON ready for an e-mail, Telegram or Sheets node.

## Security

- **Secure by default**: every page requires a session (default authorization policy); public pages are explicitly marked `[AllowAnonymous]`.
- **First run**: with no users, `/login` leads to the one-time setup. The first user is the **administrator**; after that, registration is closed.
- **Users and roles**: the administrator creates users and assigns a role — **Administrator** (everything), **Member** (records and edits finances) or **Read-only**. Roles are enforced on the server for every command (`AuthorizedCommandHandler` with `[RequiresRole]`), not just by hiding buttons; the API and the recurring generator go through the same rule. There is always at least one administrator and nobody can delete themself.
- **Passwords**: ASP.NET Core Identity hashing, minimum 10 characters, 10-minute lockout after 5 failures. The same message for “unknown e-mail” and “wrong password” (no user enumeration).
- **Redirects**: after signing in only local routes are followed (`LocalRedirect`), against open redirects. Sign-out is a POST with an antiforgery token.
- **Tokens belong to their owner**: each person sees and revokes only their own — not even an administrator can access others' — and the owner comes from the session, not a parameter. A token never exceeds its owner's role, and loses scopes instantly if the owner is demoted; deleting a user deletes their tokens.
- **Cookies** are `HttpOnly`, `SameSite=Lax`. If you expose the app outside your network, put it behind an **HTTPS** proxy.
- **Update notices (notify only)**: every 12 hours the server asks the public GitHub releases API whether a newer version exists and shows a notice to administrators (Settings) and, through `/api/v1/updates`, in the Android app — which only ever talks to your server. Nothing about your installation is sent, nothing is installed automatically, and `Updates__Check=false` turns it off.
- Users and tokens live in an `identity` schema, separate from financial data (a different `DbContext`).

## Architecture (DDD + layers)

```
src/
  Contabot.Domain          Core: aggregates, value objects, events, repository interfaces. No dependencies.
  Contabot.Application     Use cases: commands + handlers, Result<T>, queries (read side).
  Contabot.Infrastructure  EF Core + PostgreSQL, repositories, Unit of Work, event publishing.
  Contabot.Web             Blazor Server + MudBlazor + the REST API. Presentation only.
android/                   Native app (Kotlin, Jetpack Compose).
tests/Contabot.Tests       Domain, architecture and integration (real PostgreSQL).
```

| Concept | Where |
|---|---|
| **Aggregates** (`Account`, `Transaction`, `Category`) | Created only through factories (`Account.Open`, `Transaction.Record`) that enforce the invariants |
| **Value objects** | `Money` (amount + currency), `Currency`, `CreditCardTerms`, `LoanTerms` |
| **Typed IDs** | `AccountId`, `TransactionId`, `CategoryId`: they cannot be mixed up |
| **Domain service** | `BalanceCalculator`: the single source of truth for the balance rule |
| **Domain events** | Raised by the aggregate and published **after** the transaction commits |
| **Repository + Unit of Work** | Interfaces in Domain; implementation in Infrastructure |
| **Light CQRS** | Commands with handlers (write) and `IFinanceQueries` with flat projections (read) |
| **Result pattern** | Expected failures are not exceptions; the domain throws `DomainException` and the application layer converts it |

**Balance rule**: amounts are always stored positive and the direction is given by source and destination. `balance = opening (negative for debts) + inflows − outflows`. Buying with a card *takes money out* of it (the debt grows); paying it *puts money in* (the debt shrinks).

Layer dependencies are **verified by architecture tests** (`ArchitectureTests`).

## Development

```bash
dotnet test                                    # domain + architecture (integration is skipped)
CONTABOT_TEST_SERVER="Host=localhost;Port=5432;Username=contabot;Password=..." dotnet test   # includes real PostgreSQL
```

Integration tests create a temporary database per run and drop it afterwards.

**Migrations.** There are two contexts, so `--context` is required:

```bash
dotnet ef migrations add ChangeName --context ContabotDbContext   -p src/Contabot.Infrastructure -s src/Contabot.Infrastructure -o Persistence/Migrations
dotnet ef migrations add ChangeName --context AppIdentityDbContext -p src/Contabot.Infrastructure -s src/Contabot.Infrastructure -o Identity/Migrations
```

**Continuous integration (`dev` branch).** `.github/workflows/dev.yml` runs on every push to `dev` (and on pull requests towards `dev`, without publishing anything): it builds in Release (warnings are errors), runs the tests against a real PostgreSQL, builds the Docker image, **starts it and checks** that it answers and serves `blazor.web.js`, and only then publishes it to GitHub Container Registry as `dev` and `sha-<commit>`.

```bash
docker pull ghcr.io/<user>/<repository>:dev
```

**Releasing.**

```bash
git tag v0.0.1 && git push origin v0.0.1
```

The `release` workflow runs the tests and builds the signed APK, the Docker image (amd64 and arm64) and the Linux packages, and creates the GitHub release with everything attached. For APK updates to keep their signature, define in *Settings → Secrets → Actions*: `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASSWORD` and `ANDROID_KEY_ALIAS`. No keystore is included in the repository.

## Known limitations

- **Single instance**: idempotency and first-run setup serialise with in-memory locks. Scaling to several replicas would need database *advisory locks*.
- **Audit trail only in logs** (token issue/revocation, writes through the API); a persistent, queryable log is pending. 2FA (TOTP) is also pending.
- **Receipts live in PostgreSQL** (`bytea`): one backup covers everything, but the database grows with them. If you accumulate thousands of invoices, consider moving them to disk or object storage (reads are already isolated behind `IReceiptQueries`). Receipts are managed from the web only; the API does not expose them yet.
- **One currency at a time** on the dashboard; there is no conversion between currencies.
- Pending: loan instalments split into principal + interest from the UI.
- **Cookie keys are unencrypted on disk**: in Docker they live in the `contabot-keys` volume (`/keys`) so that restarting does not sign everyone out; whoever can read the volume can read the keys. Fine on a single machine; for anything more serious, encrypt them (certificate or secret store).
- The `libgssapi_krb5.so.2` warning at Docker start-up is harmless (Npgsql probes Kerberos and we do not use it).

## Credits

Contabot stands on the shoulders of open-source projects; every dependency, font and tool is listed in [CREDITS.md](CREDITS.md).

## License

Contabot is free software under the [GNU Affero General Public License v3.0](LICENSE) (AGPL-3.0). If you modify it and offer it to others over a network, you must make your modified source available to them.
