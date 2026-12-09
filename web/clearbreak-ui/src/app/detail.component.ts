import { DecimalPipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ApiService, BreakDetail, gapLabel, usd } from './api.service';

@Component({
  selector: 'app-detail',
  imports: [FormsModule, RouterLink, DecimalPipe],
  templateUrl: './detail.component.html'
})
export class DetailComponent implements OnInit {
  private readonly api = inject(ApiService);
  private readonly route = inject(ActivatedRoute);
  readonly detail = signal<BreakDetail | null>(null);
  readonly error = signal('');
  readonly saved = signal(false);
  reviewer = '';
  note = '';
  readonly gapLabel = gapLabel;
  readonly usd = usd;

  ngOnInit(): void {
    this.route.paramMap.subscribe((params) => {
      const id = params.get('id');
      if (!id) {
        return;
      }
      this.saved.set(false);
      this.api.detail(id).subscribe((detail) => this.detail.set(detail));
    });
  }

  ready(): boolean {
    return this.reviewer.trim().length >= 2 && this.note.trim().length >= 3;
  }

  decide(decision: 'Approve' | 'Reject' | 'Return'): void {
    const current = this.detail();
    if (!current || !this.ready()) {
      this.error.set('Enter your name and a note of at least 3 characters.');
      return;
    }
    this.error.set('');
    this.api.decide(current.summary.id, this.reviewer.trim(), decision, this.note.trim()).subscribe({
      next: () => {
        this.saved.set(true);
        this.api.detail(current.summary.id).subscribe((detail) => this.detail.set(detail));
      },
      error: (err) => {
        const errors = err?.error?.errors as Record<string, string[]> | undefined;
        const first = errors ? Object.values(errors).flat()[0] : null;
        this.error.set(first || err?.error?.detail || 'The decision was not recorded.');
      }
    });
  }
}
