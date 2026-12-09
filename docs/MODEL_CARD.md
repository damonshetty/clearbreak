# Model card — ClearBreak break scorer

This card describes the model that is actually wired into the workbench. The numbers are from the eval run committed in `eval/results/latest.json` (`evaluatedAt` 2026-12-09T18:05:09Z). The ML.NET counts match the 6 December run. Re-run `dotnet run --project src/ClearBreak.Eval` to reproduce them. Latency is the wall time of that process and is not a release gate.

## Model

| Field | Value |
|---|---|
| Name | ClearBreak break-cause scorer |
| Version | `mlnet-sdca-mc-1.0.0` |
| Algorithm | ML.NET `SdcaMaximumEntropy` (multiclass, seed 42) |
| Config | `eval/models/scorer.v1.json` |
| Prompt paired with the desk | `investigator.v1` (`40a7f2938e78819b707715c445ff2e669e704715921467a448ac228a534695e2`) |
| Investigator in this run | `extractive-investigator-1.0.0` (no API key, no tokens) |

The scorer reads break economics only: break type, log amount delta, log quantity delta, absolute price delta, account mismatch, currency mismatch, value-date gap, a one-sided quantity flag, and ageing in days. It does not read the corporate-actions diary, the runbook, the payment reference, or the labelled cause.

## Intended use

Rank a likely cause on a synthetic break so an operations reviewer can see a second opinion next to the deterministic key check and the cited investigator. The suggested action is a display. It is not allowed to auto-match or to post cash.

## Out of scope

This is not a valuation model, a NAV pricing model, or a fund-accounting system. It was not trained on real funds, clients, custodians, or prices. The instruments and ISINs in the ledger are fictional. Do not use the score to move cash or to sign off a real NAV.

## Training data

The training population is the whole synthetic book: 32 labelled breaks across three book dates (3, 4 and 5 December 2026) and four fictional funds.

| Cause | Rows |
|---|---|
| Price mismatch | 5 |
| Missed dividend cash | 5 |
| FX timing | 5 |
| Stale SSI | 4 |
| Unmatched trade | 5 |
| Units vs NAV residual | 4 |
| Exact key match (control) | 4 |

The four exact-key rows are penny residuals inside a 0.05 amount tolerance. They exist so auto-match precision has true positives. The other 28 are real exceptions on this book.

## Metrics from the eval run

Out-of-fold (5 stratified folds, every row predicted once from a model that did not train on it) is the figure to quote. In-sample is the model the workbench actually serves, trained on all 32 rows, and it is optimistic. The held-out slice is one stratified row from each cause (7 rows, seed 42).

| Slice | Correct | Micro accuracy | Macro recall | False auto-matches |
|---|---|---|---|---|
| In-sample (all 32) | 30/32 | 0.9375 | 0.9357142857142857 | 0 |
| Held-out (7) | 5/7 | 0.7142857142857143 | 0.7142857142857143 | 0 |
| Out of fold (32) | 26/32 | 0.8125 | 0.8071428571428572 | 0 |

Out-of-fold recall by cause:

| Cause | Recall |
|---|---|
| Exact key match | 3/4 |
| FX timing | 5/5 |
| Missed dividend cash | 2/5 |
| Price mismatch | 5/5 |
| Stale SSI | 4/4 |
| Units vs NAV residual | 2/4 |
| Unmatched trade | 5/5 |

The demo break `BRK-A-NAV-01` (NAV residual on Fund A, labelled missed dividend cash) was in the held-out slice. The held-out model called it `UnitsVsNavResidual`. The in-sample model, which had trained on that same break, called it `MissedDividendCash`. That gap is memorisation of a row the features cannot otherwise separate from an unexplained NAV residual: both are NAV breaks with matching units, matching accounts, and a cash-sized amount gap. The diary is what distinguishes them, and the scorer never sees the diary.

Auto-match precision on the out-of-fold slice was 3/3. The one exact-key miss was a false negative, not a false auto-match. False auto-match rate was 0/32 out of fold and 0/7 on the holdout.

## Limitations

- Thirty-two synthetic rows. The out-of-fold recall for missed dividends is 2/5. That is not a production accuracy claim.
- Several causes are linearly separable from the break economics (price, SSI, one-sided trades, FX). The interesting confusion is missed dividend versus unexplained NAV, and the model does not resolve it reliably.
- In-sample accuracy of 30/32 must not be quoted as generalization.
- There is no fairness analysis across people, because the book has no people.
- The model is refit in-process from the seed at startup. There is no separate trained artefact and no drift monitor. A change to the seed changes the model.

## Human oversight

The workbench shows the suggestion beside the matcher and the investigator. Posting, querying, and matching still require a reviewer note. The governance log stores the model version that was on screen.

## The investigator this card sits next to

On the same run the extractive investigator, which may cite only retrieved ledger rows, diary entries, and runbook paragraphs, recommended the labelled action on 32/32 breaks, with 0 citations outside the retrieved set. It recommended posting the Fund A cash. That behaviour is specified in `docs/ADR-001.md`. The scorecard in the eval file also compares an optional local model and an optional hosted model. In the committed run those two are marked not run. No accuracy, latency or cost is claimed for them. A scripted ungrounded control was run and was not promoted.
