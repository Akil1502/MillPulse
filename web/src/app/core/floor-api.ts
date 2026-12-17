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

  restorePower(): Observable<ScenarioResult> {
    return this.http.post<ScenarioResult>('/api/scenarios/restore', {}).pipe(catchError(toFriendlyError));
  }
}

/** Turns an HTTP failure into a sentence a person can act on, using the API's problem details when present. */
export function toFriendlyError(error: HttpErrorResponse): Observable<never> {
  const problem = error.error as { title?: string; detail?: string } | null;
  let message: string;
  if (error.status === 0) {
    message = 'Cannot reach the MillPulse API. Check that it is running.';
  } else if (error.status === 429) {
    message = 'Too many demo actions in a minute. Wait a moment and try again.';
  } else if (problem?.detail) {
    message = problem.detail;
  } else if (problem?.title) {
    message = problem.title;
  } else {
    message = `The request failed (HTTP ${error.status}).`;
  }
  return throwError(() => new Error(message));
}
