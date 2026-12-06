import { Component, OnInit, inject, signal } from '@angular/core';
import { DecimalPipe } from '@angular/common';
import { ApiService, EvalSummary } from './api.service';

@Component({
  selector: 'app-adoption',
  imports: [DecimalPipe],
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
}
