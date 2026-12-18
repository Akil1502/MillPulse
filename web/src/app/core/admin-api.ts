import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, throwError } from 'rxjs';
import { friendlyMessage, toFriendlyError } from './floor-api';
import { AuditAction, AuditPage, NewUser, Role, UserAccount } from './models';

/** A rejected form: a message per field, as the API's validation problem gives them. */
export class FieldErrors extends Error {
  constructor(
    readonly fields: Record<string, string[]>,
    message: string,
  ) {
    super(message);
  }
}

/** Accounts (managers) and the audit log (supervisors and managers). */
@Injectable({ providedIn: 'root' })
export class AdminApi {
  private readonly http = inject(HttpClient);

  users(): Observable<UserAccount[]> {
    return this.http.get<UserAccount[]>('/api/users').pipe(catchError(toFriendlyError));
  }

  createUser(user: NewUser): Observable<UserAccount> {
    return this.http.post<UserAccount>('/api/users', user).pipe(catchError(toFieldErrors));
  }

  changeRole(id: number, role: Role): Observable<UserAccount> {
    return this.http.put<UserAccount>(`/api/users/${id}/role`, { role }).pipe(catchError(toFriendlyError));
  }

  setActive(id: number, active: boolean): Observable<UserAccount> {
    return this.http
      .post<UserAccount>(`/api/users/${id}/${active ? 'reactivate' : 'deactivate'}`, null)
      .pipe(catchError(toFriendlyError));
  }

  audit(filter: { days: number; action?: AuditAction | ''; before?: number | null }): Observable<AuditPage> {
    let params = new HttpParams().set('days', filter.days);
    if (filter.action) {
      params = params.set('action', filter.action);
    }
    if (filter.before) {
      params = params.set('before', filter.before);
    }
    return this.http.get<AuditPage>('/api/audit', { params }).pipe(catchError(toFriendlyError));
  }
}

function toFieldErrors(error: HttpErrorResponse): Observable<never> {
  const fields = (error.error as { errors?: Record<string, string[]> } | null)?.errors;
  return throwError(() =>
    fields && error.status === 400
      ? new FieldErrors(lowerKeys(fields), Object.values(fields).flat()[0] ?? friendlyMessage(error))
      : new Error(friendlyMessage(error)),
  );
}

function lowerKeys(fields: Record<string, string[]>): Record<string, string[]> {
  return Object.fromEntries(Object.entries(fields).map(([key, value]) => [key.charAt(0).toLowerCase() + key.slice(1), value]));
}
