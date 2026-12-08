import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { ApiService, GovernanceEntry } from './api.service';

@Component({
  selector: 'app-governance',
  imports: [RouterLink],
  templateUrl: './governance.component.html'
})
export class GovernanceComponent implements OnInit {
  private readonly api = inject(ApiService);
  private readonly route = inject(ActivatedRoute);
  readonly rows = signal<GovernanceEntry[]>([]);
  breakId = '';

  ngOnInit(): void {
    this.route.queryParamMap.subscribe((params) => {
      this.breakId = params.get('breakId') ?? '';
      this.api.governance(this.breakId || undefined).subscribe((rows) => this.rows.set(rows));
    });
  }
}
