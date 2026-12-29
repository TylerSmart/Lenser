import { Routes } from '@angular/router';
import { APP_NAME } from './app.branding';
import { authGuard, guestGuard } from './core/guards/auth.guard';

export const routes: Routes = [
  {
    path: 'login',
    loadComponent: () => import('./features/auth/login.component').then((m) => m.LoginComponent),
    canActivate: [guestGuard],
  },
  {
    path: 'about',
    loadComponent: () =>
      import('./features/legal/legal-page/legal-page.component').then((m) => m.LegalPageComponent),
    data: { page: 'about' },
    title: `${APP_NAME} | About`,
  },
  {
    path: 'privacy',
    loadComponent: () =>
      import('./features/legal/legal-page/legal-page.component').then((m) => m.LegalPageComponent),
    data: { page: 'privacy' },
    title: `${APP_NAME} | Privacy Policy`,
  },
  {
    path: 'terms',
    loadComponent: () =>
      import('./features/legal/legal-page/legal-page.component').then((m) => m.LegalPageComponent),
    data: { page: 'terms' },
    title: `${APP_NAME} | Terms of Service`,
  },
  {
    path: 'oauth/authorize',
    loadComponent: () =>
      import('./features/oauth-consent/oauth-consent/oauth-consent.component').then(
        (m) => m.OAuthConsentComponent,
      ),
    canActivate: [authGuard],
  },
  {
    path: '',
    loadComponent: () =>
      import('./features/shell/app-shell/app-shell.component').then((m) => m.AppShellComponent),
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
        path: 'hosts',
        data: { fullWidth: true },
        loadComponent: () =>
          import('./features/hosts/hosts-page/hosts-page.component').then(
            (m) => m.HostsPageComponent,
          ),
      },
      {
        path: 'hosts/:id',
        data: { fullWidth: true },
        loadComponent: () =>
          import('./features/hosts/host-detail-page/host-detail-page.component').then(
            (m) => m.HostDetailPageComponent,
          ),
      },
      {
        path: 'live-tail',
        data: { fullWidth: true },
        loadComponent: () =>
          import('./features/live-tail/live-tail-page/live-tail-page.component').then(
            (m) => m.LiveTailPageComponent,
          ),
      },
      {
        path: 'security',
        data: { fullWidth: true },
        loadComponent: () =>
          import('./features/security/security-radar-page/security-radar-page.component').then(
            (m) => m.SecurityRadarPageComponent,
          ),
      },
      {
        path: 'alarms',
        data: { fullWidth: true },
        loadComponent: () =>
          import('./features/alarms/alarms-page/alarms-page.component').then(
            (m) => m.AlarmsPageComponent,
          ),
      },
      {
        path: 'monitors',
        data: { fullWidth: true },
        loadComponent: () =>
          import('./features/synthetics/monitors-page/monitors-page.component').then(
            (m) => m.MonitorsPageComponent,
          ),
      },
      {
        path: 'monitors/:id',
        data: { fullWidth: true },
        loadComponent: () =>
          import('./features/synthetics/monitor-detail-page/monitor-detail-page.component').then(
            (m) => m.MonitorDetailPageComponent,
          ),
      },
      {
        path: 'settings',
        data: { fullWidth: true },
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
