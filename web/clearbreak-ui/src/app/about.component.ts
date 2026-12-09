import { NgTemplateOutlet } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { ApiService, DocPage } from './api.service';

@Component({
  selector: 'app-about',
  imports: [NgTemplateOutlet],
  templateUrl: './about.component.html'
})
export class AboutComponent implements OnInit {
  private readonly api = inject(ApiService);
  readonly card = signal<DocPage | null>(null);
  readonly register = signal<DocPage | null>(null);

  ngOnInit(): void {
    this.api.doc('model-card').subscribe((page) => this.card.set(page));
    this.api.doc('register').subscribe((page) => this.register.set(page));
  }

  parts(text: string | null | undefined): { code: boolean; text: string }[] {
    const value = text ?? '';
    return value.split('`').map((part, index) => ({ code: index % 2 === 1, text: part }));
  }
}
