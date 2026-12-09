import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { ApiService, Health, usd } from './api.service';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  templateUrl: './app.component.html'
})
export class AppComponent implements OnInit {
  private readonly api = inject(ApiService);
  readonly health = signal<Health | null>(null);
  readonly usd = usd;

  ngOnInit(): void {
    this.api.health().subscribe((health) => this.health.set(health));
  }
}
