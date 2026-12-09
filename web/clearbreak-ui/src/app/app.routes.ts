import { Routes } from '@angular/router';
import { AboutComponent } from './about.component';
import { AdoptionComponent } from './adoption.component';
import { DetailComponent } from './detail.component';
import { GovernanceComponent } from './governance.component';
import { QueueComponent } from './queue.component';
import { VersionsComponent } from './versions.component';

export const routes: Routes = [
  { path: '', component: QueueComponent },
  { path: 'breaks/:id', component: DetailComponent },
  { path: 'governance', component: GovernanceComponent },
  { path: 'adoption', component: AdoptionComponent },
  { path: 'versions', component: VersionsComponent },
  { path: 'about', component: AboutComponent },
  { path: '**', redirectTo: '' }
];
