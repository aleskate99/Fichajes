import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { Worksite } from './attendance.service';

export interface WorkerAccount {
  id: string;
  fullName: string;
  email: string;
  isActive: boolean;
  roles: string[];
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

  createWorker(email: string, fullName: string, password: string): Observable<WorkerAccount> {
    return this.http.post<WorkerAccount>('/api/admin/workers', { email, fullName, password });
  }

  setWorkerActive(id: string, isActive: boolean): Observable<WorkerAccount> {
    return this.http.put<WorkerAccount>(`/api/admin/workers/${id}/active`, { isActive });
  }
}
