import { Routes } from '@angular/router';

export const routes: Routes = [
  {
    path: 'dashboard',
    loadComponent: () =>
      import('./features/dashboard/dashboard.component').then(
        (module) => module.DashboardComponent,
      ),
    title: 'Overview · SAP B1 Companion',
  },
  {
    path: 'items',
    loadComponent: () =>
      import('./features/item-lookup/item-lookup.component').then(
        (module) => module.ItemLookupComponent,
      ),
    title: 'Item Lookup · SAP B1 Companion',
  },
  {
    path: 'sales-orders',
    loadComponent: () =>
      import('./features/sales-orders/sales-orders.component').then(
        (module) => module.SalesOrdersComponent,
      ),
    title: 'Sales Orders · SAP B1 Companion',
  },
  {
    path: 'diagnostics',
    loadComponent: () =>
      import('./features/diagnostics/diagnostics.component').then(
        (module) => module.DiagnosticsComponent,
      ),
    title: 'Diagnostics · SAP B1 Companion',
  },
  {
    path: 'reports',
    loadComponent: () =>
      import('./features/reports/reports.component').then((module) => module.ReportsComponent),
    title: 'Reports · SAP B1 Companion',
  },
  { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
  { path: '**', redirectTo: 'dashboard' },
];
