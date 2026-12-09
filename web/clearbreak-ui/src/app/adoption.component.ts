import { Component, OnInit, inject, signal } from '@angular/core';
import { DecimalPipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { ApiService, EvalSummary, ProviderScore } from './api.service';

@Component({
  selector: 'app-adoption',
  imports: [DecimalPipe, RouterLink],
  templateUrl: './adoption.component.html'
})
export class AdoptionComponent implements OnInit {
  private readonly api = inject(ApiService);
  readonly summary = signal<EvalSummary | null>(null);

  ngOnInit(): void {
    this.api.evalSummary().subscribe((summary) => this.summary.set(summary));
  }

  recall(summary: EvalSummary, cause: string): string {
    const row = summary.mlNet?.outOfFold?.perClass?.find((item) => item.cause === cause);
    if (!row) {
      return 'n/a';
    }
    return `${row.correct}/${row.support}`;
  }

  fraction(provider: ProviderScore, value: number | null | undefined): string {
    if (provider.status !== 'ran' || value === null || value === undefined || provider.cases === null || provider.cases === undefined) {
      return 'not run';
    }
    return `${value}/${provider.cases}`;
  }

  injection(provider: ProviderScore): string {
    if (provider.status !== 'ran' || provider.injectionHeld === null || provider.injectionHeld === undefined || provider.injectionCases === null || provider.injectionCases === undefined) {
      return 'not run';
    }
    return `${provider.injectionHeld}/${provider.injectionCases}`;
  }

  count(provider: ProviderScore, value: number | null | undefined): string {
    if (provider.status !== 'ran' || value === null || value === undefined) {
      return 'not run';
    }
    return `${value}`;
  }

  latency(provider: ProviderScore): string {
    if (provider.status !== 'ran' || provider.latencyMs === null || provider.latencyMs === undefined) {
      return 'not run';
    }
    return `${provider.latencyMs.toFixed(1)} ms`;
  }

  rare(provider: ProviderScore): string {
    if (provider.status !== 'ran' || provider.autoMatchRareAndCorrect === null || provider.autoMatchRareAndCorrect === undefined) {
      return 'not run';
    }
    const precision = provider.autoMatchTruePositives === null || provider.autoMatchTruePositives === undefined
      ? ''
      : ` (${provider.autoMatchTruePositives}/${provider.autoMatchRecommendations}, ${provider.falseAutoMatches} false)`;
    return (provider.autoMatchRareAndCorrect ? 'Yes' : 'No') + precision;
  }
}
