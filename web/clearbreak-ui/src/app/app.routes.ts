import { Routes } from '@angular/router';
import { AdoptionComponent } from './adoption.component';
import { DetailComponent } from './detail.component';
import { GovernanceComponent } from './governance.component';
import { QueueComponent } from './queue.component';

export const routes: Routes = [
  { path: '', component: QueueComponent },
  { path: 'breaks/:id', component: DetailComponent },
  { path: 'governance', component: GovernanceComponent },
  { path: 'adoption', component: AdoptionComponent },
  { path: '**', redirectTo: '' }
];
