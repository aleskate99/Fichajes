import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

export interface AttendanceRecord {
  id: string;
  employeeId: string;
  employeeName: string;
  siteName: string;
  worksiteId: number;
  clockIn: string;
  clockOut: string | null;
  breakStartedAt: string | null;
  breakDurationSeconds: number;
}

export interface Worksite {
  id: number;
  name: string;
  location: string | null;
  isActive: boolean;
}

export interface AttendanceChangeRequest {
  id: string;
  employeeId: string;
  employeeName: string;
  attendanceRecordId: string | null;
  originalClockIn: string | null;
  originalClockOut: string | null;
  originalWorksiteId: number | null;
  originalWorksiteName: string | null;
  worksiteId: number;
  worksiteName: string;
  clockIn: string;
  clockOut: string;
  reason: string;
  status: 'Pendiente' | 'Aprobada' | 'Rechazada';
  submittedAtUtc: string;
  reviewedAtUtc: string | null;
  reviewedByName: string | null;
  reviewNote: string | null;
}

@Injectable({ providedIn: 'root' })
export class AttendanceService {
  private readonly http = inject(HttpClient);

  getRecords(): Observable<AttendanceRecord[]> {
    return this.http.get<AttendanceRecord[]>('/api/attendance');
  }

  getChangeRequests(): Observable<AttendanceChangeRequest[]> {
    return this.http.get<AttendanceChangeRequest[]>('/api/attendance/change-requests');
  }

  createChangeRequest(request: {
    attendanceRecordId: string | null;
    worksiteId: number;
    clockIn: string;
    clockOut: string;
    reason: string;
  }): Observable<AttendanceChangeRequest> {
    return this.http.post<AttendanceChangeRequest>('/api/attendance/change-requests', request);
  }

  getWorksites(): Observable<Worksite[]> {
    return this.http.get<Worksite[]>('/api/worksites');
  }

  clockIn(worksiteId: number): Observable<AttendanceRecord> {
    return this.http.post<AttendanceRecord>('/api/attendance/clock-in', { worksiteId });
  }

  clockOut(): Observable<AttendanceRecord> {
    return this.http.post<AttendanceRecord>('/api/attendance/clock-out', {});
  }

  startBreak(): Observable<AttendanceRecord> {
    return this.http.post<AttendanceRecord>('/api/attendance/break-start', {});
  }

  endBreak(): Observable<AttendanceRecord> {
    return this.http.post<AttendanceRecord>('/api/attendance/break-end', {});
  }
}
