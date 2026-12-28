import { DatePipe, DecimalPipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule, NgForm } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import { AdminService, AttendanceAuditEntry, WorkerAccount } from './admin.service';
import { AuthService } from './auth.service';
import { attendanceCsvFilename, buildAttendanceCsv } from './attendance-export';
import { AttendanceChangeRequest, AttendanceRecord, Worksite } from './attendance.service';

@Component({
  imports: [DatePipe, DecimalPipe, FormsModule, RouterLink],
  selector: 'app-admin',
  templateUrl: './admin.component.html',
  styleUrl: './admin.component.css',
})
export class AdminComponent {
  private readonly admin = inject(AdminService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  readonly worksites = signal<Worksite[]>([]);
  readonly workers = signal<WorkerAccount[]>([]);
  readonly attendanceRecords = signal<AttendanceRecord[]>([]);
  readonly currentAttendance = signal<AttendanceRecord[]>([]);
  readonly workersLoaded = signal(false);
  readonly attendanceLoaded = signal(false);
  readonly currentAttendanceLoaded = signal(false);
  readonly attendanceChangeRequests = signal<AttendanceChangeRequest[]>([]);
  readonly auditEntries = signal<AttendanceAuditEntry[]>([]);
  readonly auditBusy = signal(false);
  readonly auditError = signal('');
  readonly auditFrom = signal(AdminComponent.localDateValue(new Date(new Date().getFullYear(), new Date().getMonth(), 1)));
  readonly auditTo = signal(AdminComponent.localDateValue(new Date()));
  readonly auditWorkerId = signal('');
  readonly pendingChangeRequestCount = computed(() =>
    this.attendanceChangeRequests().filter((request) => request.status === 'Pendiente').length,
  );
  readonly changeRequestNotes = signal<Record<string, string>>({});
  readonly changeRequestReviewId = signal('');
  readonly currentAttendanceBusy = signal(false);
  readonly currentAttendanceError = signal('');
  readonly attendanceFrom = signal(AdminComponent.localDateValue(new Date(new Date().getFullYear(), new Date().getMonth(), 1)));
  readonly attendanceTo = signal(AdminComponent.localDateValue(new Date()));
  readonly todayDate = signal(AdminComponent.localDateValue(new Date()));
  readonly attendanceWorkerId = signal('');
  readonly attendanceWorksiteId = signal('');
  readonly attendanceBusy = signal(false);
  readonly attendanceError = signal('');
  readonly workerAttendanceSummary = computed(() => {
    const totals = new Map<string, { employeeName: string; seconds: number; records: number }>();
    for (const record of this.attendanceRecords()) {
      const current = totals.get(record.employeeId) ?? { employeeName: record.employeeName, seconds: 0, records: 0 };
      current.seconds += this.workedSeconds(record);
      current.records += 1;
      totals.set(record.employeeId, current);
    }
    return [...totals.values()].sort((a, b) => b.seconds - a.seconds || a.employeeName.localeCompare(b.employeeName, 'es'));
  });
  readonly workerSearch = signal('');
  readonly workerCreateOpen = signal(false);
  readonly activeWorkers = computed(() => this.workers().filter((worker) => worker.isActive).length);
  readonly periodWorkedSeconds = computed(() => this.attendanceRecords().reduce((total, record) => total + this.workedSeconds(record), 0));
  readonly overviewLoading = computed(() => !this.workersLoaded() || !this.attendanceLoaded() || !this.currentAttendanceLoaded());
  readonly workersOnBreak = computed(() => this.currentAttendance().filter((record) => !!record.breakStartedAt).length);
  readonly staleCurrentAttendance = computed(() => this.currentAttendance().filter((record) =>
    Date.now() - Date.parse(record.clockIn) >= 12 * 60 * 60 * 1000,
  ));
  readonly filteredWorkers = computed(() => {
    const query = this.workerSearch().trim().toLocaleLowerCase('es');
    return this.workers().filter((worker) =>
      `${worker.fullName} ${worker.email}`.toLocaleLowerCase('es').includes(query),
    );
  });
  readonly busy = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly connectionIssue = signal(false);

  constructor() {
    this.reload();
    this.loadAttendance();
    this.loadCurrentAttendance();
    this.loadAttendanceChangeRequests();
    this.loadAttendanceAudit();
  }

  reload(): void {
    this.admin.getWorksites().subscribe({
      next: (worksites) => this.worksites.set(worksites),
      error: (error: HttpErrorResponse) => this.showError(error),
    });
    this.admin.getWorkers().subscribe({
      next: (workers) => { this.workers.set(workers); this.workersLoaded.set(true); },
      error: (error: HttpErrorResponse) => { this.showError(error); this.workersLoaded.set(true); },
    });
  }

  loadAttendance(): void {
    const from = this.attendanceFrom();
    const to = this.attendanceTo();
    if (from && to && from > to) {
      this.attendanceError.set('La fecha inicial no puede ser posterior a la fecha final.');
      return;
    }

    this.attendanceBusy.set(true);
    this.attendanceError.set('');
    this.admin.getAttendance({
      from,
      to,
      workerId: this.attendanceWorkerId(),
      worksiteId: this.attendanceWorksiteId(),
    }).subscribe({
      next: (records) => {
        this.attendanceRecords.set(records);
        this.attendanceLoaded.set(true);
        this.attendanceBusy.set(false);
      },
      error: (error: HttpErrorResponse) => {
        this.attendanceError.set(error.error?.message ?? 'No se pudieron cargar los fichajes.');
        this.setConnectionIssue(error);
        this.attendanceLoaded.set(true);
        this.attendanceBusy.set(false);
      },
    });
  }

  setAttendanceFrom(value: string): void {
    this.attendanceFrom.set(value > this.todayDate() ? this.todayDate() : value);
  }

  setAttendanceTo(value: string): void {
    this.attendanceTo.set(value > this.todayDate() ? this.todayDate() : value);
  }

  setAuditFrom(value: string): void {
    this.auditFrom.set(value > this.todayDate() ? this.todayDate() : value);
  }

  setAuditTo(value: string): void {
    this.auditTo.set(value > this.todayDate() ? this.todayDate() : value);
  }

  loadCurrentAttendance(): void {
    if (this.currentAttendanceBusy()) return;
    this.currentAttendanceBusy.set(true);
    this.currentAttendanceError.set('');
    this.admin.getCurrentAttendance().subscribe({
      next: (records) => {
        this.currentAttendance.set(records);
        this.currentAttendanceLoaded.set(true);
        this.currentAttendanceBusy.set(false);
      },
      error: (error: HttpErrorResponse) => {
        this.currentAttendanceError.set(error.error?.message ?? 'No se pudo cargar la jornada actual.');
        this.setConnectionIssue(error);
        this.currentAttendanceLoaded.set(true);
        this.currentAttendanceBusy.set(false);
      },
    });
  }

  loadAttendanceChangeRequests(): void {
    this.admin.getAttendanceChangeRequests().subscribe({
      next: (requests) => this.attendanceChangeRequests.set(requests),
      error: (error: HttpErrorResponse) => this.showError(error),
    });
  }

  loadAttendanceAudit(): void {
    const from = this.auditFrom();
    const to = this.auditTo();
    if (from && to && from > to) {
      this.auditError.set('La fecha inicial no puede ser posterior a la fecha final.');
      return;
    }
    this.auditBusy.set(true);
    this.auditError.set('');
    this.admin.getAttendanceAudit({ from, to, workerId: this.auditWorkerId() }).subscribe({
      next: (entries) => { this.auditEntries.set(entries); this.auditBusy.set(false); },
      error: (error: HttpErrorResponse) => {
        this.auditError.set(error.error?.message ?? 'No se pudo cargar la trazabilidad.');
        this.setConnectionIssue(error);
        this.auditBusy.set(false);
      },
    });
  }

  setChangeRequestNote(id: string, value: string): void {
    this.changeRequestNotes.update((notes) => ({ ...notes, [id]: value }));
  }

  reviewChangeRequest(request: AttendanceChangeRequest, approve: boolean): void {
    if (this.changeRequestReviewId()) return;
    const note = this.changeRequestNotes()[request.id]?.trim() ?? '';
    if (!approve && !note) {
      this.error.set('Añade un motivo para rechazar la solicitud.');
      return;
    }
    this.changeRequestReviewId.set(request.id);
    this.error.set('');
    this.notice.set('');
    this.admin.reviewAttendanceChangeRequest(request.id, approve, note).subscribe({
      next: (updated) => {
        this.attendanceChangeRequests.update((requests) => requests.map((item) => item.id === updated.id ? updated : item));
        this.changeRequestReviewId.set('');
        this.notice.set(approve
          ? `Corrección de ${updated.employeeName} aprobada; el fichaje se ha actualizado.`
          : `Solicitud de ${updated.employeeName} rechazada.`);
        this.loadAttendance();
        this.loadCurrentAttendance();
        this.loadAttendanceAudit();
      },
      error: (error: HttpErrorResponse) => {
        this.showError(error);
        this.changeRequestReviewId.set('');
      },
    });
  }

  exportAttendance(): void {
    const records = this.attendanceRecords();
    if (!records.length) return;
    const blob = new Blob([buildAttendanceCsv(records)], { type: 'text/csv;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = attendanceCsvFilename('equipo');
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 0);
  }

  workedTime(record: AttendanceRecord): string {
    return this.formatWorkedSeconds(this.workedSeconds(record));
  }

  formatWorkedSeconds(seconds: number): string {
    const hours = Math.floor(seconds / 3600).toString().padStart(2, '0');
    const minutes = Math.floor((seconds % 3600) / 60).toString().padStart(2, '0');
    return `${hours}:${minutes}`;
  }

  private workedSeconds(record: AttendanceRecord): number {
    const end = record.clockOut ? Date.parse(record.clockOut) : Date.now();
    const activeBreak = record.breakStartedAt && !record.clockOut
      ? Math.max(0, (end - Date.parse(record.breakStartedAt)) / 1000)
      : 0;
    return Math.max(0, Math.floor((end - Date.parse(record.clockIn)) / 1000
      - record.breakDurationSeconds - activeBreak));
  }

  attendanceStatus(record: AttendanceRecord): string {
    return record.clockOut ? 'Completada' : record.breakStartedAt ? 'En pausa' : 'En curso';
  }

  workerPhoto(employeeId: string): string | null {
    return this.workers().find((worker) => worker.id === employeeId)?.profilePhoto ?? null;
  }

  retryDashboardData(): void {
    this.connectionIssue.set(false);
    this.error.set('');
    this.attendanceError.set('');
    this.currentAttendanceError.set('');
    this.auditError.set('');
    this.reload();
    this.loadAttendance();
    this.loadCurrentAttendance();
    this.loadAttendanceChangeRequests();
    this.loadAttendanceAudit();
  }

  createWorksite(form: NgForm): void {
    const { name, location } = form.value as { name: string; location: string };
    if (this.busy()) return;
    this.run(() => this.admin.createWorksite(name, location), (worksite) => {
      this.worksites.update((items) => [...items, worksite].sort((a, b) => a.name.localeCompare(b.name, 'es')));
      form.resetForm();
      return `Obra «${worksite.name}» creada.`;
    });
  }

  createWorker(form: NgForm): void {
    const { fullName, email, password } = form.value as { fullName: string; email: string; password: string };
    if (this.busy()) return;
    this.run(() => this.admin.createWorker(email, fullName, password), (worker) => {
      this.workers.update((items) => [...items, worker].sort((a, b) => a.fullName.localeCompare(b.fullName, 'es')));
      form.resetForm();
      this.workerCreateOpen.set(false);
      return `Acceso creado para ${worker.fullName}. Comunícale la contraseña inicial de forma segura.`;
    });
  }

  toggleWorksite(worksite: Worksite): void {
    this.run(() => this.admin.updateWorksite(worksite.id, { isActive: !worksite.isActive }), (updated) => {
      this.worksites.update((items) => items.map((item) => item.id === updated.id ? updated : item));
      return updated.isActive ? `Obra «${updated.name}» activada.` : `Obra «${updated.name}» archivada.`;
    });
  }

  deleteWorksite(worksite: Worksite): void {
    const confirmed = window.confirm(
      `¿Eliminar la obra «${worksite.name}»? Esta acción no se puede deshacer.`,
    );
    if (!confirmed || this.busy()) return;
    this.run(() => this.admin.deleteWorksite(worksite.id), () => {
      this.worksites.update((items) => items.filter((item) => item.id !== worksite.id));
      return `Obra «${worksite.name}» eliminada.`;
    });
  }

  toggleWorker(worker: WorkerAccount): void {
    this.run(() => this.admin.setWorkerActive(worker.id, !worker.isActive), (updated) => {
      this.workers.update((items) => items.map((item) => item.id === updated.id ? updated : item));
      return updated.isActive ? `Acceso de ${updated.fullName} activado.` : `Acceso de ${updated.fullName} desactivado.`;
    });
  }

  logout(): void {
    this.auth.logout();
    void this.router.navigateByUrl('/login');
  }

  private run<T>(action: () => Observable<T>, onSuccess: (value: T) => string): void {
    this.busy.set(true);
    this.error.set('');
    this.notice.set('');
    action().subscribe({
      next: (value) => {
        this.notice.set(onSuccess(value));
        this.busy.set(false);
      },
      error: (error: HttpErrorResponse) => {
        this.showError(error);
        this.busy.set(false);
      },
    });
  }

  private showError(error: HttpErrorResponse): void {
    this.setConnectionIssue(error);
    if (this.connectionIssue()) {
      this.error.set('No se pudo conectar con Fichappjes. Comprueba la conexión e inténtalo de nuevo.');
      return;
    }
    this.error.set(error.error?.message ?? error.error?.errors?.join(' ') ?? 'No se pudo completar la operación.');
  }

  private setConnectionIssue(error: HttpErrorResponse): void {
    if ([0, 502, 503, 504].includes(error.status)) this.connectionIssue.set(true);
  }

  private static localDateValue(date: Date): string {
    const year = date.getFullYear();
    const month = (date.getMonth() + 1).toString().padStart(2, '0');
    const day = date.getDate().toString().padStart(2, '0');
    return `${year}-${month}-${day}`;
  }
}
