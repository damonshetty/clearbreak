import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ApiService, QueueItem, gapLabel } from './api.service';

@Component({
  selector: 'app-queue',
  imports: [FormsModule, RouterLink],
  templateUrl: './queue.component.html'
})
export class QueueComponent implements OnInit {
  private readonly api = inject(ApiService);
  readonly rows = signal<QueueItem[]>([]);
  fund = '';
  type = '';
  status = '';
  q = '';
  readonly gapLabel = gapLabel;

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.api.breaks({
      fund: this.fund,
      type: this.type,
      status: this.status,
      q: this.q.trim()
    }).subscribe((rows) => this.rows.set(rows));
  }
}
