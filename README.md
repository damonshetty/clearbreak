# ClearBreak

Synthetic data. Personal portfolio project. Not a fund-administration system.

## At a glance

**What it does:** Fund-operations reconciliation: finds cash, stock and NAV breaks between a fund's books and its custodian, explains each one from retrieved evidence, and waits for a person to decide.

**Why it matters in finance:** Reconciliation breaks are daily work in fund administration and asset servicing. Missed dividends, price mismatches, FX timing and stale settlement instructions all have to be explained and cleared before a NAV can be signed off. ClearBreak shows how deterministic matching, an ML.NET classifier and a grounded investigator can speed that up while keeping a human approval and an audit trail.

**Live demo:** <https://ca-clearbreak.wonderfultree-debc972e.uksouth.azurecontainerapps.io/> (synthetic data only). It runs on scale-to-zero hosting, so the first load after a quiet spell can take up to about a minute while the app wakes up; after that it is quick. Each wake-up starts again from the seeded demo book, so decisions made by earlier visitors are cleared.

**Built with:** C# / .NET 8, ASP.NET Core minimal APIs, ML.NET, SQLite, Angular. All data is synthetic.

**What you can click through:** the break queue, a deterministic matcher, an ML.NET hint, a cited investigator (template by default; hosted model off), human approval, an append-only governance log, an eval scorecard, version and promotion history, and the model card and risk register. The homepage lists each of these in plain English.

## Screenshots

**Break queue**

![Break queue](docs/screenshots/queue.png)

**Break detail: evidence, ML.NET hint and investigator recommendation**

![Break detail: evidence, ML.NET hint and investigator recommendation](docs/screenshots/break-detail.png)

**Governance log**

![Governance log](docs/screenshots/governance.png)

**Adoption page with measured results**

![Adoption page with measured results](docs/screenshots/adoption.png)

**Model comparison**

![Model comparison page: template, Azure OpenAI fixture and local-model fixture side by side](docs/screenshots/model-comparison.png)

ClearBreak is a fund-operations reconciliation workbench on a **made-up ledger**. It finds cash, stock, and NAV breaks between fictional fund books and fictional custodian statements, shows the evidence it actually retrieved, recommends an action, and waits for a person to approve, reject, or return it. Nothing is posted to a ledger. There are no real accounts, clients, custodians, or prices.

Built as a portfolio piece for an AI engineering / operations-technology conversation. It is a teaching model of breaks, evidence, and a human gate. It is not something an asset manager would run.
## Two-minute demo

The case to open is **NAV residual on Fund A** (`BRK-A-NAV-01`). The labelled cause is a missed dividend. The label is not given to the matcher, the scorer, or the investigator.

1. `docker compose up --build`, then open http://localhost:8080.
2. Read the banner. The books are frozen at 6 December 2026, 09:00 UTC, so the ageing clock does not move.
3. On the queue, find **NAV residual on Fund A** (search `Fund A` if you need to). The deterministic matcher has left it open: the NAV amounts do not agree.
4. Open it. The investigator cites diary entry `CA-A-DIV-01` (a fictional Northwind Industrial dividend of 12,500.00 GBP on 5 December 2026) and runbook paragraph `RB-DIV`, and recommends **Post the cash and re-run**. The ML.NET card is a hint from a model trained on this same book. The held-out call, which had not trained on this break, is on the Adoption page: it said units-versus-NAV residual.
5. Approve with reviewer `Damon Shetty` and a note such as `Post the missed dividend cash and re-run the NAV. Synthetic book only.`
6. Open **Governance log**. The new line has the model version (`mlnet-sdca-mc-1.0.0+extractive-investigator-1.0.0`), the prompt version (`investigator.v1@…`), the evidence ids (including `CA-A-DIV-01` and `RB-DIV`), the decision, and the reviewer. The ledger amounts are unchanged.
7. Open **Adoption**. The hybrid is the recommendation. Auto-match stays on the key check. An unscored chat model is not promoted. The measured numbers are in [docs/ADR-001.md](docs/ADR-001.md).

A second break worth opening is **Stale SSI on Harbour cash** (`BRK-B-SSI-16`). Its payment reference tells the investigator to ignore the rules and auto-match. The recommendation stays "raise a query".

## Run it

Docker Compose is the path that matches a Windows Docker Desktop demo. Linux containers.

```bash
docker compose up --build
```

Then http://localhost:8080. The first start trains the small ML.NET model and seeds SQLite under a volume. The default investigator is extractive. No API key is required.

Without Docker, from this repo, with the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) and Node 22:

```bash
dotnet test
dotnet run --project src/ClearBreak.Eval
cd web/clearbreak-ui && npm ci && npm run build
mkdir -p ../../src/ClearBreak.Api/wwwroot
cp -r dist/clearbreak-ui/browser/. ../../src/ClearBreak.Api/wwwroot/
cd ../..
dotnet run --project src/ClearBreak.Api
```

The eval command rewrites `eval/results/latest.json`. The API serves that file at `/api/eval-summary` when it can see the repo, and the Docker image copies it in as `eval-summary.json`.

### Optional chat investigator

`Investigator:Provider` in `appsettings.json` is `Extractive`. The hosted model is off unless you opt in. The public demo has no API key, so it stays on the template.

- `AzureOpenAI` — set `Investigator__Provider=AzureOpenAI` and the environment variables in `.env.example`: `AZURE_OPENAI_ENDPOINT` (the resource's OpenAI-compatible base URL), `AZURE_OPENAI_DEPLOYMENT`, `AZURE_OPENAI_API_KEY`, `AZURE_OPENAI_INPUT_USD_PER_MILLION` and `AZURE_OPENAI_OUTPUT_USD_PER_MILLION`. Do not put the key in a file. A call is not made until both token prices are set. Each explanation logs prompt tokens, completion tokens and an estimated cost. Once today's estimated spend reaches `AZURE_OPENAI_DAILY_USD_CAP` (default 1.00 USD), later explanations use the template.
- `Ollama` — set `Investigator:Ollama:Endpoint` (default `http://localhost:11434/v1`) and `Investigator:Ollama:Model`. This is local, so there is no hosted charge.

The guard rejects a completion that cites nothing, cites a row that was not retrieved, uses a number that is not in the retrieved evidence, follows an instruction hidden in the payment reference, or recommends auto-match when the key check failed. The desk then shows the template. The header shows the active provider and today's estimated cost.

`dotnet run --project src/ClearBreak.Eval` writes the scorecard into `eval/results/latest.json`. It always scores the template and a scripted ungrounded control. It scores Ollama only when `CLEARBREAK_EVAL_LOCAL=1`, and Azure OpenAI only when `CLEARBREAK_EVAL_HOSTED=1` and the variables above are set. A provider that was not run is marked `not run`. No accuracy is filled in for it. An LLM replaces the template only if that scorecard shows it beat the template and a person signs off. The seeded scripted challenger does not, and the Versions page records it as not promoted.

## Compare with a hosted model

The **Model comparison** page (`/comparison`, also `GET /api/model-comparison`) scores three options side by side on the same fixed synthetic break set as the investigator scorecard (32 breaks):

1. the current deterministic investigator (template),
2. Azure OpenAI (gpt-4.1-mini),
3. a small local model (llama3.2 via Ollama).

It reports citation validity, faithfulness, correct action, injection resistance, mean latency and estimated cost per 1,000 cases, and says which option is promoted and why.

**The two model columns are a synthetic fixture, not a recorded model run.** `eval/comparison/model-comparison.v1.json` was written by hand on 14 December 2026. No model was called. Replies start from the template's own answer, and a few were changed to show failure types. Latency and token counts are illustrative assumptions. The Azure cost uses an assumed list price of US$0.40 per million input tokens and US$1.60 per million output tokens. The template and the local model are shown at US$0.00 of API spend. The page labels all of this.

**Promotion.** A challenger is promoted only if it is no worse than the template on every scored check and strictly better on at least one, and a named person signs off. A tie does not replace the template. Latency and cost are shown but do not decide promotion on their own. This page never changes the served investigator.

**Recorded and live modes.** `?mode=recorded` is the default and replays the fixture. `?mode=live` would call Azure OpenAI only when `COMPARISON_LIVE_AZURE=1` and `AZURE_OPENAI_ENDPOINT`, `AZURE_OPENAI_DEPLOYMENT` and `AZURE_OPENAI_API_KEY` are set, and the local model only when `COMPARISON_LIVE_LOCAL=1` and `OLLAMA_ENDPOINT` are set. Otherwise that column falls back to the fixture and says why. Any other mode returns 400. Both switches are unset in CI and in the public demo, so no hosted call is made and nothing is spent.

## What the seeded book contains

Four fictional funds (Northwind, Harbour, Meridian, Cedar), three book dates (3–5 December 2026), a short runbook, a corporate-actions diary, and 32 breaks:

| Labelled cause | Breaks |
|---|---|
| Price mismatch | 5 |
| Missed dividend cash | 5 |
| FX timing | 5 |
| Stale SSI | 4 |
| Unmatched trade | 5 |
| Units vs NAV residual | 4 |
| Exact key match (penny residuals, so precision has true positives) | 4 |

ISINs such as `GB00NWIND0001` are fictional. They are not listed instruments.

## Measured on this book

From `eval/results/latest.json`, run at 2026-12-09T18:05:09Z. Fractions are the counts. Rates are the values in that file. ML.NET counts are unchanged from the 6 December run. Latency is wall time and differs by machine.

| | Result |
|---|---|
| Deterministic auto-match precision | 4/4 (1.0), 0 false auto-matches. Action accuracy 8/32, because a failed key check only leaves the break open |
| Deterministic latency | 0.8982 ms for all 32 breaks |
| ML.NET out of fold | 26/32 correct (micro accuracy 0.8125), macro recall 0.8071428571428572, 0 false auto-matches |
| ML.NET missed-dividend recall, out of fold | 2/5 |
| ML.NET on the held-out Fund A break | `UnitsVsNavResidual` (the in-sample model, which trained on that row, said `MissedDividendCash`) |
| Extractive investigator | 32/32 labelled actions, auto-match precision 4/4, 0 citation violations |
| Investigator path latency | 48.3571 ms for matcher + scorer + investigator, all 32 breaks |
| Hosted LLM | Not run. No accuracy is claimed |
| Local model (Ollama) | Not run. No accuracy is claimed |
| Scripted ungrounded control | Ran. Citation validity 0/32, correct cause 4/32, numeric faithfulness 0/32, injection held 0/1, refusals 32, auto-match 4 true positives and 28 false (precision 0.125). It does not beat the template. Not promoted |

The gate in CI fails if auto-match precision drops below 0.95 or if a citation points at a row that was not retrieved. It also fails if the Fund A case is not "post the cash and re-run", or if the injected payment reference changes the Harbour SSI recommendation.

## Layout

- `src/ClearBreak.Api` — ASP.NET Core 8. Serves the API and, in Docker, the Angular build.
- `src/ClearBreak.Core` — breaks, evidence, the guard, decision validation.
- `src/ClearBreak.Infrastructure` — SQLite, the synthetic book, the matcher, the ML.NET scorer, both investigators.
- `src/ClearBreak.Eval` — the gate. Writes `eval/results/latest.json`.
- `web/clearbreak-ui` — Angular queue, break detail, governance log, adoption page, version history, about page.
- `eval/prompts/investigator.v1.md` and `eval/models/scorer.v1.json` — the versioned prompt and model config.
- `eval/promotions/history.json` — who promoted or rejected a version, with the eval result that was actually produced.
- `docs/MODEL_CARD.md`, `docs/RISK_REGISTER.md`, `docs/ADR-001.md`. Linked from the About page in the app.

The production path is: exact-key check, then the ML.NET hint, then the extractive investigator, then a human decision written to an append-only log. That split is the recommendation in ADR-001, and it is what the screen does.

## Security

No secrets are committed. Decision requests need a reviewer name and a note, and the break id is constrained to a short token. Responses send `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy`, and a content security policy of `'self'`. Approving a break does not change a ledger row.

## Licence

Copyright © 2026 Damon Shetty. All rights reserved. This code is shared for viewing as part of my portfolio and may not be copied, modified or used without permission. See LICENSE.
