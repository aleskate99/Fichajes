import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { interval, Observable } from 'rxjs';
import { attendanceCsvFilename, buildAttendanceCsv } from './attendance-export';
import { AttendanceRecord, AttendanceService, Worksite } from './attendance.service';
import { AuthService } from './auth.service';

@Component({
  imports: [DatePipe, RouterLink],
  selector: 'app-attendance',
  templateUrl: './attendance.component.html',
  styleUrl: './attendance.component.css',
})
export class AttendanceComponent {
  private readonly attendance = inject(AttendanceService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  readonly employeeName = computed(() => this.auth.user()?.name ?? 'equipo');
  readonly worksites = signal<Worksite[]>([]);
  readonly selectedWorksiteId = signal<number | null>(Number(sessionStorage.getItem('fichappjes.worksiteId')) || null);
  readonly records = signal<AttendanceRecord[]>([]);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly now = signal(Date.now());
  readonly activeRecord = computed(() => this.records().find((record) => !record.clockOut) ?? null);
  readonly isOnBreak = computed(() => !!this.activeRecord()?.breakStartedAt);
  readonly todayRecords = computed(() => {
    const today = new Date(this.now()).toDateString();
    return this.records().filter((record) => new Date(record.clockIn).toDateString() === today);
  });
  readonly workedSeconds = computed(() => {
    const record = this.activeRecord();
    return record ? this.calculateWorkedSeconds(record) : 0;
  });
  readonly todayWorkedSeconds = computed(() =>
    this.todayRecords().reduce((total, record) => total + this.calculateWorkedSeconds(record), 0),
  );
  readonly todayBreakSeconds = computed(() =>
    this.todayRecords().reduce((total, record) => {
      const activeBreak = record.breakStartedAt
        ? Math.max(0, (this.now() - Date.parse(record.breakStartedAt)) / 1000)
        : 0;
      return total + record.breakDurationSeconds + activeBreak;
    }, 0),
  );
  readonly isAdmin = computed(() => this.auth.hasRole('Admin'));

  constructor() {
    interval(1000).pipe(takeUntilDestroyed()).subscribe(() => this.now.set(Date.now()));
    this.loadWorksites();
    this.loadRecords();
  }

  loadWorksites(): void {
    this.attendance.getWorksites().subscribe({
      next: (worksites) => {
        this.worksites.set(worksites);
        const selected = this.selectedWorksiteId();
        if (!selected || !worksites.some((worksite) => worksite.id === selected))
          this.selectWorksite(worksites[0]?.id ?? null);
      },
      error: (error: HttpErrorResponse) => this.showError(error),
    });
  }

  selectWorksite(value: string | number | null): void {
    const id = typeof value === 'string' ? Number(value) || null : value;
    this.selectedWorksiteId.set(id);
    if (id) sessionStorage.setItem('fichappjes.worksiteId', String(id));
    else sessionStorage.removeItem('fichappjes.worksiteId');
  }

  loadRecords(): void {
    this.attendance.getRecords().subscribe({
      next: (records) => this.records.set(records),
      error: (error: HttpErrorResponse) => this.showError(error),
    });
  }

  clockIn(): void {
    const worksiteId = this.selectedWorksiteId();
    if (worksiteId) this.submit(() => this.attendance.clockIn(worksiteId));
  }

  clockOut(): void {
    this.submit(() => this.attendance.clockOut());
  }

  toggleBreak(): void {
    const action = this.isOnBreak()
      ? () => this.attendance.endBreak()
      : () => this.attendance.startBreak();
    this.submit(action);
  }

  formatDuration(seconds: number): string {
    const hours = Math.floor(seconds / 3600).toString().padStart(2, '0');
    const minutes = Math.floor((seconds % 3600) / 60).toString().padStart(2, '0');
    return `${hours}:${minutes}`;
  }

  exportHistory(): void {
    const now = new Date(this.now());
    const blob = new Blob([buildAttendanceCsv(this.records(), now)], { type: 'text/csv;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = attendanceCsvFilename(this.employeeName(), now);
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 0);
  }

  logout(): void {
    this.auth.logout();
    void this.router.navigateByUrl('/login');
  }

  private calculateWorkedSeconds(record: AttendanceRecord): number {
    const end = record.clockOut ? Date.parse(record.clockOut) : this.now();
    const activeBreakSeconds = record.breakStartedAt
      ? Math.max(0, (end - Date.parse(record.breakStartedAt)) / 1000)
      : 0;
    return Math.max(
      0,
      Math.floor((end - Date.parse(record.clockIn)) / 1000 - record.breakDurationSeconds - activeBreakSeconds),
    );
  }

  private submit(action: () => Observable<AttendanceRecord>): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    action().subscribe({
      next: (record) => {
        this.records.update((records) => [record, ...records.filter((item) => item.id !== record.id)]);
        this.busy.set(false);
      },
      error: (error: HttpErrorResponse) => {
        this.showError(error);
        this.busy.set(false);
      },
    });
  }

  private showError(error: HttpErrorResponse): void {
    if (error.status === 401) {
      this.auth.logout();
      void this.router.navigateByUrl('/login');
      return;
    }
    this.error.set(error.error?.message ?? 'No se pudo conectar con el servicio. Comprueba que la API esté iniciada.');
  }
}
