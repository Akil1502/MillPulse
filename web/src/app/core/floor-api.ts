import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, throwError } from 'rxjs';
import { FloorLayout, ScenarioResult } from './models';

@Injectable({ providedIn: 'root' })
export class FloorApi {
  private readonly http = inject(HttpClient);

  getLayout(): Observable<FloorLayout> {
    return this.http.get<FloorLayout>('/api/floor').pipe(catchError(toFriendlyError));
  }

  cutPower(sectionCode: string, durationSeconds: number): Observable<ScenarioResult> {
    return this.http
      .post<ScenarioResult>('/api/scenarios/power-cut', { sectionCode, durationSeconds })
      .pipe(catchError(toFriendlyError));
  }

  /** Gives one machine a motor fault: it heats up for a few minutes, then trips until a work order repairs it. */
  overheat(machineCode: string): Observable<ScenarioResult> {
    return this.http
      .post<ScenarioResult>('/api/scenarios/overheat', { machineCode })
      .pipe(catchError(toFriendlyError));
  }

  /** Moves a section's humidity by `change` points for a while; end breaks follow a few minutes later. */
  driftHumidity(sectionCode: string, change: number, durationSeconds: number): Observable<ScenarioResult> {
    return this.http
      .post<ScenarioResult>('/api/scenarios/humidity', { sectionCode, change, durationSeconds })
      .pipe(catchError(toFriendlyError));
  }

  restorePower(): Observable<ScenarioResult> {
    return this.http.post<ScenarioResult>('/api/scenarios/restore', {}).pipe(catchError(toFriendlyError));
  }
}

/** Turns an HTTP failure into a sentence a person can act on, using the API's problem details when present. */
export function friendlyMessage(error: unknown): string {
  if (!(error instanceof HttpErrorResponse)) {
    return error instanceof Error ? error.message : 'Something went wrong.';
  }
  const problem = error.error as { title?: string; detail?: string } | null;
  if (error.status === 0) {
    return 'Cannot reach the MillPulse API. Check that it is running.';
  }
  if (error.status === 429) {
    return 'Too many attempts in a minute. Wait a moment and try again.';
  }
  if (error.status === 403) {
    return 'Your role does not allow this.';
  }
  return problem?.detail ?? problem?.title ?? `The request failed (HTTP ${error.status}).`;
}

export function toFriendlyError(error: HttpErrorResponse): Observable<never> {
  return throwError(() => new Error(friendlyMessage(error)));
}
