import { HttpInterceptorFn, HttpErrorResponse } from '@angular/common/http';
import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { AuthService } from './auth';
import { Permission } from './models';

/**
 * Lets a signed-in user in, if their role has the route's permission (route data `permission`). Anyone else goes
 * to sign-in, and comes back afterwards.
 */
export const authGuard: CanActivateFn = async (route, state) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  const me = await auth.ensureLoaded();
  if (!me) {
    return router.createUrlTree(['/sign-in'], { queryParams: { returnUrl: state.url } });
  }
  const needed = route.data['permission'] as Permission | undefined;
  return !needed || me.permissions.includes(needed) ? true : router.createUrlTree(['/']);
};

/** Sends a signed-out visitor straight past the sign-in page when they are already signed in. */
export const signedOutGuard: CanActivateFn = async () => {
  const me = await inject(AuthService).ensureLoaded();
  return me ? inject(Router).createUrlTree(['/']) : true;
};

/** A 401 from the API means the session has ended: go to sign-in. Sign-in calls handle their own 401s. */
export const sessionInterceptor: HttpInterceptorFn = (request, next) => {
  const auth = inject(AuthService);
  return next(request).pipe(
    catchError((error: unknown) => {
      if (error instanceof HttpErrorResponse && error.status === 401 && !request.url.startsWith('/api/auth/')) {
        auth.sessionEnded();
      }
      return throwError(() => error);
    }),
  );
};
