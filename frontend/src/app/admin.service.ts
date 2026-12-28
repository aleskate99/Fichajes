import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { AttendanceChangeRequest, AttendanceRecord, Worksite } from './attendance.service';

export interface WorkerAccount {
  id: string;
  fullName: string;
  email: string;
  isActive: boolean;
  roles: string[];
  profilePhoto: string | null;
}

export interface AttendanceAuditEntry {
  id: string;
  attendanceRecordId: string | null;
  employeeId: string;
  employeeName: string;
  actorName: string;
  actorRole: string;
  action: string;
  details: string;
  occurredAtUtc: string;
}

@Injectable({ providedIn: 'root' })
export class AdminService {
  private readonly http = inject(HttpClient);

  getWorksites(): Observable<Worksite[]> {
    return this.http.get<Worksite[]>('/api/admin/worksites');
  }

  createWorksite(name: string, location: string): Observable<Worksite> {
    return this.http.post<Worksite>('/api/admin/worksites', { name, location });
  }

  updateWorksite(id: number, values: Partial<Pick<Worksite, 'name' | 'location' | 'isActive'>>): Observable<Worksite> {
    return this.http.put<Worksite>(`/api/admin/worksites/${id}`, values);
  }

  deleteWorksite(id: number): Observable<void> {
    return this.http.delete<void>(`/api/admin/worksites/${id}`);
  }

  getWorkers(): Observable<WorkerAccount[]> {
    return this.http.get<WorkerAccount[]>('/api/admin/workers');
  }

  getAttendance(filters: { from: string; to: string; workerId: string; worksiteId: string }): Observable<AttendanceRecord[]> {
    let params = new HttpParams();
    if (filters.from) {
      const start = new Date(`${filters.from}T00:00:00`);
      params = params.set('from', start.toISOString());
    }
    if (filters.to) {
      const endExclusive = new Date(`${filters.to}T00:00:00`);
      endExclusive.setDate(endExclusive.getDate() + 1);
      params = params.set('to', endExclusive.toISOString());
    }
    if (filters.workerId) params = params.set('workerId', filters.workerId);
    if (filters.worksiteId) params = params.set('worksiteId', filters.worksiteId);
    return this.http.get<AttendanceRecord[]>('/api/admin/attendance', { params });
  }

  getCurrentAttendance(): Observable<AttendanceRecord[]> {
    return this.http.get<AttendanceRecord[]>('/api/admin/attendance/current');
  }

  getAttendanceChangeRequests(): Observable<AttendanceChangeRequest[]> {
    return this.http.get<AttendanceChangeRequest[]>('/api/admin/attendance-change-requests');
  }

  getAttendanceAudit(filters: { from: string; to: string; workerId: string }): Observable<AttendanceAuditEntry[]> {
    let params = new HttpParams();
    if (filters.from) {
      params = params.set('from', new Date(`${filters.from}T00:00:00`).toISOString());
    }
    if (filters.to) {
      const endExclusive = new Date(`${filters.to}T00:00:00`);
      endExclusive.setDate(endExclusive.getDate() + 1);
      params = params.set('to', endExclusive.toISOString());
    }
    if (filters.workerId) params = params.set('workerId', filters.workerId);
    return this.http.get<AttendanceAuditEntry[]>('/api/admin/attendance-audit', { params });
  }

  reviewAttendanceChangeRequest(id: string, approve: boolean, note: string): Observable<AttendanceChangeRequest> {
    return this.http.post<AttendanceChangeRequest>(`/api/admin/attendance-change-requests/${id}/review`, { approve, note });
  }

  createWorker(email: string, fullName: string, password: string): Observable<WorkerAccount> {
    return this.http.post<WorkerAccount>('/api/admin/workers', { email, fullName, password });
  }

  setWorkerActive(id: string, isActive: boolean): Observable<WorkerAccount> {
    return this.http.put<WorkerAccount>(`/api/admin/workers/${id}/active`, { isActive });
  }
}
