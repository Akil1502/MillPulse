import { Routes } from '@angular/router';
import { authGuard, signedOutGuard } from './core/auth-guard';

export const routes: Routes = [
  {
    path: '',
    title: 'Live floor · MillPulse',
    canActivate: [authGuard],
    loadComponent: () => import('./floor/floor-page').then((m) => m.FloorPage),
  },
  {
    path: 'reports',
    title: 'Shift report · MillPulse',
    canActivate: [authGuard],
    loadComponent: () => import('./reports/report-page').then((m) => m.ReportPage),
  },
  {
    path: 'compare',
    title: 'Compare shifts · MillPulse',
    canActivate: [authGuard],
    loadComponent: () => import('./compare/compare-page').then((m) => m.ComparePage),
  },
  {
    path: 'replay',
    title: 'Replay · MillPulse',
    canActivate: [authGuard],
    loadComponent: () => import('./replay/replay-page').then((m) => m.ReplayPage),
  },
  {
    path: 'maintenance',
    title: 'Maintenance · MillPulse',
    canActivate: [authGuard],
    loadComponent: () => import('./maintenance/maintenance-page').then((m) => m.MaintenancePage),
  },
  {
    path: 'operator',
    // No route title: the page sets its own, in the operator's language.
    canActivate: [authGuard],
    loadComponent: () => import('./operator/operator-page').then((m) => m.OperatorPage),
  },
  {
    path: 'users',
    title: 'Users · MillPulse',
    canActivate: [authGuard],
    data: { permission: 'manageUsers' },
    loadComponent: () => import('./users/users-page').then((m) => m.UsersPage),
  },
  {
    path: 'audit',
    title: 'Audit log · MillPulse',
    canActivate: [authGuard],
    data: { permission: 'viewAudit' },
    loadComponent: () => import('./audit/audit-page').then((m) => m.AuditPage),
  },
  {
    path: 'sign-in',
    // No route title: the page sets its own, in the chosen language.
    canActivate: [signedOutGuard],
    loadComponent: () => import('./sign-in/sign-in-page').then((m) => m.SignInPage),
  },
  { path: '**', redirectTo: '' },
];
