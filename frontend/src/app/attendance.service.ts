import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

export interface AttendanceRecord {
  id: string;
  employeeName: string;
  siteName: string;
  clockIn: string;
  clockOut: string | null;
  breakStartedAt: string | null;
  breakDurationSeconds: number;
}

@Injectable({ providedIn: 'root' })
export class AttendanceService {
  private readonly http = inject(HttpClient);

  getRecords(employeeName: string): Observable<AttendanceRecord[]> {
    return this.http.get<AttendanceRecord[]>('/api/attendance', {
      params: { employeeName },
    });
  }

  clockIn(employeeName: string, siteName: string): Observable<AttendanceRecord> {
    return this.http.post<AttendanceRecord>('/api/attendance/clock-in', { employeeName, siteName });
  }

  clockOut(employeeName: string): Observable<AttendanceRecord> {
    return this.http.post<AttendanceRecord>('/api/attendance/clock-out', { employeeName });
  }

  startBreak(employeeName: string): Observable<AttendanceRecord> {
    return this.http.post<AttendanceRecord>('/api/attendance/break-start', { employeeName });
  }

  endBreak(employeeName: string): Observable<AttendanceRecord> {
    return this.http.post<AttendanceRecord>('/api/attendance/break-end', { employeeName });
  }
}
