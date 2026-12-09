import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiService, PromotionHistory } from './api.service';

@Component({
  selector: 'app-versions',
  imports: [RouterLink],
  templateUrl: './versions.component.html'
})
export class VersionsComponent implements OnInit {
  private readonly api = inject(ApiService);
  readonly history = signal<PromotionHistory | null>(null);

  ngOnInit(): void {
    this.api.versions().subscribe((history) => this.history.set(history));
  }
}
