import { CanActivateFn, Router } from '@angular/router';
import { inject } from '@angular/core';
import { AuthService } from './auth.service';

export const requireLogin: CanActivateFn = () => {
  const auth = inject(AuthService);
  return auth.isAuthenticated() || inject(Router).createUrlTree(['/login']);
};

export const requireAdmin: CanActivateFn = () => {
  const auth = inject(AuthService);
  if (auth.hasRole('Admin')) return true;
  return auth.isAuthenticated()
    ? inject(Router).createUrlTree(['/'])
    : inject(Router).createUrlTree(['/login']);
};
