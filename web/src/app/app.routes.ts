import { Routes } from '@angular/router';

export const routes: Routes = [
  {
    path: '',
    title: 'Live floor · MillPulse',
    loadComponent: () => import('./floor/floor-page').then((m) => m.FloorPage),
  },
  {
    path: 'reports',
    title: 'Shift report · MillPulse',
    loadComponent: () => import('./reports/report-page').then((m) => m.ReportPage),
  },
  {
    path: 'maintenance',
    title: 'Maintenance · MillPulse',
    loadComponent: () => import('./maintenance/maintenance-page').then((m) => m.MaintenancePage),
  },
  {
    path: 'operator',
    // No route title: the page sets its own, in the operator's language.
    loadComponent: () => import('./operator/operator-page').then((m) => m.OperatorPage),
  },
  { path: '**', redirectTo: '' },
];
