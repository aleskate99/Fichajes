import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

export interface AttendanceRecord {
  id: string;
  employeeId: string;
  employeeName: string;
  siteName: string;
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

@Injectable({ providedIn: 'root' })
export class AttendanceService {
  private readonly http = inject(HttpClient);

  getRecords(): Observable<AttendanceRecord[]> {
    return this.http.get<AttendanceRecord[]>('/api/attendance');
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
