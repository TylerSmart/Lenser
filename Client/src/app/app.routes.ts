import { Routes } from '@angular/router';
import { authGuard, guestGuard } from './core/guards/auth.guard';
import { AppShellComponent } from './features/shell/app-shell/app-shell.component';

export const routes: Routes = [
  {
    path: 'login',
    loadComponent: () => import('./features/auth/login.component').then((m) => m.LoginComponent),
    canActivate: [guestGuard],
  },
  {
    path: '',
    component: AppShellComponent,
    canActivate: [authGuard],
    children: [
      {
        path: '',
        pathMatch: 'full',
        redirectTo: 'dashboard',
      },
      {
        path: 'dashboard',
        data: { fullWidth: true },
        loadComponent: () =>
          import('./features/dashboard/dashboard/dashboard.component').then(
            (m) => m.DashboardComponent,
          ),
      },
      {
        path: 'issues',
        data: { fullWidth: true },
        loadComponent: () =>
          import('./features/issues/issues-page/issues-page.component').then(
            (m) => m.IssuesPageComponent,
          ),
      },
      {
        path: 'issues/:id',
        data: { fullWidth: true },
        loadComponent: () =>
          import('./features/issues/issue-detail-page/issue-detail-page.component').then(
            (m) => m.IssueDetailPageComponent,
          ),
      },
      {
        path: 'explorer',
        data: { fullWidth: true },
        loadComponent: () =>
          import('./features/explorer/explorer-page/explorer-page.component').then(
            (m) => m.ExplorerPageComponent,
          ),
      },
      {
        path: 'traces',
        data: { fullWidth: true },
        loadComponent: () =>
          import('./features/traces/traces-page/traces-page.component').then(
            (m) => m.TracesPageComponent,
          ),
      },
      {
        path: 'traces/:traceId',
        data: { fullWidth: true },
        loadComponent: () =>
          import('./features/traces/trace-waterfall-page/trace-waterfall-page.component').then(
            (m) => m.TraceWaterfallPageComponent,
          ),
      },
      {
        path: 'applications',
        data: { fullWidth: true },
        loadComponent: () =>
          import('./features/applications/applications-page/applications-page.component').then(
            (m) => m.ApplicationsPageComponent,
          ),
      },
      {
        path: 'settings',
        loadComponent: () =>
          import('./features/settings/settings-page/settings-page.component').then(
            (m) => m.SettingsPageComponent,
          ),
      },
    ],
  },
  {
    path: '**',
    redirectTo: 'dashboard',
  },
];
