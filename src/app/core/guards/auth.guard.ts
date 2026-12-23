import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from '../services/auth.service';

/** Blocks unauthenticated access. This is a UX convenience only — the API is the real gate. */
export const authGuard: CanActivateFn = async () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  await auth.waitForInitialization();
  return auth.isAuthed() ? true : router.createUrlTree(['/login']);
};
