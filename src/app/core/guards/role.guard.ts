import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from '../services/auth.service';

/** Route-level convenience for admin-only screens. Every admin action is still checked by the API. */
export const adminGuard: CanActivateFn = async () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  // Wait for the profile, or opening /admin directly (or refreshing it) would bounce admins to the directory.
  await auth.waitForInitialization();
  const role = auth.profile()?.role;
  return role === 'community_admin' || role === 'platform_admin' ? true : router.createUrlTree(['/directory']);
};

export const unitManagerGuard: CanActivateFn = async () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  await auth.waitForInitialization();
  if (!auth.isAuthed() || !auth.profile()) return router.createUrlTree(['/login']);
  return auth.canAccessUnitAdmin() ? true : router.createUrlTree(['/directory']);
};

export const memberGuard: CanActivateFn = async () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  await auth.waitForInitialization();
  return auth.profile()?.role === 'member' ? true : router.createUrlTree(['/directory']);
};

export const messageParticipantGuard: CanActivateFn = async () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  await auth.waitForInitialization();
  const role = auth.profile()?.role;
  const eligible = (role === 'member' || role === 'community_admin') && auth.hasMessaging();
  return eligible ? true : router.createUrlTree(['/directory']);
};
