import { Routes } from '@angular/router';

export const routes: Routes = [
  {
    path: '',
    title: 'Live floor · MillPulse',
    loadComponent: () => import('./floor/floor-page').then((m) => m.FloorPage),
  },
  { path: '**', redirectTo: '' },
];
