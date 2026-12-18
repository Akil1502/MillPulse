import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError } from 'rxjs';
import { toFriendlyError } from './floor-api';
import { Alert, NewWorkOrder, ReliabilityReport, WorkOrder } from './models';

/** Alerts, work orders and reliability figures. */
@Injectable({ providedIn: 'root' })
export class MaintenanceApi {
  private readonly http = inject(HttpClient);

  /** Open alerts, or with `open` false every alert raised in the last `hours`. */
  alerts(open = true, hours = 24): Observable<Alert[]> {
    return this.http.get<Alert[]>('/api/alerts', { params: { open, hours } }).pipe(catchError(toFriendlyError));
  }

  acknowledge(id: number): Observable<Alert> {
    return this.http.post<Alert>(`/api/alerts/${id}/acknowledge`, null).pipe(catchError(toFriendlyError));
  }

  escalate(id: number): Observable<Alert> {
    return this.http.post<Alert>(`/api/alerts/${id}/escalate`, null).pipe(catchError(toFriendlyError));
  }

  raiseWorkOrder(alertId: number): Observable<WorkOrder> {
    return this.http.post<WorkOrder>(`/api/alerts/${alertId}/work-order`, null).pipe(catchError(toFriendlyError));
  }

  /** Work orders still to do, and those completed in the last `days`. */
  workOrders(days = 7): Observable<WorkOrder[]> {
    return this.http.get<WorkOrder[]>('/api/work-orders', { params: { days } }).pipe(catchError(toFriendlyError));
  }

  createWorkOrder(order: NewWorkOrder): Observable<WorkOrder> {
    return this.http.post<WorkOrder>('/api/work-orders', order).pipe(catchError(toFriendlyError));
  }

  startWorkOrder(id: number): Observable<WorkOrder> {
    return this.http.post<WorkOrder>(`/api/work-orders/${id}/start`, null).pipe(catchError(toFriendlyError));
  }

  completeWorkOrder(id: number, notes: string): Observable<WorkOrder> {
    return this.http
      .post<WorkOrder>(`/api/work-orders/${id}/complete`, { notes: notes.trim() || null })
      .pipe(catchError(toFriendlyError));
  }

  reliability(days = 7): Observable<ReliabilityReport> {
    return this.http
      .get<ReliabilityReport>('/api/maintenance/reliability', { params: { days } })
      .pipe(catchError(toFriendlyError));
  }
}
