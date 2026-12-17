import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError } from 'rxjs';
import { toFriendlyError } from './floor-api';
import { DowntimeEvent, SectionDowntime, StopCode } from './models';

@Injectable({ providedIn: 'root' })
export class DowntimeApi {
  private readonly http = inject(HttpClient);

  /** Stops in a section over the last hours, newest first. */
  list(sectionCode: string, hours = 8): Observable<SectionDowntime> {
    return this.http
      .get<SectionDowntime>('/api/downtime', { params: { section: sectionCode, hours } })
      .pipe(catchError(toFriendlyError));
  }

  confirmReason(id: number, code: StopCode): Observable<DowntimeEvent> {
    return this.http.put<DowntimeEvent>(`/api/downtime/${id}/reason`, { code }).pipe(catchError(toFriendlyError));
  }
}
