import { Routes } from '@angular/router';
import { AttendanceComponent } from './attendance.component';
import { AdminComponent } from './admin.component';
import { LoginComponent } from './login.component';
import { requireAdmin, requireLogin } from './auth.guard';

export const routes: Routes = [
  { path: 'login', component: LoginComponent },
  { path: 'admin', component: AdminComponent, canActivate: [requireAdmin] },
  { path: '', component: AttendanceComponent, canActivate: [requireLogin] },
  { path: '**', redirectTo: '' },
];
